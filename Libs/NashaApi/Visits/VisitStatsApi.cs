/*
 * Module Name
 *
 *      VisitStatsApi.cs
 *
 * Reference
 *
 *      docs/architecture/common/visit-telemetry.md section 5
 *      docs/architecture/common/visit-telemetry.md section 7
 *
 * Abstract
 *
 *      GET /api/stats/visits, Owner only: every other caller, signed in or
 *      not, gets a 404 as if the route did not exist. Reads today, 7 days
 *      and 30 days, the busiest pages and places and the latest visits from
 *      Application Insights, and the lifetime totals from the settings store.
 *      The answer is cached for a minute per instance after the role check.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Common.Visits;

namespace NashaApi.Apis;

public sealed class VisitStatsApi(
    IVisitLogs logs,
    VisitTotalsStore totals,
    RoleGuard roleGuard,
    TimeProvider timeProvider
)
{
    public const string PeriodToday = "today";

    public const string Period7Days = "7d";

    public const string Period30Days = "30d";

    // The detail is kept 90 days (the workspace retention).
    public const int LatestDays = 90;

    public static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(60);

    private readonly SemaphoreSlim _gate = new(1, 1);

    private VisitStatsResponse? _cached;

    private DateTimeOffset _cachedAt;

    // A 404, never a 403: a caller without the role learns nothing.
    public Result CheckAccess(NashaPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);

        return roleGuard.RequireRole(principal, Role.Owner).IsSuccess
            ? Result.Success()
            : Error.NotFound("Not found.");
    }

    public async Task<Result<VisitStatsResponse>> GetAsync(
        NashaPrincipal principal,
        CancellationToken cancellationToken
    )
    {
        Result access = CheckAccess(principal);
        if (access.IsFailure)
        {
            return access.Error;
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            DateTimeOffset now = timeProvider.GetUtcNow();
            if (
                _cached is not null
                && now >= _cachedAt
                && now - _cachedAt < CacheFor
            )
            {
                return _cached;
            }

            Result<VisitLifetime> lifetime = await ReadLifetimeAsync(
                cancellationToken
            );
            if (lifetime.IsFailure)
            {
                return lifetime.Error;
            }

            VisitStatsResponse built = logs.IsAvailable
                ? await BuildAsync(now, lifetime.Value, cancellationToken)
                : new VisitStatsResponse(false, [], [], null, lifetime.Value);
            _cached = built;
            _cachedAt = now;
            return built;
        }
        finally
        {
            _gate.Release();
        }
    }

    // The start of each period; "today" is since 00:00 UTC.
    public static IReadOnlyList<(string Name, DateTimeOffset From)> Periods(
        DateTimeOffset now
    ) =>
        [
            (PeriodToday, VisitRollupRule.DayStart(now)),
            (Period7Days, now.AddDays(-7)),
            (Period30Days, now.AddDays(-30)),
        ];

    private async Task<VisitStatsResponse> BuildAsync(
        DateTimeOffset now,
        VisitLifetime lifetime,
        CancellationToken cancellationToken
    )
    {
        // The visits end a little after now, so the newest are not cut off.
        DateTimeOffset to = now.AddHours(1);
        IReadOnlyList<(string Name, DateTimeOffset From)> periods = Periods(
            now
        );
        Task<VisitPeriod>[] periodTasks =
        [
            .. periods.Select(period =>
                ReadPeriodAsync(period.Name, period.From, to, cancellationToken)
            ),
        ];
        Task<IReadOnlyList<IReadOnlyDictionary<string, object?>>> latestTask =
            logs.QueryAsync(
                VisitQueries.Latest(
                    now.AddDays(-LatestDays),
                    to,
                    VisitsRoutes.LatestPageSize + 1
                ),
                cancellationToken
            );
        Task[] all = [.. periodTasks, latestTask];
        await Task.WhenAll(all);

        VisitLatestPage first = ToPage(latestTask.Result);
        return new VisitStatsResponse(
            true,
            [.. periodTasks.Select(task => task.Result)],
            first.Lines,
            first.Next,
            lifetime
        );
    }

    // The next page of the latest visits, older than before (exclusive).
    // A missing or unreadable before is a 400, not the first page.
    public async Task<Result<VisitLatestPage>> GetLatestAsync(
        NashaPrincipal principal,
        string? before,
        CancellationToken cancellationToken
    )
    {
        Result access = CheckAccess(principal);
        if (access.IsFailure)
        {
            return access.Error;
        }

        if (
            !DateTimeOffset.TryParse(
                before,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal
                    | DateTimeStyles.AdjustToUniversal,
                out DateTimeOffset limit
            )
        )
        {
            return Error.Validation("The before time isn't valid.");
        }

        if (!logs.IsAvailable)
        {
            return new VisitLatestPage([], null);
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        IReadOnlyList<IReadOnlyDictionary<string, object?>> rows =
            await logs.QueryAsync(
                VisitQueries.Latest(
                    now.AddDays(-LatestDays),
                    limit,
                    VisitsRoutes.LatestPageSize + 1
                ),
                cancellationToken
            );
        return ToPage(rows);
    }

    // The extra row only says that older visits exist: it is not shown.
    private static VisitLatestPage ToPage(
        IReadOnlyList<IReadOnlyDictionary<string, object?>> rows
    )
    {
        List<VisitLine> lines = [];
        foreach (
            IReadOnlyDictionary<string, object?> row in rows.Take(
                VisitsRoutes.LatestPageSize
            )
        )
        {
            lines.Add(
                new VisitLine(
                    VisitRow.Time(row, "t"),
                    VisitRow.Text(row, "city"),
                    VisitRow.Text(row, "region"),
                    VisitRow.Text(row, "country"),
                    VisitRow.Text(row, "path") ?? "/",
                    VisitRow.Double(row, "ms") / 1000,
                    VisitRow.Bool(row, "isBot")
                )
            );
        }

        bool more = rows.Count > VisitsRoutes.LatestPageSize;
        return new VisitLatestPage(
            lines,
            more && lines.Count > 0 ? lines[^1].At : null
        );
    }

    private async Task<VisitPeriod> ReadPeriodAsync(
        string name,
        DateTimeOffset from,
        DateTimeOffset to,
        CancellationToken cancellationToken
    )
    {
        Task<IReadOnlyList<IReadOnlyDictionary<string, object?>>> summary =
            logs.QueryAsync(VisitQueries.Summary(from, to), cancellationToken);
        Task<IReadOnlyList<IReadOnlyDictionary<string, object?>>> pages =
            logs.QueryAsync(VisitQueries.TopPages(from, to), cancellationToken);
        Task<IReadOnlyList<IReadOnlyDictionary<string, object?>>> places =
            logs.QueryAsync(
                VisitQueries.TopPlaces(from, to),
                cancellationToken
            );
        await Task.WhenAll(summary, pages, places);

        // A summary over no visits is one row of zeros; none is zeros too.
        IReadOnlyDictionary<string, object?>? total =
            summary.Result.FirstOrDefault();
        long timed = total is null ? 0 : VisitRow.Long(total, "timed");
        double totalSeconds = total is null
            ? 0
            : VisitRow.Double(total, "totalMs") / 1000;
        return new VisitPeriod(
            name,
            total is null ? 0 : (int)VisitRow.Long(total, "visits"),
            total is null ? 0 : (int)VisitRow.Long(total, "botVisits"),
            timed > 0 ? totalSeconds / timed : 0,
            totalSeconds,
            [
                .. pages.Result.Select(row => new VisitCount(
                    VisitRow.Text(row, "path") ?? "/",
                    (int)VisitRow.Long(row, "visits")
                )),
            ],
            [
                .. places.Result.Select(row => new VisitPlaceCount(
                    VisitRow.Text(row, "city"),
                    VisitRow.Text(row, "region"),
                    VisitRow.Text(row, "country"),
                    (int)VisitRow.Long(row, "visits")
                )),
            ]
        );
    }

    private async Task<Result<VisitLifetime>> ReadLifetimeAsync(
        CancellationToken cancellationToken
    )
    {
        Result<VisitTotals> read = await totals.GetAsync(cancellationToken);
        return read.IsFailure ? read.Error : ToLifetime(read.Value);
    }

    public static VisitLifetime ToLifetime(VisitTotals stored)
    {
        ArgumentNullException.ThrowIfNull(stored);

        List<VisitRegionTotal> regions =
        [
            .. stored
                .Rows.GroupBy(row => (row.Country, row.Region))
                .Select(group => new VisitRegionTotal(
                    group.Key.Country,
                    group.Key.Region,
                    group.Sum(row => row.Visits),
                    group.Sum(row => row.TotalMs) / 1000.0,
                    [
                        .. group
                            .OrderByDescending(row => row.Visits)
                            .ThenBy(row => row.Path, StringComparer.Ordinal)
                            .Select(row => new VisitPageTotal(
                                row.Path,
                                row.Visits,
                                row.TotalMs / 1000.0
                            )),
                    ]
                ))
                .OrderByDescending(region => region.Visits)
                .ThenBy(region => region.Country, StringComparer.Ordinal)
                .ThenBy(region => region.Region, StringComparer.Ordinal),
        ];
        return new VisitLifetime(
            stored.Rows.Sum(row => row.Visits),
            stored.Rows.Sum(row => row.TotalMs) / 1000.0,
            stored.LastRolledDate,
            regions
        );
    }
}
