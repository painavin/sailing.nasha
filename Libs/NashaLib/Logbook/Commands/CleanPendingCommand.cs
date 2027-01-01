/*
 * Module Name
 *
 *      CleanPendingCommand.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *      docs/architecture/logbook/logbook.md section 4
 *      docs/architecture/common/security.md section 1
 *
 * Abstract
 *
 *      "NashaApp logbook clean-pending": removes photos and PDFs whose upload
 *      was asked for but never completed: the attachment on the note and
 *      whatever blob was left. Only files Pending for longer than
 *      MediaOptions.StalePendingHours go. A dry run unless --apply; safe to run
 *      twice. No timer does this: Navin runs it.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.CommandLine;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using NashaLib.Common;
using NashaLib.Inventory;
using NashaLib.Settings;

namespace NashaLib.Logbook;

public sealed class CleanPendingOptions
{
    public bool Apply { get; set; }

    public string VesselId { get; set; } = Vessels.Nasha;
}

internal sealed class CleanPendingCommand(
    ILogbookStore store,
    IInventoryStore inventory,
    IMediaStore media,
    IAuditLog auditLog,
    INashaConsole console,
    TimeProvider timeProvider,
    IOptionsMonitor<MediaOptions> mediaOptions,
    ISettingsReader settings
)
{
    public const string VerbName = "clean-pending";

    // A busy note is re-read and tried again this many times before the run
    // stops.
    [FixedLimit(
        FixedLimitArea.CommandLine,
        "Tries to remove a stale pending attachment from a busy note",
        "attempts"
    )]
    private const int Attempts = 3;

    private sealed record Stale(
        string ProjectId,
        ProjectNote Note,
        IReadOnlyList<NoteAttachment> Files
    );

    private sealed record StaleItem(
        string SpareId,
        IReadOnlyList<NoteAttachment> Files
    );

    public static Command BuildVerb(NashaCli cli)
    {
        ArgumentNullException.ThrowIfNull(cli);

        Option<bool> apply = new("--apply")
        {
            Description =
                "Delete the stale uploads. Without it nothing is changed.",
        };
        Option<string> vessel = new("--vessel")
        {
            Description = "The vessel id.",
            DefaultValueFactory = _ => Vessels.Nasha,
        };
        Command verb = new(
            VerbName,
            "Remove photos and PDFs whose upload was never completed (dry run unless --apply)."
        )
        {
            apply,
            vessel,
        };
        cli.SetVerbAction<CleanPendingCommand>(
            verb,
            (command, parseResult, cancellationToken) =>
                command.RunAsync(
                    new CleanPendingOptions
                    {
                        Apply = parseResult.GetValue(apply),
                        VesselId = parseResult.GetValue(vessel)
                            ?? Vessels.Nasha,
                    },
                    cancellationToken
                ),
            writes: parseResult => parseResult.GetValue(apply)
        );
        return verb;
    }

    public async Task<Result> RunAsync(
        CleanPendingOptions options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(options);

        if (!Vessels.IsKnown(options.VesselId))
        {
            return Error.NotFound("There is no such vessel.");
        }

        // The owner may have changed the cut-off; a store that cannot be read
        // stops the run before anything is judged stale.
        await settings.RefreshAsync(cancellationToken);
        DateTimeOffset now = timeProvider.GetUtcNow();
        DateTimeOffset cutoff = now - mediaOptions.CurrentValue.StalePendingAge;
        Result<IReadOnlyList<Stale>> found = await FindAsync(
            options.VesselId,
            cutoff,
            cancellationToken
        );
        if (found.IsFailure)
        {
            return found.Error;
        }

        Result<IReadOnlyList<StaleItem>> foundItems = await FindItemsAsync(
            options.VesselId,
            cutoff,
            cancellationToken
        );
        if (foundItems.IsFailure)
        {
            return foundItems.Error;
        }

        int total =
            found.Value.Sum(entry => entry.Files.Count)
            + foundItems.Value.Sum(entry => entry.Files.Count);
        await console.Out.WriteLineAsync(
            options.Apply ? "Clean-pending summary" : "Dry run summary"
        );
        await console.Out.WriteLineAsync(
            $"  Pending uploads older than {mediaOptions.CurrentValue.StalePendingHours} hours: {total} on {found.Value.Count} note(s) and {foundItems.Value.Count} item(s)"
        );
        foreach (Stale entry in found.Value)
        {
            await console.Out.WriteLineAsync(
                $"    project {entry.ProjectId} note {entry.Note.Id}: {entry.Files.Count}"
            );
        }

        foreach (StaleItem entry in foundItems.Value)
        {
            await console.Out.WriteLineAsync(
                $"    item {entry.SpareId}: {entry.Files.Count}"
            );
        }

        if (!options.Apply)
        {
            await console.Out.WriteLineAsync(
                "Dry run: nothing was changed. Add --apply to delete them."
            );
            return Result.Success();
        }

        foreach (Stale entry in found.Value)
        {
            Result removed = await RemoveAsync(
                options.VesselId,
                entry,
                cutoff,
                now,
                cancellationToken
            );
            if (removed.IsFailure)
            {
                return removed.Error;
            }
        }

        foreach (StaleItem entry in foundItems.Value)
        {
            Result removed = await RemoveItemFilesAsync(
                options.VesselId,
                entry,
                cutoff,
                now,
                cancellationToken
            );
            if (removed.IsFailure)
            {
                return removed.Error;
            }
        }

        await console.Out.WriteLineAsync(
            $"Applied: {total} stale upload(s) removed."
        );
        return Result.Success();
    }

    private async Task<Result<IReadOnlyList<Stale>>> FindAsync(
        string vesselId,
        DateTimeOffset cutoff,
        CancellationToken cancellationToken
    )
    {
        List<Stale> found = new();
        foreach (
            Versioned<Project> project in await store.ListProjectsAsync(
                vesselId,
                cancellationToken
            )
        )
        {
            Result<IReadOnlyList<Versioned<ProjectNote>>> notes =
                await store.ListNotesAsync(
                    vesselId,
                    project.Value.Id,
                    cancellationToken
                );
            if (notes.IsFailure)
            {
                return notes.Error;
            }

            foreach (Versioned<ProjectNote> note in notes.Value)
            {
                List<NoteAttachment> files = StaleFiles(note.Value, cutoff);
                if (files.Count > 0)
                {
                    found.Add(new Stale(project.Value.Id, note.Value, files));
                }
            }
        }

        return found;
    }

    // Pending for longer than the cutoff; an upload being finished right now is
    // younger and is left alone.
    private static List<NoteAttachment> StaleFiles(
        ProjectNote note,
        DateTimeOffset cutoff
    ) =>
        [
            .. note.Attachments.Where(file =>
                file.Status == NoteAttachmentStatus.Pending
                && !NoteLinks.IsLink(file.Kind)
                && (file.RequestedAt ?? note.Stamp.CreatedAt) < cutoff
            ),
        ];

    // The attachment goes from the note first, then its blob, so a failure
    // never leaves a Ready-looking file without a blob.
    private async Task<Result> RemoveAsync(
        string vesselId,
        Stale entry,
        DateTimeOffset cutoff,
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        for (int attempt = 1; attempt <= Attempts; attempt++)
        {
            Result<Versioned<ProjectNote>> stored = await store.GetNoteAsync(
                vesselId,
                entry.ProjectId,
                entry.Note.Id,
                cancellationToken
            );
            if (stored.IsFailure)
            {
                // The note went since the report: its files went with it.
                return stored.Error.Kind == ErrorKind.NotFound
                    ? Result.Success()
                    : stored.Error;
            }

            List<NoteAttachment> stale = StaleFiles(stored.Value.Value, cutoff);
            HashSet<string> staleIds = stale
                .Select(file => file.Id)
                .ToHashSet(StringComparer.Ordinal);
            List<NoteAttachment> remaining = stored
                .Value.Value.Attachments.Where(file =>
                    !staleIds.Contains(file.Id)
                )
                .ToList();
            // A text-less note whose only files never arrived goes with them,
            // not left empty.
            ProjectNote left = stored.Value.Value with
            {
                Attachments = remaining,
            };
            Result replaced = LogbookRules.IsEmpty(left)
                ? await store.DeleteNoteAsync(
                    vesselId,
                    entry.ProjectId,
                    entry.Note.Id,
                    stored.Value.ETag,
                    cancellationToken
                )
                : (Result)
                    await store.ReplaceNoteAsync(
                        left,
                        stored.Value.ETag,
                        cancellationToken
                    );
            if (replaced.IsFailure)
            {
                if (
                    replaced.Error.Kind == ErrorKind.Conflict
                    && attempt < Attempts
                )
                {
                    continue;
                }

                return replaced.Error;
            }

            foreach (NoteAttachment file in stale)
            {
                await media.DeleteAsync(
                    NoteMedia.BlobName(vesselId, entry.Note.Id, file.Id),
                    cancellationToken
                );
            }

            // One entry per note; a failed append throws and stops the run.
            await auditLog.AppendAsync(
                new AuditEntry(
                    now,
                    ImportActor.Id,
                    vesselId,
                    AuditActions.NoteAttachmentRemove,
                    "note",
                    entry.Note.Id,
                    ["attachments"]
                )
                {
                    ParentId = entry.ProjectId,
                },
                cancellationToken
            );
            return Result.Success();
        }

        return Error.Conflict("The note kept changing; run it again.");
    }

    private async Task<Result<IReadOnlyList<StaleItem>>> FindItemsAsync(
        string vesselId,
        DateTimeOffset cutoff,
        CancellationToken cancellationToken
    )
    {
        List<StaleItem> found = new();
        foreach (
            Spare spare in await inventory.ListAsync(
                vesselId,
                cancellationToken
            )
        )
        {
            List<NoteAttachment> files = StaleFiles(spare, cutoff);
            if (files.Count > 0)
            {
                found.Add(new StaleItem(spare.Id, files));
            }
        }

        return found;
    }

    private static List<NoteAttachment> StaleFiles(
        Spare spare,
        DateTimeOffset cutoff
    ) =>
        [
            .. spare.Attachments.Where(file =>
                file.Status == NoteAttachmentStatus.Pending
                && !NoteLinks.IsLink(file.Kind)
                && (file.RequestedAt ?? spare.Stamp.CreatedAt) < cutoff
            ),
        ];

    // The store re-reads a busy item itself; the attachments go from the item
    // first, then their blobs.
    private async Task<Result> RemoveItemFilesAsync(
        string vesselId,
        StaleItem entry,
        DateTimeOffset cutoff,
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        List<NoteAttachment> removedFiles = [];
        Result<Spare> updated = await inventory.UpdateAsync(
            vesselId,
            entry.SpareId,
            current =>
            {
                removedFiles = StaleFiles(current, cutoff);
                HashSet<string> staleIds = removedFiles
                    .Select(file => file.Id)
                    .ToHashSet(StringComparer.Ordinal);
                return current with
                {
                    Attachments =
                    [
                        .. current.Attachments.Where(file =>
                            !staleIds.Contains(file.Id)
                        ),
                    ],
                };
            },
            cancellationToken
        );
        if (updated.IsFailure)
        {
            // The item went since the report: its files went with it.
            return updated.Error.Kind == ErrorKind.NotFound
                ? Result.Success()
                : updated.Error;
        }

        foreach (NoteAttachment file in removedFiles)
        {
            await media.DeleteAsync(
                InventoryMedia.BlobName(vesselId, entry.SpareId, file.Id),
                cancellationToken
            );
        }

        if (removedFiles.Count > 0)
        {
            await auditLog.AppendAsync(
                new AuditEntry(
                    now,
                    ImportActor.Id,
                    vesselId,
                    AuditActions.InventoryAttachmentRemove,
                    "spare",
                    entry.SpareId,
                    ["attachments"]
                ),
                cancellationToken
            );
        }

        return Result.Success();
    }
}
