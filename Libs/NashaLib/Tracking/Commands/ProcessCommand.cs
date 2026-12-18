/*
 * Module Name
 *
 *      ProcessCommand.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-processing.md section 5.3
 *      docs/architecture/tracking/gps-fix-privacy.md section 9
 *
 * Abstract
 *
 *      "NashaApp tracking process": cuts the stored GPS fixes into Legs and
 *      Stays (D0, gps-fix-processing section 5.3). A dry run unless --apply;
 *      prints counts and durations only, never a position, a place or a GPS fix
 *      time. --rebuild first removes every stored segment and works them all
 *      out again, and keeps the Owner's hidden Legs hidden by id; it warns
 *      about those it cannot; --apply accepts that.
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

internal sealed class ProcessCommand(
    PassageLogProcessor processor,
    ProcessRunner runner,
    INashaConsole console,
    ProductionGuard guard,
    IOptions<NashaOptions> nasha
)
{
    public const string VerbName = "process";

    public static Command BuildVerb(NashaCli cli)
    {
        ArgumentNullException.ThrowIfNull(cli);

        Option<string> vessel = new("--vessel")
        {
            Description = "The vessel id.",
            DefaultValueFactory = _ => Vessels.Nasha,
        };
        Option<bool> apply = new("--apply")
        {
            Description =
                "Store the segments, in loops that each stop a margin before the run budget and start again until nothing is left. Without it nothing is written.",
        };
        Option<bool> rebuild = new("--rebuild")
        {
            Description =
                "Remove every stored segment first and derive them all again, including their time zones (the one way to apply a changed rule to the stored ones).",
        };
        Command verb = new(
            VerbName,
            "Process the GPS fixes not yet processed into legs and stays, looping until nothing is left (dry run unless --apply). Use --rebuild to work out everything again."
        )
        {
            vessel,
            apply,
            rebuild,
        };
        cli.SetVerbAction<ProcessCommand>(
            verb,
            (command, parseResult, cancellationToken) =>
                command.RunAsync(
                    new SegmentRunRequest(
                        parseResult.GetValue(vessel) ?? Vessels.Nasha
                    )
                    {
                        Apply = parseResult.GetValue(apply),
                        Rebuild = parseResult.GetValue(rebuild),
                        ConfirmHiddenLoss = true,
                    },
                    cancellationToken
                ),
            writes: parseResult => parseResult.GetValue(apply)
        );
        return verb;
    }

    public async Task<Result> RunAsync(
        SegmentRunRequest request,
        CancellationToken cancellationToken
    )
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

            // A hand apply takes the run lock for this one step, and starts
            // again where the loop stopped until nothing is left; each loop
            // takes and releases the lease. A rebuild cannot stop part way, so
            // it is one loop and renews its lease while it runs. A dry run
            // touches nothing.
            ran = await ApplyInLoopsAsync(
                request,
                actor.Value,
                watch,
                cancellationToken
            );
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
        await output.WriteLineAsync(
            request.Apply ? "Segments" : "Dry run: segments"
        );
        await output.WriteLineAsync(
            string.Create(
                number,
                $"  GPS fixes read: {split.GpsFixesRead} ({split.Accepted} accepted, {split.Outliers} dropped as outliers, {split.Invalid} invalid, {split.Duplicates} duplicate)"
            )
        );
        await output.WriteLineAsync(
            string.Create(
                number,
                $"  Legs: {split.Legs}; Stays: {split.Stays}; gaps: {split.Gaps}"
            )
        );
        await output.WriteLineAsync(
            string.Create(
                number,
                $"  Dropped legs of too few GPS fixes: {split.DroppedLegs} ({split.DroppedLegGpsFixes} GPS fix(es))"
            )
        );
        await output.WriteLineAsync(
            string.Create(
                number,
                $"  Longest segment: {Format(run.Longest)}; shortest: {Format(run.Shortest)}"
            )
        );
        await output.WriteLineAsync(
            string.Create(
                number,
                $"  Store: {run.Written.Created} to create, {run.Written.Updated} to update, {run.Written.Unchanged} unchanged, {run.Removed} to remove"
            )
        );
        if (run.HiddenKept > 0 || run.HiddenLost > 0)
        {
            await output.WriteLineAsync(
                string.Create(
                    number,
                    $"  Hidden passages: {run.HiddenKept} keep their setting, {run.HiddenLost} have no matching leg after the run."
                )
            );
        }

        if (
            run.HiddenStaysKept > 0
            || run.HiddenStaysLost > 0
            || run.StayKindsKept > 0
            || run.StayKindsLost > 0
        )
        {
            await output.WriteLineAsync(
                string.Create(
                    number,
                    $"  Stays: {run.HiddenStaysKept} hidden and {run.StayKindsKept} kinds you set keep their setting; {run.HiddenStaysLost} hidden and {run.StayKindsLost} kinds you set have no matching stay after the run."
                )
            );
        }

        if (run.StayPlacesKept > 0 || run.StayPlacesLost > 0)
        {
            await output.WriteLineAsync(
                string.Create(
                    number,
                    $"  Stay place names you set: {run.StayPlacesKept} keep their setting, {run.StayPlacesLost} have no matching stay after the run."
                )
            );
        }

        if (run.Loss.Total > 0)
        {
            await output.WriteLineAsync(
                string.Create(
                    number,
                    $"  WARNING: {PassageLogProcessor.LossMessage(run.Loss)}"
                )
            );
        }

        await output.WriteLineAsync($"  Record: {run.RecordId}");
        await output.WriteLineAsync(
            request.Apply ? "Applied."
            : run.Loss.Total > 0 && request.Rebuild
                ? "Dry run: nothing was written. The WARNING above is what --apply would lose; add --apply to store the segments."
            : "Dry run: nothing was written. Add --apply to store the segments."
        );
        await output.WriteLineAsync(
            string.Create(number, $"Took {watch.Elapsed.TotalSeconds:0.0} s")
        );
        return Result.Success();
    }

    private async Task<Result<SegmentsRun>> ApplyInLoopsAsync(
        SegmentRunRequest request,
        string actor,
        Stopwatch watch,
        CancellationToken cancellationToken
    )
    {
        SegmentsRun? total = null;
        int loopIdx = 0;
        while (true)
        {
            loopIdx++;
            SegmentRunRequest loopRequest = new(request.VesselId)
            {
                Apply = true,
                Rebuild = request.Rebuild,
                ConfirmHiddenLoss = request.ConfirmHiddenLoss,
                StopAt = request.Rebuild ? null : runner.StopAtFromNow(),
                Actor = actor,
                Source = "cli",
            };
            Result<SegmentsRun> ran = await runner.RunHandStepAsync(
                new HandStep<SegmentsRun>(
                    request.VesselId,
                    new ProcessRunRequest(actor, ProcessRunSource.Cli)
                    {
                        Rebuild = request.Rebuild,
                        ConfirmHiddenLoss = request.ConfirmHiddenLoss,
                    },
                    stepToken => processor.RunAsync(loopRequest, stepToken)
                )
                {
                    IsComplete = run => !run.Stopped,
                },
                cancellationToken
            );
            if (ran.IsFailure)
            {
                return ran.Error;
            }

            total = total is null
                ? ran.Value
                : PassageLogProcessor.Merge(total, ran.Value);
            if (!request.Rebuild)
            {
                // Counts and plain words only, never a position, a time or a
                // zone.
                SegmentsRun loop = ran.Value;
                CultureInfo number = CultureInfo.InvariantCulture;
                await console.Out.WriteLineAsync(
                    string.Create(
                        number,
                        $"Loop {loopIdx}: {loop.Chunks:N0} chunks, {loop.Split.GpsFixesRead:N0} GPS fixes processed, {loop.Written.Created + loop.Written.Updated:N0} segments written, {(loop.Stopped ? "more left" : "nothing left")}, {watch.Elapsed.TotalSeconds:0} s so far"
                    )
                );
            }

            if (!ran.Value.Stopped)
            {
                if (!request.Rebuild)
                {
                    await console.Out.WriteLineAsync(
                        string.Create(
                            CultureInfo.InvariantCulture,
                            $"Done in {loopIdx} {(loopIdx == 1 ? "loop" : "loops")}, nothing left to process"
                        )
                    );
                }

                return total with
                {
                    Stopped = false,
                };
            }
        }
    }

    private static string Format(TimeSpan span) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"{(int)span.TotalHours}h{span.Minutes:00}m"
        );
}
