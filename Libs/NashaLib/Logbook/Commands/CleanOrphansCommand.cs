/*
 * Module Name
 *
 *      CleanOrphansCommand.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *      docs/architecture/common/security.md section 1
 *
 * Abstract
 *
 *      "NashaApp logbook clean-orphans": deletes media blobs that no note or inventory item owns,
 *      the files a failed or interrupted note delete left behind. A dry run
 *      unless --apply; stops and deletes nothing when the note list cannot be
 *      trusted. No timer does this: Navin runs it.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.CommandLine;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Settings;

namespace NashaLib.Logbook;

public sealed class CleanOrphansOptions
{
    public bool Apply { get; set; }

    public string VesselId { get; set; } = Vessels.Nasha;

    public int MinAgeHours { get; set; } =
        CleanOrphansCommand.DefaultMinAgeHours;
}

internal sealed class CleanOrphansCommand(
    OrphanScanner scanner,
    IMediaStore media,
    IAuditLog auditLog,
    INashaConsole console,
    TimeProvider timeProvider
)
{
    public const string VerbName = "clean-orphans";

    public const int DefaultMinAgeHours = 24;

    // A run that finds more than this deletes this many and says so; a bug in
    // the scan can then only do bounded harm.
    [FixedLimit(
        FixedLimitArea.CommandLine,
        "Most files one clean-orphans run deletes",
        "files"
    )]
    public const int MaxDeletionsPerRun = 500;

    public static Command BuildVerb(NashaCli cli)
    {
        ArgumentNullException.ThrowIfNull(cli);

        Option<bool> apply = new("--apply")
        {
            Description =
                "Delete the orphan files. Without it nothing is changed.",
        };
        Option<string> vessel = new("--vessel")
        {
            Description = "The vessel id.",
            DefaultValueFactory = _ => Vessels.Nasha,
        };
        Option<int> minAge = new("--min-age-hours")
        {
            Description = "Never touch a file younger than this many hours.",
            DefaultValueFactory = _ => DefaultMinAgeHours,
        };
        Command verb = new(
            VerbName,
            "Remove photos and PDFs that no note or inventory item owns (dry run unless --apply)."
        )
        {
            apply,
            vessel,
            minAge,
        };
        cli.SetVerbAction<CleanOrphansCommand>(
            verb,
            (command, parseResult, cancellationToken) =>
                command.RunAsync(
                    new CleanOrphansOptions
                    {
                        Apply = parseResult.GetValue(apply),
                        VesselId = parseResult.GetValue(vessel)
                            ?? Vessels.Nasha,
                        MinAgeHours = parseResult.GetValue(minAge),
                    },
                    cancellationToken
                ),
            writes: parseResult => parseResult.GetValue(apply)
        );
        return verb;
    }

    public async Task<Result> RunAsync(
        CleanOrphansOptions options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(options);

        if (!Vessels.IsKnown(options.VesselId))
        {
            return Error.NotFound("There is no such vessel.");
        }

        if (options.MinAgeHours is < 1 or > 24 * 365)
        {
            return Error.Validation("--min-age-hours must be from 1 to 8760.");
        }

        Result<OrphanReport> scanned = await scanner.ScanAsync(
            options.VesselId,
            TimeSpan.FromHours(options.MinAgeHours),
            cancellationToken
        );
        if (scanned.IsFailure)
        {
            return scanned.Error;
        }

        OrphanReport report = scanned.Value;
        TextWriter output = console.Out;
        await output.WriteLineAsync(
            options.Apply ? "Clean-orphans summary" : "Dry run summary"
        );
        await output.WriteLineAsync($"  Files scanned: {report.Scanned}");
        await output.WriteLineAsync(
            $"  Orphans: {report.Orphans.Count}, {report.OrphanBytes} bytes"
        );
        await output.WriteLineAsync(
            $"    note gone: {report.Count(OrphanReason.MissingNote)}"
        );
        await output.WriteLineAsync(
            $"    note has no such attachment: {report.Count(OrphanReason.MissingAttachment)}"
        );
        await output.WriteLineAsync(
            $"    item gone: {report.Count(OrphanReason.MissingItem)}"
        );
        await output.WriteLineAsync(
            $"    item has no such attachment: {report.Count(OrphanReason.MissingItemAttachment)}"
        );
        await output.WriteLineAsync(
            $"  Kept: {report.KeptLive} owned by a note or an item, {report.KeptPending} pending upload, "
                + $"{report.KeptYoung} younger than {options.MinAgeHours} hours, {report.Unrecognised} with an unrecognised name"
        );
        foreach (OrphanBlob orphan in report.Orphans)
        {
            await output.WriteLineAsync(
                $"    {orphan.BlobName} ({orphan.Reason}, {orphan.SizeBytes} bytes)"
            );
        }

        if (!options.Apply)
        {
            await output.WriteLineAsync(
                "Dry run: nothing was changed. Add --apply to delete them."
            );
            return Result.Success();
        }

        IReadOnlyList<OrphanBlob> batch =
            report.Orphans.Count > MaxDeletionsPerRun
                ? report.Orphans.Take(MaxDeletionsPerRun).ToList()
                : report.Orphans;
        List<string> failed = new();
        int deleted = 0;
        foreach (OrphanBlob orphan in batch)
        {
            try
            {
                await media.DeleteAsync(orphan.BlobName, cancellationToken);
                deleted++;
            }
            catch (Exception exception)
                when (exception is not OperationCanceledException)
            {
                failed.Add(orphan.BlobName);
                await output.WriteLineAsync(
                    $"  FAILED {orphan.BlobName}: {exception.GetType().Name}"
                );
            }
        }

        // One entry per run, counts only; a failed append throws and the run
        // exits non-zero.
        if (deleted > 0)
        {
            await auditLog.AppendAsync(
                new AuditEntry(
                    timeProvider.GetUtcNow(),
                    ImportActor.Id,
                    options.VesselId,
                    AuditActions.MediaOrphansRemove,
                    "media",
                    "orphans",
                    [
                        $"deleted:{deleted.ToString(CultureInfo.InvariantCulture)}",
                    ]
                ),
                cancellationToken
            );
        }

        await output.WriteLineAsync(
            $"Applied: {deleted} orphan file(s) deleted, {failed.Count} failed."
        );
        if (report.Orphans.Count > batch.Count)
        {
            await output.WriteLineAsync(
                $"Cap reached: at most {MaxDeletionsPerRun} files are deleted per run; {report.Orphans.Count - batch.Count} remain. Run it again."
            );
        }

        return failed.Count == 0
            ? Result.Success()
            : Error.Conflict(
                $"{failed.Count} file(s) could not be deleted; see the list above."
            );
    }
}
