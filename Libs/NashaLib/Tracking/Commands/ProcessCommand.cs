/*
 * Module Name
 *
 *      ProcessCommand.cs
 *
 * Abstract
 *
 *      "NashaApp tracking process": cuts the stored GPS fixes into Legs and Stays (D0, D1). A dry run unless --apply; prints
 *      counts and durations only, never a position, a place or a GPS fix time. --rebuild first removes segments of other
 *      splitter versions and keeps the Owner's hidden Legs hidden by id; it warns about those it cannot, and --confirm accepts that (S5).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.CommandLine;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Options;

using NashaLib.Common;


namespace NashaLib.Tracking;

internal sealed class ProcessCommand(PassageLogProcessor processor, ProcessRunner runner, INashaConsole console, ProductionGuard guard, IOptions<NashaOptions> nasha)
{
    public const string VerbName = "process";

    public static Command BuildVerb(NashaCli cli)
    {
        ArgumentNullException.ThrowIfNull(cli);

        Option<string> vessel = new("--vessel") { Description = "The vessel id.", DefaultValueFactory = _ => Vessels.Nasha };
        Option<bool> apply = new("--apply") { Description = "Store the segments. Without it nothing is written." };
        Option<bool> rebuild = new("--rebuild") { Description = "Remove segments of other splitter versions first (needed after a threshold change)." };
        Option<bool> confirm = new("--confirm") { Description = "With --rebuild --apply: accept that hidden passages with no matching leg become visible again." };
        Command verb = new(VerbName, "Cut the stored GPS fixes into legs and stays (dry run unless --apply).")
        {
            vessel,
            apply,
            rebuild,
            confirm,
        };
        cli.SetVerbAction<ProcessCommand>(
            verb,
            (command, parseResult, cancellationToken) => command.RunAsync(
                new SegmentRunRequest(parseResult.GetValue(vessel) ?? Vessels.Nasha) { Apply = parseResult.GetValue(apply), Rebuild = parseResult.GetValue(rebuild), ConfirmHiddenLoss = parseResult.GetValue(confirm) },
                cancellationToken),
            writes: parseResult => parseResult.GetValue(apply));
        return verb;
    }

    public async Task<Result> RunAsync(SegmentRunRequest request, CancellationToken cancellationToken)
    {
        Stopwatch watch = Stopwatch.StartNew();
        Result<SegmentsRun> ran;
        if (request.Apply)
        {
            Result<string> actor = CliActor.For(nasha.Value.Environment, guard);
            if (actor.IsFailure)
            {
                return actor.Error;
            }

            // A hand apply takes the run lock for this one step; a dry run touches nothing.
            ran = await runner.RunHandStepAsync(
                new HandStep<SegmentsRun>(
                    request.VesselId,
                    new ProcessRunRequest(actor.Value, ProcessRunSource.Cli) { Rebuild = request.Rebuild, ConfirmHiddenLoss = request.ConfirmHiddenLoss },
                    "passageLog",
                    stepToken => processor.RunAsync(request, stepToken)),
                cancellationToken);
        }
        else
        {
            ran = await processor.RunAsync(request, cancellationToken);
        }

        if (ran.IsFailure)
        {
            return ran.Error;
        }

        SegmentsRun run = ran.Value;
        LegStaySplit split = run.Split;
        CultureInfo number = CultureInfo.InvariantCulture;
        TextWriter output = console.Out;
        await output.WriteLineAsync(request.Apply ? "Segments" : "Dry run: segments");
        await output.WriteLineAsync(string.Create(number, $"  Splitter version: {run.SplitterVersion}"));
        await output.WriteLineAsync(string.Create(number, $"  GPS fixes read: {split.GpsFixesRead} ({split.Accepted} accepted, {split.Outliers} dropped as outliers, {split.Invalid} invalid, {split.Duplicates} duplicate)"));
        await output.WriteLineAsync(string.Create(number, $"  Legs: {split.Legs}; Stays: {split.Stays}; gaps: {split.Gaps}"));
        await output.WriteLineAsync(string.Create(number, $"  Dropped legs of too few GPS fixes: {split.DroppedLegs} ({split.DroppedLegGpsFixes} GPS fix(es))"));
        await output.WriteLineAsync(string.Create(number, $"  Longest segment: {Format(run.Longest)}; shortest: {Format(run.Shortest)}"));
        await output.WriteLineAsync(string.Create(number, $"  Store: {run.Written.Created} to create, {run.Written.Updated} to update, {run.Written.Unchanged} unchanged, {run.Removed} to remove"));
        if (run.OtherVersionKept > 0)
        {
            await output.WriteLineAsync(string.Create(number, $"  {run.OtherVersionKept} segment(s) of another splitter version are stored: add --rebuild to replace them."));
        }

        if (run.HiddenKept > 0 || run.HiddenLost > 0)
        {
            await output.WriteLineAsync(string.Create(number, $"  Hidden passages: {run.HiddenKept} keep their setting, {run.HiddenLost} have no matching leg after the run."));
        }

        if (run.HiddenStaysKept > 0 || run.HiddenStaysLost > 0 || run.StayKindsKept > 0 || run.StayKindsLost > 0)
        {
            await output.WriteLineAsync(string.Create(number, $"  Stays: {run.HiddenStaysKept} hidden and {run.StayKindsKept} kinds you set keep their setting; {run.HiddenStaysLost} hidden and {run.StayKindsLost} kinds you set have no matching stay after the run."));
        }

        if (run.Loss.Total > 0)
        {
            await output.WriteLineAsync(string.Create(number, $"  WARNING: {PassageLogProcessor.LossMessage(run.Loss)}"));
        }

        await output.WriteLineAsync($"  Record: {run.RecordId}");
        await output.WriteLineAsync(request.Apply ? "Applied." : run.Loss.Total > 0 && request.Rebuild ? "Dry run: nothing was written. Add --apply --confirm to store the segments." : "Dry run: nothing was written. Add --apply to store the segments.");
        await output.WriteLineAsync(string.Create(number, $"Took {watch.Elapsed.TotalSeconds:0.0} s"));
        return Result.Success();
    }

    private static string Format(TimeSpan span) => string.Create(CultureInfo.InvariantCulture, $"{(int)span.TotalHours}h{span.Minutes:00}m");
}
