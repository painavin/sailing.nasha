/*
 * Module Name
 *
 *      PublicCommand.cs
 *
 * Abstract
 *
 *      "NashaApp tracking public": recomputes the public passages (S3, S4, S9). A dry run unless --apply. Prints counts
 *      only: no position, no GPS fix time, no zone name.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.CommandLine;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Options;

using NashaLib.Common;


namespace NashaLib.Tracking;

internal sealed class PublicCommand(PublicPassagesProcessor processor, ProcessRunner runner, INashaConsole console, ProductionGuard guard, IOptions<NashaOptions> nasha)
{
    public const string VerbName = "public";

    public static Command BuildVerb(NashaCli cli)
    {
        ArgumentNullException.ThrowIfNull(cli);

        Option<string> vessel = new("--vessel") { Description = "The vessel id.", DefaultValueFactory = _ => Vessels.Nasha };
        Option<bool> apply = new("--apply") { Description = "Store the result. Without it nothing is written." };
        Option<bool> allowNoZones = new("--allow-no-zones") { Description = "Apply even though no privacy zone is configured (the home berth then shows)." };
        Command verb = new(VerbName, "Recompute the public passages from the stored GPS fixes (dry run unless --apply).")
        {
            vessel,
            apply,
            allowNoZones,
        };
        cli.SetVerbAction<PublicCommand>(
            verb,
            (command, parseResult, cancellationToken) => command.RunAsync(
                parseResult.GetValue(vessel) ?? Vessels.Nasha,
                new PublicPassagesRunOptions { Apply = parseResult.GetValue(apply), AllowNoZones = parseResult.GetValue(allowNoZones) },
                cancellationToken),
            writes: parseResult => parseResult.GetValue(apply));
        return verb;
    }

    public async Task<Result> RunAsync(string vesselId, PublicPassagesRunOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        bool apply = options.Apply;
        Result<PublicPassagesRun> ran;
        if (apply)
        {
            Result<string> actor = CliActor.For(nasha.Value.Environment, guard);
            if (actor.IsFailure)
            {
                return actor.Error;
            }

            // A hand apply takes the run lock for this one step; a dry run touches nothing.
            ran = await runner.RunHandStepAsync(
                new HandStep<PublicPassagesRun>(
                    vesselId,
                    new ProcessRunRequest(actor.Value, ProcessRunSource.Cli),
                    "publicPassages",
                    stepToken => processor.RunAsync(vesselId, options, stepToken)),
                cancellationToken);
        }
        else
        {
            ran = await processor.RunAsync(vesselId, options, cancellationToken);
        }

        if (ran.IsFailure)
        {
            return ran.Error;
        }

        PublicPassagesRun run = ran.Value;
        PublicPassagesResult counts = run.Counts;
        TextWriter output = console.Out;
        CultureInfo number = CultureInfo.InvariantCulture;
        await output.WriteLineAsync(apply ? "Public passages" : "Dry run: public passages");
        await output.WriteLineAsync(string.Create(number, $"  {run.GpsFixesRead} GPS fix(es) read; {counts.LegsFound} stored leg(s) found."));
        foreach (string line in run.Freshness.Lines())
        {
            await output.WriteLineAsync(line);
        }

        await output.WriteLineAsync(string.Create(number, $"  Public passages: {counts.Passages.Count}"));
        await output.WriteLineAsync(string.Create(number, $"  Withheld: {counts.WithheldLatest} latest leg, {counts.WithheldTooRecent} newer than the delay, {counts.WithheldNearLatestGpsFix} too near the newest GPS fix."));
        await output.WriteLineAsync(string.Create(number, $"  Dropped: {counts.DroppedTooShort} leg(s) of under two points, {counts.DroppedOldest} oldest passage(s) over the cap."));
        await output.WriteLineAsync(string.Create(number, $"  Privacy zones: {counts.ZoneGpsFixesRemoved} GPS fix(es) removed, {counts.ZoneSegmentSplits} piece(s) split where a straight run crossed one, {counts.ZonePiecesDropped} piece(s) under two points dropped."));
        await output.WriteLineAsync(string.Create(number, $"  Ignored: {counts.IgnoredFutureGpsFixes} GPS fix(es) dated in the future (their position still holds legs back); {counts.ImplausibleSplits} cut(s) at an impossible speed or the antimeridian."));
        await output.WriteLineAsync(string.Create(number, $"  Hidden by the Owner: {counts.HiddenByOwner} leg(s) removed; {run.HiddenTotal} hidden in all, {run.HiddenUnmatched} matching no stored leg."));
        if (run.ZonesConfigured == 0)
        {
            await output.WriteLineAsync("  Warning: no privacy zones are configured (Nasha:Public:PrivacyZones is empty).");
        }
        await output.WriteLineAsync($"  Record: {run.RecordId}");
        if (!apply)
        {
            await output.WriteLineAsync("Dry run: nothing was written. Add --apply to store the record.");
            return Result.Success();
        }

        await output.WriteLineAsync(run.Changed ? "Applied: the record was written with new passages." : "Applied: the passages are unchanged; only the computed-at time moved.");
        return Result.Success();
    }
}
