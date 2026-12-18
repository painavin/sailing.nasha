/*
 * Module Name
 *
 *      VisitRollupService.cs
 *
 * Reference
 *
 *      docs/architecture/common/visit-telemetry.md section 5
 *
 * Abstract
 *
 *      The nightly roll-up: for each complete day not yet added, reads that
 *      day's visits (people only) grouped by country, region and path from
 *      Application Insights and adds them to the lifetime totals. Run by the
 *      timer in NashaFn and by `NashaApp job run VisitRollup`. A day that
 *      cannot be read stops the run and fails loudly; the next run catches up.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace NashaLib.Common.Visits;

public sealed record VisitRollupOutcome(int DaysAdded, int DaysSkipped);

public sealed class VisitRollupService(
    IVisitLogs logs,
    VisitTotalsStore store,
    TimeProvider timeProvider,
    ILogger<VisitRollupService> logger
)
{
    public async Task<Result<VisitRollupOutcome>> RunAsync(
        CancellationToken cancellationToken
    )
    {
        if (!logs.IsAvailable)
        {
            logger.LogInformation("Visit roll-up skipped: no visit data here.");
            return new VisitRollupOutcome(0, 0);
        }

        Result<VisitTotals> read = await store.GetAsync(cancellationToken);
        if (read.IsFailure)
        {
            return read.Error;
        }

        IReadOnlyList<DateTimeOffset> days = VisitRollupRule.DaysToRoll(
            read.Value,
            timeProvider.GetUtcNow()
        );
        int added = 0;
        int skipped = 0;
        foreach (DateTimeOffset day in days)
        {
            IReadOnlyList<VisitTotalRow> rows = await ReadDayAsync(
                day,
                cancellationToken
            );
            Result<bool> stored = await store.AddDayAsync(
                day,
                rows,
                cancellationToken
            );
            if (stored.IsFailure)
            {
                return stored.Error;
            }

            if (stored.Value)
            {
                added++;
            }
            else
            {
                skipped++;
            }
        }

        logger.LogInformation(
            "Visit roll-up added {Added} day(s), skipped {Skipped}.",
            added,
            skipped
        );
        return new VisitRollupOutcome(added, skipped);
    }

    private async Task<IReadOnlyList<VisitTotalRow>> ReadDayAsync(
        DateTimeOffset day,
        CancellationToken cancellationToken
    )
    {
        IReadOnlyList<IReadOnlyDictionary<string, object?>> found =
            await logs.QueryAsync(VisitQueries.Day(day), cancellationToken);
        List<VisitTotalRow> rows = [];
        foreach (IReadOnlyDictionary<string, object?> row in found)
        {
            rows.Add(
                new VisitTotalRow(
                    VisitRow.Text(row, "country"),
                    VisitRow.Text(row, "region"),
                    VisitRow.Text(row, "path") ?? "/",
                    VisitRow.Long(row, "visits"),
                    VisitRow.Long(row, "totalMs")
                )
            );
        }

        return rows;
    }
}
