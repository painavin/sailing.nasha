/*
 * Module Name
 *
 *      ImportGarminCommand.cs
 *
 * Abstract
 *
 *      "NashaApp tracking import-garmin": loads a Garmin MapShare KML export into the hot telemetry store (T4, T5).
 *      A dry run unless --apply; prints counts only, never a position, device id or message. Safe to run twice: fixes are
 *      keyed by source and Garmin's own fix id, so a second run writes nothing.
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

using NashaLib.Domain;
using NashaLib.Domain.Logbook;
using NashaLib.Domain.Tracking;
using NashaLib.Storage;
using NashaLib.Tracking.Garmin;

namespace NashaLib.Commands;

public sealed class ImportGarminOptions(string file)
{
    public const string DefaultSource = "inreach-1";

    public string File { get; } = file ?? throw new ArgumentNullException(nameof(file));

    public bool Apply { get; set; }

    public string Source { get; set; } = DefaultSource;

    public string VesselId { get; set; } = Vessels.Nasha;

    // Fixes before this are left out; null keeps everything.
    public DateTimeOffset? Since { get; set; }
}

internal sealed class ImportGarminCommand(IFixStore store, IAuditLog auditLog, INashaConsole console, TimeProvider timeProvider)
{
    public const string VerbName = "import-garmin";

    // A batch is one store call; the Cosmos store groups it by partition itself.
    public const int BatchSize = 2000;

    public static Command BuildVerb(NashaCli cli)
    {
        ArgumentNullException.ThrowIfNull(cli);

        var file = new Option<string>("--file") { Description = "The Garmin MapShare KML export.", Required = true };
        var source = new Option<string>("--source")
        {
            Description = "The source name stored on each fix.",
            DefaultValueFactory = _ => ImportGarminOptions.DefaultSource,
        };
        var vessel = new Option<string>("--vessel") { Description = "The vessel id.", DefaultValueFactory = _ => Vessels.Nasha };
        var since = new Option<DateTimeOffset?>("--since")
        {
            Description = "Only fixes at or after this UTC time, for example 2025-01-01T00:00:00Z.",
            CustomParser = result =>
            {
                var text = result.Tokens.Count == 1 ? result.Tokens[0].Value : null;
                if (DateTimeOffset.TryParseExact(text, "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed))
                {
                    return parsed;
                }

                result.AddError("--since must be a UTC time like 2025-01-01T00:00:00Z.");
                return null;
            },
        };
        var apply = new Option<bool>("--apply") { Description = "Write the fixes. Without it nothing is written." };

        var verb = new Command(VerbName, "Import Garmin inReach fixes from a MapShare KML file (dry run unless --apply).")
        {
            file,
            source,
            vessel,
            since,
            apply,
        };
        cli.SetVerbAction<ImportGarminCommand>(
            verb,
            (command, parseResult, cancellationToken) => command.RunAsync(
                new ImportGarminOptions(parseResult.GetRequiredValue(file))
                {
                    Apply = parseResult.GetValue(apply),
                    Source = parseResult.GetValue(source) ?? ImportGarminOptions.DefaultSource,
                    VesselId = parseResult.GetValue(vessel) ?? Vessels.Nasha,
                    Since = parseResult.GetValue(since),
                },
                cancellationToken),
            writes: parseResult => parseResult.GetValue(apply));
        return verb;
    }

    public async Task<Result> RunAsync(ImportGarminOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (!Vessels.IsKnown(options.VesselId))
        {
            return Error.NotFound("There is no such vessel.");
        }

        var path = CliPaths.Expand(options.File);
        if (!File.Exists(path))
        {
            return Error.NotFound($"File not found: {path}");
        }

        GarminKmlResult parsed;
        await using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 81920, useAsync: true))
        {
            var result = await GarminKmlParser.ParseAsync(stream, new GarminKmlOptions(options.VesselId, options.Source), cancellationToken);
            if (result.IsFailure)
            {
                return result.Error;
            }

            parsed = result.Value;
        }

        // The same rules the store applies, so a bad source or id is refused before anything is written.
        var invalid = parsed.Fixes.Select(fix => fix.Check()).FirstOrDefault(error => error is not null);
        if (invalid is not null)
        {
            return invalid;
        }

        var now = timeProvider.GetUtcNow();
        var inFuture = parsed.Fixes.Count(fix => fix.IsInFuture(now));
        var beforeSince = options.Since is { } since ? parsed.Fixes.Count(fix => fix.Time < since) : 0;
        var toImport = parsed.Fixes
            .Where(fix => !fix.IsInFuture(now) && (options.Since is not { } cutoff || fix.Time >= cutoff))
            .OrderBy(fix => fix.Time)
            .ThenBy(fix => fix.Id, StringComparer.Ordinal)
            .ToList();

        var ready = await store.CheckReadyAsync(cancellationToken);
        if (ready.IsFailure)
        {
            return ready.Error;
        }

        var alreadyStored = 0;
        HashSet<string> stored = [];
        if (toImport.Count > 0)
        {
            var existing = await store.ReadAsync(
                new FixRangeQuery(options.VesselId, toImport[0].Time, toImport[^1].Time.AddMilliseconds(1)) { Source = options.Source },
                cancellationToken);
            if (existing.IsFailure)
            {
                return existing.Error;
            }

            stored = existing.Value.Select(fix => fix.Id).ToHashSet(StringComparer.Ordinal);
            alreadyStored = toImport.Count(fix => stored.Contains(fix.Id));
        }

        await ReportAsync(options, parsed, toImport, beforeSince, inFuture, alreadyStored);
        if (!options.Apply)
        {
            await console.Out.WriteLineAsync("Dry run: nothing was written. Add --apply to write the fixes.");
            return Result.Success();
        }

        // Fixes the read above found are not sent again (a rerun makes no write requests); the store still dedupes the rest.
        var toWrite = toImport.Where(fix => !stored.Contains(fix.Id)).ToList();
        var startedAt = timeProvider.GetTimestamp();
        var total = new FixWriteCounts(0, alreadyStored);
        for (var batchStart = 0; batchStart < toWrite.Count; batchStart += BatchSize)
        {
            var written = await store.WriteAsync(toWrite.Skip(batchStart).Take(BatchSize).ToList(), cancellationToken);
            if (written.IsFailure)
            {
                return written.Error;
            }

            total += written.Value;
        }

        // X4: one entry per run, counts only; a failed append throws and the run exits non-zero.
        if (total.Written > 0)
        {
            await auditLog.AppendAsync(
                new AuditEntry(
                    now,
                    ImportActor.Id,
                    options.VesselId,
                    AuditActions.TelemetryImport,
                    "fixes",
                    options.Source,
                    [$"written:{total.Written.ToString(CultureInfo.InvariantCulture)}"]),
                cancellationToken);
        }

        await console.Out.WriteLineAsync($"Applied: {total.Written} fix(es) written, {total.Duplicates} already stored and left as they were.");
        var elapsed = timeProvider.GetElapsedTime(startedAt);
        var perSecond = elapsed > TimeSpan.Zero ? toWrite.Count / elapsed.TotalSeconds : 0;
        await console.Out.WriteLineAsync(
            string.Create(CultureInfo.InvariantCulture, $"Write time: {elapsed.TotalSeconds:0.0} s for {toWrite.Count} fix(es) sent, {perSecond:0.0} per second."));
        return Result.Success();
    }

    private async Task ReportAsync(
        ImportGarminOptions options, GarminKmlResult parsed, IReadOnlyList<PositionFix> toImport, int beforeSince, int inFuture, int alreadyStored)
    {
        var output = console.Out;
        var number = CultureInfo.InvariantCulture;
        await output.WriteLineAsync(options.Apply ? "Import summary" : "Dry run summary");
        await output.WriteLineAsync($"  Placemarks read: {parsed.PlacemarksRead}");
        await output.WriteLineAsync($"  Skipped: {parsed.SkippedTotal}");
        foreach (var (reason, count) in parsed.Skipped.OrderBy(entry => entry.Key))
        {
            await output.WriteLineAsync($"    {reason}: {count}");
        }

        await output.WriteLineAsync($"  Valid fixes: {parsed.Fixes.Count}");
        await output.WriteLineAsync($"  Before --since: {beforeSince}");
        await output.WriteLineAsync($"  More than a day in the future: {inFuture}");
        await output.WriteLineAsync($"  Fixes in range: {toImport.Count}");
        if (toImport.Count > 0)
        {
            await output.WriteLineAsync(
                $"  First fix: {toImport[0].Time.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", number)}, last fix: {toImport[^1].Time.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", number)}");
        }

        await output.WriteLineAsync($"  Source events (counted, not stored): {parsed.Events.Count}");
        foreach (var group in parsed.Events.GroupBy(sourceEvent => sourceEvent.Kind).OrderBy(group => group.Key))
        {
            await output.WriteLineAsync($"    {group.Key}: {group.Count()}");
        }

        await output.WriteLineAsync($"  Already in the store: {alreadyStored}");
        await output.WriteLineAsync($"  {(options.Apply ? "To write" : "Would write")}: {toImport.Count - alreadyStored}");
    }
}
