/*
 * Module Name
 *
 *      AuditImporter.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 9.2
 *      docs/architecture/export/sqlite-archive.md section 9.3
 *
 * Abstract
 *
 *      The audit part of an import: the archive's entries go under the
 *      imported area with their mark, blob first and then the search copy with
 *      the same entry id. A blob failure throws and stops the run; a search
 *      copy failure is listed and counted and ends the run in a failure status
 *      that names audit reindex. Entries already there are skipped.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NashaLib.Common;

namespace NashaLib.Export;

internal sealed class AuditImportOptions
{
    // The --source-name: the second segment of the imported/ path.
    public required string Source { get; init; }

    // The vessel the target site is importing as (--as-vessel or the archive's).
    public required string TargetVesselId { get; init; }

    // False is the dry run: counts only, nothing written.
    public bool Apply { get; init; }

    // Called after each search copy write with its request units, to pace
    // it (the import's RequestUnitPacer).
    public Func<double, CancellationToken, Task>? Pace { get; init; }

    public TextWriter? Out { get; init; }
}

internal sealed record AuditImportReport
{
    public string Source { get; init; } = string.Empty;

    public string VesselId { get; init; } = string.Empty;

    public string Prefix { get; init; } = string.Empty;

    // Set when the part did nothing, and why.
    public string? SkippedBecause { get; init; }

    public int Read { get; init; }

    public int Written { get; init; }

    // Already in the target (or twice in the archive).
    public int Skipped { get; init; }

    public int IndexMissing { get; init; }

    // At most ExportOptions.MaxListedDifferences; IndexMissing is the count.
    public IReadOnlyList<string> IndexMissingIds { get; init; } = [];

    public DateTimeOffset? First { get; init; }

    public DateTimeOffset? Last { get; init; }

    // Failure once any search copy is missing, so the run ends red.
    public Result Status =>
        IndexMissing == 0
            ? Result.Success()
            : Error.Busy(
                $"{IndexMissing} search copies were not written, run `NashaApp audit reindex --apply`."
            );

    // The counts import.run carries: numbers only.
    public IReadOnlyDictionary<string, int> Counts =>
        new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["audit.read"] = Read,
            ["audit.written"] = Written,
            ["audit.skipped"] = Skipped,
            ["audit.indexMissing"] = IndexMissing,
        };
}

internal sealed partial class AuditImporter(
    IAuditImportTarget target,
    TimeProvider clock,
    ILogger? logger = null
)
{
    // What one search copy upsert is assumed to cost; unverified (see the
    // Azure trial in the design).
    internal const double UpsertRequestUnits = 10;

    private readonly ILogger _logger = logger ?? NullLogger.Instance;

    public async Task<Result<AuditImportReport>> ImportAsync(
        IArchiveReader reader,
        AuditImportOptions options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(options);

        ArchiveFileManifest? manifest = await reader.ReadManifestAsync(
            cancellationToken
        );
        if (manifest is null)
        {
            return Error.Validation(
                "archive",
                "The archive has no manifest; its audit is not imported."
            );
        }

        AuditImportReport report = new()
        {
            Source = options.Source,
            VesselId = manifest.VesselId,
        };
        if (manifest.Parts.Audit is null)
        {
            return report with
            {
                SkippedBecause = "The archive has no audit part.",
            };
        }

        // The entries keep the vessel they were written under, so they cannot
        // be remapped (decision 14).
        if (options.TargetVesselId != manifest.VesselId)
        {
            return report with
            {
                SkippedBecause =
                    $"The audit is not imported as another vessel: its entries stay under '{manifest.VesselId}'.",
            };
        }

        if (manifest.VesselId == Vessels.Sim)
        {
            return Error.Validation(
                "vessel",
                "The audit of the simulator vessel is not imported."
            );
        }

        if (!Vessels.IsKnown(manifest.VesselId))
        {
            return Error.Validation(
                "vessel",
                $"The archive is of an unknown vessel '{manifest.VesselId}'."
            );
        }

        string prefix;
        IReadOnlySet<string> existing;
        try
        {
            prefix = AuditImportNames.Prefix(options.Source, manifest.VesselId);
            existing = await target.ExistingEntryIdsAsync(
                options.Source,
                manifest.VesselId,
                cancellationToken
            );
        }
        catch (ArgumentException exception)
        {
            return Error.Validation("source", exception.Message);
        }

        return await RunAsync(
            reader,
            options,
            manifest,
            report with
            {
                Prefix = prefix,
            },
            new HashSet<string>(existing, StringComparer.Ordinal),
            cancellationToken
        );
    }

    private async Task<Result<AuditImportReport>> RunAsync(
        IArchiveReader reader,
        AuditImportOptions options,
        ArchiveFileManifest manifest,
        AuditImportReport start,
        HashSet<string> known,
        CancellationToken cancellationToken
    )
    {
        ImportMark mark = new(
            options.Source,
            manifest.ArchiveId,
            clock.GetUtcNow()
        );
        int read = 0;
        int written = 0;
        int skipped = 0;
        List<string> missing = [];
        int missingCount = 0;
        DateTimeOffset? first = null;
        DateTimeOffset? last = null;
        List<AuditRecord> batch = [];

        async Task FlushAsync()
        {
            if (batch.Count == 0)
            {
                return;
            }

            // The blob first: a failure throws and stops the run, and a
            // re-run skips what landed.
            await target.AppendBatchAsync(
                options.Source,
                batch,
                cancellationToken
            );
            written += batch.Count;
            foreach (AuditRecord record in batch)
            {
                if (options.Pace is { } pace)
                {
                    await pace(UpsertRequestUnits, cancellationToken);
                }

                Result indexed = await target.IndexAsync(
                    record,
                    cancellationToken
                );
                if (indexed.IsFailure)
                {
                    missingCount++;
                    LogIndexFailed(_logger, record.EntryId);
                    if (missing.Count < ExportOptions.MaxListedDifferences)
                    {
                        missing.Add(record.EntryId);
                    }
                }
            }

            batch = [];
        }

        await foreach (
            AuditRecord record in reader.ReadAuditEntriesAsync(
                cancellationToken
            )
        )
        {
            read++;
            if (record.Imported is not null)
            {
                return Error.Validation(
                    "audit",
                    $"Archive entry {record.EntryId} already carries an import mark; an archive holds a site's own entries only."
                );
            }

            if (record.Entry.VesselId != manifest.VesselId)
            {
                return Error.Validation(
                    "audit",
                    $"Archive entry {record.EntryId} is of vessel '{record.Entry.VesselId}', not the archive's '{manifest.VesselId}'."
                );
            }

            DateTimeOffset at = record.Entry.At;
            first = first is null || at < first ? at : first;
            last = last is null || at > last ? at : last;
            if (!known.Add(record.EntryId))
            {
                skipped++;
                continue;
            }

            if (!options.Apply)
            {
                written++;
                continue;
            }

            batch.Add(record with { Imported = mark });
            if (batch.Count >= ArchiveFileFormat.AuditBlockLines)
            {
                await FlushAsync();
            }
        }

        await FlushAsync();
        AuditImportReport report = start with
        {
            Read = read,
            Written = written,
            Skipped = skipped,
            IndexMissing = missingCount,
            IndexMissingIds = missing,
            First = first,
            Last = last,
        };
        if (options.Out is { } output)
        {
            await output.WriteLineAsync(
                $"  audit: {read} read, {written} {(options.Apply ? "written" : "to write")}, {skipped} already there, under {start.Prefix}"
            );
        }

        return report;
    }

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "Audit import: entry {EntryId} was recorded but its search copy was not written; run audit reindex --apply"
    )]
    private static partial void LogIndexFailed(ILogger logger, string entryId);
}
