/*
 * Module Name
 *
 *      StatsCommand.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-serving.md section 6
 *
 * Abstract
 *
 *      "NashaApp tracking stats": recomputes the public lifetime counters. A
 *      dry run unless --apply; prints the aggregate numbers, the cutoff and the
 *      record id, never a position or a GPS fix time.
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

internal sealed class StatsCommand(
    LifetimeStatsProcessor processor,
    ProcessRunner runner,
    INashaConsole console,
    ProductionGuard guard,
    IOptions<NashaOptions> nasha
)
{
    public const string VerbName = "stats";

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
            Description = "Store the result. Without it nothing is written.",
        };
        Command verb = new(
            VerbName,
            "Recompute the public lifetime stats from the stored GPS fixes (dry run unless --apply)."
        )
        {
            vessel,
            apply,
        };
        cli.SetVerbAction<StatsCommand>(
            verb,
            (command, parseResult, cancellationToken) =>
                command.RunAsync(
                    parseResult.GetValue(vessel) ?? Vessels.Nasha,
                    parseResult.GetValue(apply),
                    cancellationToken
                ),
            writes: parseResult => parseResult.GetValue(apply)
        );
        return verb;
    }

    public async Task<Result> RunAsync(
        string vesselId,
        bool apply,
        CancellationToken cancellationToken
    )
    {
        Result<LifetimeStatsRun> ran;
        if (apply)
        {
            Result<string> actor = CliActor.For(nasha.Value.Environment, guard);
            if (actor.IsFailure)
            {
                return actor.Error;
            }

            // A hand apply takes the run lock for this one step; a dry run
            // touches nothing.
            ran = await runner.RunHandStepAsync(
                new HandStep<LifetimeStatsRun>(
                    vesselId,
                    new ProcessRunRequest(actor.Value, ProcessRunSource.Cli),
                    (lease, stepToken) =>
                        processor.RunAsync(
                            new LifetimeStatsRunRequest(vesselId, actor.Value)
                            {
                                Apply = true,
                                Source = "cli",
                                Lease = lease,
                            },
                            stepToken
                        )
                )
                {
                    Steps = ProcessSteps.Stats,
                },
                cancellationToken
            );
        }
        else
        {
            ran = await processor.RunAsync(
                vesselId,
                apply: false,
                string.Empty,
                cancellationToken
            );
        }

        if (ran.IsFailure)
        {
            return ran.Error;
        }

        LifetimeStatsRun run = ran.Value;
        LifetimeStats stats = run.Stats;
        CultureInfo number = CultureInfo.InvariantCulture;
        TextWriter output = console.Out;
        await output.WriteLineAsync(
            apply ? "Lifetime stats" : "Dry run: lifetime stats"
        );
        await output.WriteLineAsync(
            string.Create(
                number,
                $"  Miles sailed: {stats.MilesSailedNm:0.0} nm"
            )
        );
        await output.WriteLineAsync(
            string.Create(number, $"  Passages: {stats.Passages}")
        );
        await output.WriteLineAsync(
            string.Create(number, $"  Nights at anchor: {stats.NightsAtAnchor}")
        );
        await output.WriteLineAsync(
            string.Create(
                number,
                $"  Nights on moorings: {stats.NightsOnMooring}"
            )
        );
        await output.WriteLineAsync(
            string.Create(
                number,
                $"  Nights in marinas: {stats.NightsInMarina}"
            )
        );
        await output.WriteLineAsync(
            string.Create(
                number,
                $"  Nights on passage: {stats.NightsOnPassage}"
            )
        );
        await output.WriteLineAsync(
            string.Create(number, $"  Days sailed: {stats.DaysSailed}")
        );
        await output.WriteLineAsync(
            string.Create(
                number,
                $"  Countries visited: {stats.CountriesVisited}"
            )
        );
        await output.WriteLineAsync(
            string.Create(
                number,
                $"  Counted from {stats.Since:yyyy-MM-dd'T'HH:mm:ss'Z'} (live, no delay); {run.LegsRead} stored leg(s) read."
            )
        );
        foreach (string line in run.Freshness.Lines())
        {
            await output.WriteLineAsync(line);
        }

        await output.WriteLineAsync($"  Record: {run.RecordId}");
        if (!apply)
        {
            await output.WriteLineAsync(
                "Dry run: nothing was written. Add --apply to store the record."
            );
            return Result.Success();
        }

        await output.WriteLineAsync(
            run.Changed
                ? "Applied: the record was written with new numbers."
                : "Applied: the numbers are unchanged; only the computed-at time moved."
        );
        return Result.Success();
    }
}
