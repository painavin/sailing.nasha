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
 *      prints counts and durations and the run's pinned end (a UTC time), never
 *      a position or a place. --reprocess first removes every stored segment and works them all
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
                "Store the segments in one run that takes the run lock and goes to the end. Without it nothing is written.",
        };
        Option<bool> reprocess = new("--reprocess")
        {
            Description =
                "Derive every segment again, including their time zones, write them all and then remove the stale ones (the one way to apply a changed rule to the stored ones).",
        };
        Command verb = new(
            VerbName,
            "Process the GPS fixes not yet processed into legs and stays, looping until nothing is left (dry run unless --apply). Use --reprocess to work out everything again."
        )
        {
            vessel,
            apply,
            reprocess,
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
                        Reprocess = parseResult.GetValue(reprocess),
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

            // A hand apply takes the run lock for this one step and runs to
            // the end. A dry run touches nothing.
            ran = await ApplyAsync(request, actor.Value, cancellationToken);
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

        if (run.PinnedEnd is DateTimeOffset pinnedEnd)
        {
            await output.WriteLineAsync(
                string.Create(
                    number,
                    $"  Processed up to: {pinnedEnd.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", number)}"
                )
            );
        }

        await output.WriteLineAsync($"  Record: {run.RecordId}");
        await output.WriteLineAsync(
            request.Apply ? "Applied."
            : run.Loss.Total > 0 && request.Reprocess
                ? "Dry run: nothing was written. The WARNING above is what --apply would lose; add --apply to store the segments."
            : "Dry run: nothing was written. Add --apply to store the segments."
        );
        await output.WriteLineAsync(
            string.Create(number, $"Took {watch.Elapsed.TotalSeconds:0.0} s")
        );
        return Result.Success();
    }

    private Task<Result<SegmentsRun>> ApplyAsync(
        SegmentRunRequest request,
        string actor,
        CancellationToken cancellationToken
    )
    {
        SegmentRunRequest apply = new(request.VesselId)
        {
            Apply = true,
            Reprocess = request.Reprocess,
            ConfirmHiddenLoss = request.ConfirmHiddenLoss,
            Actor = actor,
            Source = "cli",
        };
        return runner.RunHandStepAsync(
            new HandStep<SegmentsRun>(
                request.VesselId,
                new ProcessRunRequest(actor, ProcessRunSource.Cli)
                {
                    Reprocess = request.Reprocess,
                    ConfirmHiddenLoss = request.ConfirmHiddenLoss,
                },
                (lease, stepToken) =>
                    processor.RunAsync(
                        new SegmentRunRequest(apply.VesselId)
                        {
                            Apply = true,
                            Reprocess = apply.Reprocess,
                            ConfirmHiddenLoss = apply.ConfirmHiddenLoss,
                            Actor = apply.Actor,
                            Source = apply.Source,
                            Lease = lease,
                        },
                        stepToken
                    )
            )
            {
                LateDuringRun = run => run.LateDuringRun,
            },
            cancellationToken
        );
    }

    private static string Format(TimeSpan span) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"{(int)span.TotalHours}h{span.Minutes:00}m"
        );
}
