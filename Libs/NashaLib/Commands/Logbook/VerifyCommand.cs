/*
 * Module Name
 *
 *      VerifyCommand.cs
 *
 * Abstract
 *
 *      "NashaApp logbook verify": read-only consistency report over the raw stored logbook documents. Writes nothing and has no
 *      --apply; the checks themselves are VerifyRules.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.CommandLine;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using NashaLib.Domain;
using NashaLib.Domain.Logbook;
using NashaLib.Storage;

namespace NashaLib.Commands;

public sealed class VerifyOptions
{
    public string VesselId { get; set; } = Vessels.Nasha;
}

internal sealed class VerifyCommand(INashaConsole console, ILogbookDocuments? documents = null, OrphanScanner? orphanScanner = null)
{
    public const string VerbName = "verify";

    public static Command BuildVerb(NashaCli cli)
    {
        ArgumentNullException.ThrowIfNull(cli);

        var vessel = new Option<string>("--vessel") { Description = "The vessel id.", DefaultValueFactory = _ => Vessels.Nasha };
        var verb = new Command(VerbName, "Check the logbook for inconsistencies and print a report (read-only).") { vessel };
        cli.SetVerbAction<VerifyCommand>(
            verb,
            (command, parseResult, cancellationToken) => command.RunAsync(
                new VerifyOptions { VesselId = parseResult.GetValue(vessel) ?? Vessels.Nasha }, cancellationToken),
            writes: _ => false);
        return verb;
    }

    public async Task<Result> RunAsync(VerifyOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (!Vessels.IsKnown(options.VesselId))
        {
            return Error.NotFound("There is no such vessel.");
        }

        if (documents is null)
        {
            return Error.Validation("This needs stored documents: use --env local with Nasha:Storage:Provider Sqlite, or --env prod.");
        }

        var stored = await documents.QueryAsync(options.VesselId, new LogbookQuery(LogbookQueryKind.All), cancellationToken);

        // People are portal-wide and live in the Nasha partition (decision #43), so another vessel's owners resolve there.
        var otherPeople = options.VesselId == Vessels.Nasha
            ? []
            : (await documents.QueryAsync(Vessels.Nasha, new LogbookQuery(LogbookQueryKind.People), cancellationToken))
                .Select(person => (string?)person.Body["objectId"] ?? string.Empty).ToList();
        var report = VerifyRules.Verify(options.VesselId, [.. stored.Select(document => document.Body)], otherPeople);

        var output = console.Out;
        await output.WriteLineAsync($"Logbook verification, vessel {options.VesselId}");
        foreach (var check in report.Checks)
        {
            await output.WriteLineAsync(check.Problems == 0
                ? $"  [OK]      {check.Number}. {check.Name}"
                : $"  [PROBLEM] {check.Number}. {check.Name}: {check.Problems} (e.g. {string.Join(", ", check.Examples)})");
            foreach (var note in check.Notes)
            {
                await output.WriteLineAsync($"            {note}");
            }
        }

        var unreadable = await WriteOrphansAsync(options.VesselId, cancellationToken);
        var clean = report.Problems == 0 && !unreadable;
        await output.WriteLineAsync(clean ? "All checks passed" : $"{report.Problems} problems found");
        return clean ? Result.Success() : Error.Validation("The logbook has inconsistencies; see the report above.");
    }

    // Read-only count for the report; not a "problem", since clean-orphans is the fix and only a stop would need a person.
    private async Task<bool> WriteOrphansAsync(string vesselId, CancellationToken cancellationToken)
    {
        if (orphanScanner is null)
        {
            return false;
        }

        Result<OrphanReport> scan;
        try
        {
            scan = await orphanScanner.ScanAsync(vesselId, TimeSpan.FromHours(CleanOrphansCommand.DefaultMinAgeHours), cancellationToken);
        }
        catch (System.IO.InvalidDataException unreadable)
        {
            // Reported and counted as a failure, not hidden: the app cannot read this document (decision #83).
            await console.Out.WriteLineAsync($"  [PROBLEM] Orphan media files: a document could not be read: {unreadable.Message}");
            return true;
        }

        await console.Out.WriteLineAsync(scan.IsFailure
            ? $"  [SKIPPED] Orphan media files: {scan.Error.Message}"
            : scan.Value.Orphans.Count == 0
                ? $"  [OK]      Orphan media files: none among {scan.Value.Scanned} file(s)"
                : $"  [INFO]    Orphan media files: {scan.Value.Orphans.Count} ({scan.Value.Count(OrphanReason.MissingNote)} note gone, "
                    + $"{scan.Value.Count(OrphanReason.MissingAttachment)} no such attachment), {scan.Value.OrphanBytes} bytes; run logbook clean-orphans");
        return false;
    }
}
