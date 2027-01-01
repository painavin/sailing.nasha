/*
 * Module Name
 *
 *      OrphanScanner.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *
 * Abstract
 *
 *      Finds media blobs that no note owns: the note is gone, or the note has
 *      no attachment with that file id. Read-only; "logbook clean-orphans"
 *      deletes what it finds and "logbook verify" only counts it.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using NashaLib.Common;
using NashaLib.Inventory;
using NashaLib.Settings;

namespace NashaLib.Logbook;

public enum OrphanReason
{
    MissingNote,
    MissingAttachment,
    MissingItem,
    MissingItemAttachment,
}

public sealed record OrphanBlob(
    string BlobName,
    OrphanReason Reason,
    long SizeBytes
);

public sealed record OrphanReport(
    int Scanned,
    IReadOnlyList<OrphanBlob> Orphans,
    int KeptLive,
    int KeptYoung,
    int KeptPending,
    int Unrecognised
)
{
    public int Count(OrphanReason reason) =>
        Orphans.Count(orphan => orphan.Reason == reason);

    public long OrphanBytes => Orphans.Sum(orphan => orphan.SizeBytes);
}

internal sealed class OrphanScanner(
    ILogbookStore store,
    IInventoryStore inventory,
    IMediaStore media,
    TimeProvider timeProvider,
    IOptionsMonitor<MediaOptions> mediaOptions,
    ISettingsReader settings
)
{
    // Any failure is an Error, never a partial list: a half-read logbook would
    // make live files look like orphans.
    public async Task<Result<OrphanReport>> ScanAsync(
        string vesselId,
        TimeSpan minAge,
        CancellationToken cancellationToken
    )
    {
        await settings.RefreshAsync(cancellationToken);
        DateTimeOffset now = timeProvider.GetUtcNow();
        DateTimeOffset youngerThan = now - minAge;
        DateTimeOffset staleBefore =
            now - mediaOptions.CurrentValue.StalePendingAge;

        Dictionary<
            string,
            Dictionary<
                string,
                (NoteAttachmentStatus Status, DateTimeOffset RequestedAt)
            >
        > notes = new(StringComparer.Ordinal);
        foreach (
            Versioned<Project> project in await store.ListProjectsAsync(
                vesselId,
                cancellationToken
            )
        )
        {
            Result<IReadOnlyList<Versioned<ProjectNote>>> listed =
                await store.ListNotesAsync(
                    vesselId,
                    project.Value.Id,
                    cancellationToken
                );
            if (listed.IsFailure)
            {
                return Error.Conflict(
                    "The notes of a project could not be read, so no file can be judged an orphan. Nothing was deleted."
                );
            }

            foreach (Versioned<ProjectNote> note in listed.Value)
            {
                notes[note.Value.Id] = note
                    .Value.Attachments.Where(file =>
                        !NoteLinks.IsLink(file.Kind)
                    )
                    .ToDictionary(
                        file => file.Id,
                        file =>
                            (
                                file.Status,
                                file.RequestedAt ?? note.Value.Stamp.CreatedAt
                            ),
                        StringComparer.Ordinal
                    );
            }
        }

        List<MediaBlobEntry> blobs = new();
        await foreach (
            MediaBlobEntry blob in media.ListAsync(
                vesselId + "/",
                cancellationToken
            )
        )
        {
            // Post photos live under <vessel>/posts/ and are owned by the
            // posts, never judged here.
            if (
                blob.Name.StartsWith(
                    vesselId + "/posts/",
                    StringComparison.Ordinal
                )
            )
            {
                continue;
            }

            blobs.Add(blob);
        }

        // Every item's files by item id; a failed read throws, so no file is
        // judged against a partial list.
        Dictionary<
            string,
            Dictionary<
                string,
                (NoteAttachmentStatus Status, DateTimeOffset RequestedAt)
            >
        > items = (
            await inventory.ListAsync(vesselId, cancellationToken)
        ).ToDictionary(
            spare => spare.Id,
            spare =>
                spare
                    .Attachments.Where(file => !NoteLinks.IsLink(file.Kind))
                    .ToDictionary(
                        file => file.Id,
                        file =>
                            (
                                file.Status,
                                file.RequestedAt ?? spare.Stamp.CreatedAt
                            ),
                        StringComparer.Ordinal
                    ),
            StringComparer.Ordinal
        );
        string inventoryPrefix = InventoryMedia.InventoryPrefix(vesselId);
        int itemBlobs = blobs.Count(blob =>
            blob.Name.StartsWith(inventoryPrefix, StringComparison.Ordinal)
        );

        // No notes next to existing files looks like a failed read, not a
        // logbook that never had a note. Item files are judged separately.
        if (notes.Count == 0 && blobs.Count - itemBlobs > 0)
        {
            return Error.Conflict(
                $"The logbook returned no notes but the media container holds {blobs.Count - itemBlobs} file(s): that looks like a failed read. Nothing was deleted."
            );
        }

        // The same guard for items: no items next to item files looks like a
        // failed read.
        if (items.Count == 0 && itemBlobs > 0)
        {
            return Error.Conflict(
                $"The inventory returned no items but the media container holds {itemBlobs} item file(s): that looks like a failed read. Nothing was deleted."
            );
        }

        List<OrphanBlob> orphans = new();
        FileCounts counts = new();
        foreach (MediaBlobEntry blob in blobs)
        {
            if (blob.Name.StartsWith(inventoryPrefix, StringComparison.Ordinal))
            {
                ClassifyItemFile(
                    blob,
                    items,
                    youngerThan,
                    staleBefore,
                    orphans,
                    counts
                );
                continue;
            }

            if (
                !NoteMedia.TryParseBlobName(
                    blob.Name,
                    out string? noteId,
                    out string? fileId
                )
            )
            {
                counts.Unrecognised++;
            }
            else if (blob.CreatedAt > youngerThan)
            {
                counts.Young++;
            }
            else if (
                !notes.TryGetValue(
                    noteId,
                    out Dictionary<
                        string,
                        (
                            NoteAttachmentStatus Status,
                            DateTimeOffset RequestedAt
                        )
                    >? files
                )
            )
            {
                orphans.Add(
                    new OrphanBlob(
                        blob.Name,
                        OrphanReason.MissingNote,
                        blob.SizeBytes
                    )
                );
            }
            else if (
                !files.TryGetValue(
                    fileId,
                    out (
                        NoteAttachmentStatus Status,
                        DateTimeOffset RequestedAt
                    ) file
                )
            )
            {
                orphans.Add(
                    new OrphanBlob(
                        blob.Name,
                        OrphanReason.MissingAttachment,
                        blob.SizeBytes
                    )
                );
            }
            else if (
                file.Status == NoteAttachmentStatus.Pending
                && file.RequestedAt >= staleBefore
            )
            {
                counts.Pending++;
            }
            else
            {
                // Ready, or Pending past the stale age: the note still owns it
                // and clean-pending removes the stale kind.
                counts.Live++;
            }
        }

        return new OrphanReport(
            blobs.Count,
            orphans,
            counts.Live,
            counts.Young,
            counts.Pending,
            counts.Unrecognised
        );
    }

    private sealed class FileCounts
    {
        public int Live { get; set; }

        public int Young { get; set; }

        public int Pending { get; set; }

        public int Unrecognised { get; set; }
    }

    // An item's file is live while the item lists it, as a note's is.
    private static void ClassifyItemFile(
        MediaBlobEntry blob,
        Dictionary<
            string,
            Dictionary<
                string,
                (NoteAttachmentStatus Status, DateTimeOffset RequestedAt)
            >
        > items,
        DateTimeOffset youngerThan,
        DateTimeOffset staleBefore,
        List<OrphanBlob> orphans,
        FileCounts counts
    )
    {
        if (
            !InventoryMedia.TryParseBlobName(
                blob.Name,
                out string? spareId,
                out string? fileId
            )
        )
        {
            counts.Unrecognised++;
        }
        else if (blob.CreatedAt > youngerThan)
        {
            counts.Young++;
        }
        else if (
            !items.TryGetValue(
                spareId,
                out Dictionary<
                    string,
                    (NoteAttachmentStatus Status, DateTimeOffset RequestedAt)
                >? files
            )
        )
        {
            orphans.Add(
                new OrphanBlob(
                    blob.Name,
                    OrphanReason.MissingItem,
                    blob.SizeBytes
                )
            );
        }
        else if (
            !files.TryGetValue(
                fileId,
                out (
                    NoteAttachmentStatus Status,
                    DateTimeOffset RequestedAt
                ) file
            )
        )
        {
            orphans.Add(
                new OrphanBlob(
                    blob.Name,
                    OrphanReason.MissingItemAttachment,
                    blob.SizeBytes
                )
            );
        }
        else if (
            file.Status == NoteAttachmentStatus.Pending
            && file.RequestedAt >= staleBefore
        )
        {
            counts.Pending++;
        }
        else
        {
            counts.Live++;
        }
    }
}
