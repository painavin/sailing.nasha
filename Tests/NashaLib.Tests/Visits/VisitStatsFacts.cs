/*
 * Module Name
 *
 *      VisitStatsFacts.cs
 *
 * Reference
 *
 *      docs/architecture/common/visit-telemetry.md section 5
 *      docs/architecture/common/visit-telemetry.md section 9
 *
 * Abstract
 *
 *      The lifetime roll-up rule (idempotent per day, a missed day caught
 *      up, rows added exactly per country, region and path), its store and
 *      service, the Owner-only stats route (a 404 for every other role),
 *      the 60 second cache and the Kusto query builders.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Common.Visits;
using NashaLib.Settings;
using Xunit;

namespace NashaLib.Tests;

public class VisitStatsFacts
{
    private static readonly DateTimeOffset _now = new(
        2026,
        12,
        17,
        0,
        10,
        0,
        TimeSpan.Zero
    );

    private static DateTimeOffset Day(int month, int day) =>
        new(2026, month, day, 0, 0, 0, TimeSpan.Zero);

    private static VisitTotalRow Row(
        string? country,
        string? region,
        string path,
        long visits,
        long ms
    ) => new(country, region, path, visits, ms);

    private sealed class FakeLogs(bool available = true) : IVisitLogs
    {
        public bool IsAvailable => available;

        public List<string> Queries { get; } = [];

        public Func<
            string,
            IReadOnlyList<IReadOnlyDictionary<string, object?>>
        > Answer { get; set; } = _ => [];

        public Task<
            IReadOnlyList<IReadOnlyDictionary<string, object?>>
        > QueryAsync(string query, CancellationToken cancellationToken)
        {
            Queries.Add(query);
            return Task.FromResult(Answer(query));
        }
    }

    private static IReadOnlyDictionary<string, object?> Cells(
        params (string Name, object? Value)[] cells
    ) => cells.ToDictionary(cell => cell.Name, cell => cell.Value);

    // ---- the pure rule ----

    [Fact]
    public void AFirstRunAddsYesterdayOnly()
    {
        IReadOnlyList<DateTimeOffset> days = VisitRollupRule.DaysToRoll(
            VisitTotals.Empty,
            _now
        );

        Assert.Equal([Day(12, 16)], days);
    }

    [Fact]
    public void ADayAlreadyAddedIsNotAddedAgain()
    {
        VisitTotals once = VisitRollupRule.Add(
            VisitTotals.Empty,
            Day(12, 16),
            [Row("US", "FL", "/", 3, 9000)]
        )!;

        VisitTotals? again = VisitRollupRule.Add(
            once,
            Day(12, 16),
            [Row("US", "FL", "/", 3, 9000)]
        );
        VisitTotals? older = VisitRollupRule.Add(
            once,
            Day(12, 10),
            [Row("US", "FL", "/", 3, 9000)]
        );

        Assert.Null(again);
        Assert.Null(older);
        Assert.Empty(VisitRollupRule.DaysToRoll(once, _now));
    }

    [Fact]
    public void AMissedDayIsCaughtUpInOrder()
    {
        VisitTotals totals = new(Day(12, 13), []);

        IReadOnlyList<DateTimeOffset> days = VisitRollupRule.DaysToRoll(
            totals,
            _now
        );

        Assert.Equal([Day(12, 14), Day(12, 15), Day(12, 16)], days);
    }

    [Fact]
    public void ACatchUpIsLimitedToTheDetailThatIsKept()
    {
        VisitTotals totals = new(Day(1, 1).AddYears(-1), []);

        IReadOnlyList<DateTimeOffset> days = VisitRollupRule.DaysToRoll(
            totals,
            _now
        );

        Assert.Equal(VisitRollupRule.MaxCatchUpDays, days.Count);
        Assert.Equal(Day(12, 16), days[^1]);
    }

    [Fact]
    public void ALastDayInTheFutureAfterAClockJumpGivesNoDays()
    {
        VisitTotals totals = new(Day(12, 20), []);

        Assert.Empty(VisitRollupRule.DaysToRoll(totals, _now));
        Assert.Null(
            VisitRollupRule.Add(
                totals,
                Day(12, 16),
                [Row("US", "FL", "/", 1, 1)]
            )
        );
    }

    [Fact]
    public void RowsAddExactlyPerCountryRegionAndPath()
    {
        VisitTotals first = VisitRollupRule.Add(
            VisitTotals.Empty,
            Day(12, 15),
            [
                Row("US", "FL", "/", 2, 4000),
                Row("US", "WA", "/", 1, 1000),
                Row("US", "FL", "/our-story/", 1, 500),
                Row(null, null, "/", 1, 0),
            ]
        )!;

        VisitTotals second = VisitRollupRule.Add(
            first,
            Day(12, 16),
            [Row("US", "FL", "/", 5, 6000), Row("CA", "BC", "/", 1, 100)]
        )!;

        Assert.Equal(Day(12, 16), second.LastRolledDate);
        Assert.Equal(
            7,
            second
                .Rows.Single(row =>
                    row is { Country: "US", Region: "FL", Path: "/" }
                )
                .Visits
        );
        Assert.Equal(
            10000,
            second
                .Rows.Single(row =>
                    row is { Country: "US", Region: "FL", Path: "/" }
                )
                .TotalMs
        );
        Assert.Equal(
            1,
            second
                .Rows.Single(row => row is { Country: "US", Region: "WA" })
                .Visits
        );
        Assert.Equal(
            1,
            second
                .Rows.Single(row =>
                    row is { Country: "US", Region: "FL", Path: "/our-story/" }
                )
                .Visits
        );
        Assert.Equal(1, second.Rows.Single(row => row.Country is null).Visits);
        Assert.Equal(1, second.Rows.Single(row => row.Country == "CA").Visits);
        Assert.Equal(5, second.Rows.Count);
        Assert.Equal(
            first.Rows.Sum(row => row.Visits) + 6,
            second.Rows.Sum(row => row.Visits)
        );
    }

    [Fact]
    public void AnEmptyDayOnlyMovesTheLastDay()
    {
        VisitTotals totals = VisitRollupRule.Add(
            VisitTotals.Empty,
            Day(12, 16),
            []
        )!;

        Assert.Equal(Day(12, 16), totals.LastRolledDate);
        Assert.Empty(totals.Rows);
    }

    // ---- the store and the service ----

    private static (
        VisitRollupService Service,
        VisitTotalsStore Store,
        FakeLogs Logs,
        FixedTimeProvider Clock
    ) Rollup(bool available = true)
    {
        VisitTotalsStore store = new(new InMemorySettingsStore());
        FakeLogs logs = new(available);
        FixedTimeProvider clock = new(_now);
        return (
            new VisitRollupService(
                logs,
                store,
                clock,
                NullLogger<VisitRollupService>.Instance
            ),
            store,
            logs,
            clock
        );
    }

    [Fact]
    public async Task TheServiceAddsYesterdayOnceAndARerunChangesNothing()
    {
        (VisitRollupService service, VisitTotalsStore store, FakeLogs logs, _) =
            Rollup();
        logs.Answer = _ =>
            [
                Cells(
                    ("country", "US"),
                    ("region", "Florida"),
                    ("path", "/"),
                    ("visits", 4L),
                    ("totalMs", 12000.0)
                ),
                Cells(
                    ("country", ""),
                    ("region", null),
                    ("path", "/x/"),
                    ("visits", 1L),
                    ("totalMs", 0.0)
                ),
            ];

        Result<VisitRollupOutcome> first = await service.RunAsync(default);
        Result<VisitRollupOutcome> second = await service.RunAsync(default);

        Assert.Equal(1, first.Value.DaysAdded);
        Assert.Equal(0, second.Value.DaysAdded);
        Assert.Single(logs.Queries);
        VisitTotals totals = (await store.GetAsync(default)).Value;
        Assert.Equal(Day(12, 16), totals.LastRolledDate);
        Assert.Equal(2, totals.Rows.Count);
        Assert.Contains(totals.Rows, row =>
            row == Row("US", "Florida", "/", 4, 12000)
        );
        Assert.Contains(totals.Rows, row =>
            row == Row(null, null, VisitPaths.Other, 1, 0)
        );
    }

    [Fact]
    public async Task AMissedDayIsReadAndAddedOnTheNextRun()
    {
        (
            VisitRollupService service,
            VisitTotalsStore store,
            FakeLogs logs,
            FixedTimeProvider clock
        ) = Rollup();
        logs.Answer = _ =>
            [
                Cells(
                    ("country", "US"),
                    ("region", "FL"),
                    ("path", "/"),
                    ("visits", 1L),
                    ("totalMs", 1000L)
                ),
            ];
        await service.RunAsync(default);

        clock.Now = _now.AddDays(3);
        Result<VisitRollupOutcome> caught = await service.RunAsync(default);

        Assert.Equal(3, caught.Value.DaysAdded);
        Assert.Equal(
            4,
            (await store.GetAsync(default)).Value.Rows.Single().Visits
        );
    }

    [Fact]
    public async Task AFailedQueryStopsTheRunLoudlyAndAddsNothing()
    {
        (VisitRollupService service, VisitTotalsStore store, FakeLogs logs, _) =
            Rollup();
        logs.Answer = _ => throw new InvalidOperationException("query failed");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.RunAsync(default)
        );

        Assert.Null((await store.GetAsync(default)).Value.LastRolledDate);
    }

    [Fact]
    public async Task WithoutApplicationInsightsTheRollupDoesNothing()
    {
        (VisitRollupService service, _, FakeLogs logs, _) = Rollup(
            available: false
        );

        Result<VisitRollupOutcome> outcome = await service.RunAsync(default);

        Assert.Equal(0, outcome.Value.DaysAdded);
        Assert.Empty(logs.Queries);
    }

    [Fact]
    public async Task TwoWritersAddingTheSameDayAddItOnce()
    {
        VisitTotalsStore store = new(new InMemorySettingsStore());

        Result<bool> first = await store.AddDayAsync(
            Day(12, 16),
            [Row("US", "FL", "/", 2, 2)],
            default
        );
        Result<bool> second = await store.AddDayAsync(
            Day(12, 16),
            [Row("US", "FL", "/", 2, 2)],
            default
        );

        Assert.True(first.Value);
        Assert.False(second.Value);
        Assert.Equal(
            2,
            (await store.GetAsync(default)).Value.Rows.Single().Visits
        );
    }

    // ---- the Owner-only route ----

    private static (
        VisitStatsApi Api,
        FakeLogs Logs,
        VisitTotalsStore Store,
        FixedTimeProvider Clock
    ) Stats(bool available = true)
    {
        VisitTotalsStore store = new(new InMemorySettingsStore());
        FakeLogs logs = new(available);
        FixedTimeProvider clock = new(_now);
        return (
            new VisitStatsApi(logs, store, new RoleGuard(), clock),
            logs,
            store,
            clock
        );
    }

    [Theory]
    [InlineData(Role.Guest)]
    [InlineData(Role.Crew)]
    [InlineData(Role.Lookout)]
    [InlineData(Role.Editor)]
    public async Task EveryRoleButOwnerGetsANotFoundAndNothingIsRead(Role role)
    {
        (VisitStatsApi api, FakeLogs logs, _, _) = Stats();

        Result<VisitStatsResponse> answer = await api.GetAsync(
            ApiHarness.SignedIn(Guid.NewGuid(), role),
            default
        );

        Assert.Equal(ErrorKind.NotFound, answer.Error?.Kind);
        Assert.Equal(404, ApiProblems.StatusCodeFor(answer.Error!, true));
        Assert.Empty(logs.Queries);
    }

    [Fact]
    public async Task ANobodyAnonymousGetsANotFoundNotASignInPrompt()
    {
        (VisitStatsApi api, _, _, _) = Stats();

        Result<VisitStatsResponse> answer = await api.GetAsync(
            new NashaPrincipal(),
            default
        );

        Assert.Equal(ErrorKind.NotFound, answer.Error?.Kind);
        Assert.Equal(404, ApiProblems.StatusCodeFor(answer.Error!, false));
    }

    [Fact]
    public async Task TheOwnerGetsPeriodsLatestAndLifetimeFromTheRows()
    {
        (VisitStatsApi api, FakeLogs logs, VisitTotalsStore store, _) = Stats();
        await store.AddDayAsync(
            Day(12, 16),
            [
                Row("US", "FL", "/", 3, 6000),
                Row("US", "FL", "/our-story/", 1, 2000),
                Row("US", "WA", "/", 5, 5000),
            ],
            default
        );
        logs.Answer = query =>
        {
            if (query.Contains("botVisits", StringComparison.Ordinal))
            {
                return
                [
                    Cells(
                        ("visits", 4L),
                        ("botVisits", 2L),
                        ("timed", 2L),
                        ("totalMs", 10000.0)
                    ),
                ];
            }

            if (query.Contains("by path", StringComparison.Ordinal))
            {
                return [Cells(("path", "/"), ("visits", 3L))];
            }

            if (query.Contains("by city", StringComparison.Ordinal))
            {
                return
                [
                    Cells(
                        ("city", "Miami"),
                        ("region", "Florida"),
                        ("country", "United States"),
                        ("visits", 2L)
                    ),
                ];
            }

            return
            [
                Cells(
                    ("t", _now.AddMinutes(-5)),
                    ("path", "/"),
                    ("city", "Miami"),
                    ("region", null),
                    ("country", "United States"),
                    ("ms", 4000.0),
                    ("isBot", true)
                ),
            ];
        };

        VisitStatsResponse answer = (
            await api.GetAsync(
                ApiHarness.SignedIn(Guid.NewGuid(), Role.Owner),
                default
            )
        ).Value;

        Assert.True(answer.Available);
        Assert.Equal(
            ["today", "7d", "30d"],
            answer.Periods.Select(period => period.Period)
        );
        VisitPeriod today = answer.Periods[0];
        Assert.Equal(4, today.Visits);
        Assert.Equal(2, today.BotVisits);
        Assert.Equal(5, today.AverageSeconds);
        Assert.Equal(10, today.TotalSeconds);
        Assert.Equal(new VisitCount("/", 3), Assert.Single(today.TopPages));
        Assert.Equal("Miami", Assert.Single(today.TopPlaces).City);
        VisitLine line = Assert.Single(answer.Latest);
        Assert.True(line.IsBot);
        Assert.Equal(4, line.VisibleSeconds);
        Assert.Equal(9, answer.Lifetime.Visits);
        Assert.Equal(13, answer.Lifetime.TotalSeconds);
        Assert.Equal(Day(12, 16), answer.Lifetime.LastRolledAt);
        VisitRegionTotal first = answer.Lifetime.Regions[0];
        Assert.Equal(
            ("US", "WA", 5L),
            (first.Country, first.Region, first.Visits)
        );
        VisitRegionTotal florida = answer.Lifetime.Regions[1];
        Assert.Equal(4, florida.Visits);
        Assert.Equal(
            ["/", "/our-story/"],
            florida.Pages.Select(page => page.Path)
        );
    }

    [Fact]
    public async Task ALocalAnswerIsNotAvailableWithEmptyListsAndTheTotals()
    {
        (VisitStatsApi api, FakeLogs logs, VisitTotalsStore store, _) = Stats(
            available: false
        );
        await store.AddDayAsync(
            Day(12, 16),
            [Row("US", "FL", "/", 3, 6000)],
            default
        );

        VisitStatsResponse answer = (
            await api.GetAsync(
                ApiHarness.SignedIn(Guid.NewGuid(), Role.Owner),
                default
            )
        ).Value;

        Assert.False(answer.Available);
        Assert.Empty(answer.Periods);
        Assert.Empty(answer.Latest);
        Assert.Equal(3, answer.Lifetime.Visits);
        Assert.Empty(logs.Queries);
    }

    [Fact]
    public async Task TheAnswerIsCachedForSixtySecondsAndOnlyAfterTheRoleCheck()
    {
        (VisitStatsApi api, FakeLogs logs, _, FixedTimeProvider clock) =
            Stats();
        NashaPrincipal owner = ApiHarness.SignedIn(Guid.NewGuid(), Role.Owner);

        await api.GetAsync(owner, default);
        int afterFirst = logs.Queries.Count;
        clock.Advance(TimeSpan.FromSeconds(59));
        await api.GetAsync(owner, default);
        Result<VisitStatsResponse> crew = await api.GetAsync(
            ApiHarness.SignedIn(Guid.NewGuid(), Role.Crew),
            default
        );
        int cached = logs.Queries.Count;
        clock.Advance(TimeSpan.FromSeconds(1));
        await api.GetAsync(owner, default);

        Assert.Equal(10, afterFirst);
        Assert.Equal(afterFirst, cached);
        Assert.Equal(ErrorKind.NotFound, crew.Error?.Kind);
        Assert.Equal(afterFirst * 2, logs.Queries.Count);
    }

    // ---- the query builders ----

    [Fact]
    public void TheQueriesHoldOnlyInstantsAndFixedWords()
    {
        DateTimeOffset from = new(
            2026,
            12,
            10,
            3,
            4,
            5,
            TimeSpan.FromHours(-5)
        );
        DateTimeOffset to = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

        string summary = VisitQueries.Summary(from, to);
        string day = VisitQueries.Day(Day(12, 16));

        Assert.Contains(
            "datetime(2026-12-10T08:04:05.0000000Z)",
            summary,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "datetime(2026-12-17T12:00:00.0000000Z)",
            summary,
            StringComparison.Ordinal
        );
        Assert.Contains("Name == \"Visit\"", summary, StringComparison.Ordinal);
        Assert.Contains(
            "Name == \"VisitLeave\"",
            summary,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "countif(isBot == true)",
            summary,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "datetime(2026-12-16T00:00:00.0000000Z)",
            day,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "datetime(2026-12-17T00:00:00.0000000Z)",
            day,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "by country, region, path",
            day,
            StringComparison.Ordinal
        );
        Assert.Contains("isBot == false", day, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "city",
            day.Split("summarize")[^1],
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void TheListQueriesTakeTheDocumentedCounts()
    {
        DateTimeOffset to = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

        Assert.Contains(
            "take 10",
            VisitQueries.TopPages(Day(12, 1), to),
            StringComparison.Ordinal
        );
        Assert.Contains(
            "take 10",
            VisitQueries.TopPlaces(Day(12, 1), to),
            StringComparison.Ordinal
        );
        Assert.Contains(
            "take 21",
            VisitQueries.Latest(Day(12, 1), to, 21),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void TheVisitsTakeTheirPlaceFromTheBeaconRequestTelemetry()
    {
        DateTimeOffset to = Day(12, 17);

        string query = VisitQueries.Visits(Day(12, 1), to);

        Assert.Contains("AppRequests", query, StringComparison.Ordinal);
        Assert.Contains(
            $"Name == \"{VisitEventNames.BeaconRequestName}\"",
            query,
            StringComparison.Ordinal
        );
        Assert.Contains("on OperationId", query, StringComparison.Ordinal);
        Assert.DoesNotContain("ClientCity", query.Split("let places")[0]);
    }

    [Fact]
    public void ThePeriodsStartAtTodayAndTheLastSevenAndThirtyDays()
    {
        DateTimeOffset now = new(2026, 12, 17, 15, 30, 0, TimeSpan.Zero);

        IReadOnlyList<(string Name, DateTimeOffset From)> periods =
            VisitStatsApi.Periods(now);

        Assert.Equal(("today", Day(12, 17)), periods[0]);
        Assert.Equal(("7d", now.AddDays(-7)), periods[1]);
        Assert.Equal(("30d", now.AddDays(-30)), periods[2]);
    }

    [Fact]
    public void TheWorkspaceIdMustBeAGuidWhenSet()
    {
        VisitsOptionsValidator validator = new();

        Assert.True(validator.Validate(null, new VisitsOptions()).Succeeded);
        Assert.True(
            validator
                .Validate(
                    null,
                    new VisitsOptions
                    {
                        WorkspaceId = Guid.NewGuid().ToString(),
                    }
                )
                .Succeeded
        );
        Assert.True(
            validator
                .Validate(
                    null,
                    new VisitsOptions { WorkspaceId = "not-a-guid" }
                )
                .Failed
        );
    }
}
