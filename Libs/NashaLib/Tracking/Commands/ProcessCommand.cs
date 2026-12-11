/*
 * Module Name
 *
 *      ProcessCommand.cs
 *
 * Abstract
 *
 *      "NashaApp tracking process": cuts the stored GPS fixes into Legs and Stays (D0, D1). A dry run unless --apply; prints
 *      counts and durations only, never a position, a place or a GPS fix time. --rebuild first removes segments of other
 *      splitter versions.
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
using System.Threading;
using System.Threading.Tasks;

using NashaLib.Common;


namespace NashaLib.Tracking;

internal sealed class ProcessCommand(PassageLogProcessor processor, INashaConsole console)
{
    public const string VerbName = "process";

    public static Command BuildVerb(NashaCli cli)
    {
        ArgumentNullException.ThrowIfNull(cli);

        var vessel = new Option<string>("--vessel") { Description = "The vessel id.", DefaultValueFactory = _ => Vessels.Nasha };
        var apply = new Option<bool>("--apply") { Description = "Store the segments. Without it nothing is written." };
        var rebuild = new Option<bool>("--rebuild") { Description = "Remove segments of other splitter versions first (needed after a threshold change)." };
        var verb = new Command(VerbName, "Cut the stored GPS fixes into legs and stays (dry run unless --apply).")
        {
            vessel,
            apply,
            rebuild,
        };
        cli.SetVerbAction<ProcessCommand>(
            verb,
            (command, parseResult, cancellationToken) => command.RunAsync(
                new SegmentRunRequest(parseResult.GetValue(vessel) ?? Vessels.Nasha) { Apply = parseResult.GetValue(apply), Rebuild = parseResult.GetValue(rebuild) },
                cancellationToken),
            writes: parseResult => parseResult.GetValue(apply));
        return verb;
    }

    public async Task<Result> RunAsync(SegmentRunRequest request, CancellationToken cancellationToken)
    {
        var watch = Stopwatch.StartNew();
        var ran = await processor.RunAsync(request, cancellationToken);
        if (ran.IsFailure)
        {
            return ran.Error;
        }

        var run = ran.Value;
        var split = run.Split;
        var number = CultureInfo.InvariantCulture;
        var output = console.Out;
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

        await output.WriteLineAsync($"  Record: {run.RecordId}");
        await output.WriteLineAsync(request.Apply ? "Applied." : "Dry run: nothing was written. Add --apply to store the segments.");
        await output.WriteLineAsync(string.Create(number, $"Took {watch.Elapsed.TotalSeconds:0.0} s"));
        return Result.Success();
    }

    private static string Format(TimeSpan span) => string.Create(CultureInfo.InvariantCulture, $"{(int)span.TotalHours}h{span.Minutes:00}m");
}
