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
using NashaLib.Settings;

namespace NashaLib.Logbook;

public enum OrphanReason
{
    MissingNote,
    MissingAttachment,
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

        // No notes next to existing files looks like a failed read, not a
        // logbook that never had a note.
        if (notes.Count == 0 && blobs.Count > 0)
        {
            return Error.Conflict(
                $"The logbook returned no notes but the media container holds {blobs.Count} file(s): that looks like a failed read. Nothing was deleted."
            );
        }

        List<OrphanBlob> orphans = new();
        int live = 0,
            young = 0,
            pending = 0,
            unrecognised = 0;
        foreach (MediaBlobEntry blob in blobs)
        {
            if (
                !NoteMedia.TryParseBlobName(
                    blob.Name,
                    out string? noteId,
                    out string? fileId
                )
            )
            {
                unrecognised++;
            }
            else if (blob.CreatedAt > youngerThan)
            {
                young++;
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
                pending++;
            }
            else
            {
                // Ready, or Pending past the stale age: the note still owns it
                // and clean-pending removes the stale kind.
                live++;
            }
        }

        return new OrphanReport(
            blobs.Count,
            orphans,
            live,
            young,
            pending,
            unrecognised
        );
    }
}
