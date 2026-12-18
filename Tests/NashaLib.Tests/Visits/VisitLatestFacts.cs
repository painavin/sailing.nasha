/*
 * Module Name
 *
 *      VisitLatestFacts.cs
 *
 * Reference
 *
 *      docs/architecture/common/visit-telemetry.md section 5
 *      docs/architecture/common/visit-telemetry.md section 12
 *
 * Abstract
 *
 *      The latest visits come 20 at a time: the first page with the
 *      stats, older pages from the Owner-only latest route (a 404 for
 *      every other role, a 400 for a bad before).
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
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Common.Visits;
using NashaLib.Settings;
using Xunit;

namespace NashaLib.Tests;

public class VisitLatestFacts
{
    private static readonly DateTimeOffset _now = new(
        2026,
        12,
        17,
        12,
        0,
        0,
        TimeSpan.Zero
    );

    private sealed class Logs(bool available = true) : IVisitLogs
    {
        public bool IsAvailable => available;

        public List<string> Queries { get; } = [];

        // The rows the "latest" query answers, newest first.
        public List<IReadOnlyDictionary<string, object?>> Rows { get; } = [];

        public Task<
            IReadOnlyList<IReadOnlyDictionary<string, object?>>
        > QueryAsync(string query, CancellationToken cancellationToken)
        {
            Queries.Add(query);
            IReadOnlyList<IReadOnlyDictionary<string, object?>> answer =
                query.Contains("order by t desc", StringComparison.Ordinal)
                    ? [.. Rows.Take(TakeOf(query))]
                    : [];
            return Task.FromResult(answer);
        }

        private static int TakeOf(string query) =>
            int.Parse(
                query.Split("take ")[^1].Split('\n')[0].Trim(),
                CultureInfo.InvariantCulture
            );
    }

    private static string Iso(DateTimeOffset instant) =>
        instant.ToString("O", CultureInfo.InvariantCulture);

    private static VisitStatsApi Api(Logs logs) =>
        new(
            logs,
            new VisitTotalsStore(new InMemorySettingsStore()),
            new RoleGuard(),
            new FixedTimeProvider(_now)
        );

    // One visit a minute, newest first, the newest a minute ago.
    private static Logs WithVisits(int count, bool available = true)
    {
        Logs logs = new(available);
        for (int visitIdx = 1; visitIdx <= count; visitIdx++)
        {
            logs.Rows.Add(
                new Dictionary<string, object?>
                {
                    ["t"] = _now.AddMinutes(-visitIdx),
                    ["path"] = $"/p{visitIdx}/",
                    ["city"] = "Miami",
                    ["region"] = "Florida",
                    ["country"] = "United States",
                    ["ms"] = 1000.0,
                    ["isBot"] = false,
                }
            );
        }

        return logs;
    }

    private static NashaPrincipal Owner() =>
        ApiHarness.SignedIn(Guid.NewGuid(), Role.Owner);

    [Fact]
    public async Task TheFirstPageHoldsTwentyAndNextIsTheOldestOfThem()
    {
        Logs logs = WithVisits(45);

        VisitStatsResponse answer = (
            await Api(logs).GetAsync(Owner(), default)
        ).Value;

        Assert.Equal(VisitsRoutes.LatestPageSize, answer.Latest.Count);
        Assert.Equal(_now.AddMinutes(-1), answer.Latest[0].At);
        Assert.Equal(_now.AddMinutes(-20), answer.Latest[^1].At);
        Assert.Equal(answer.Latest[^1].At, answer.LatestNext);
        Assert.Contains(logs.Queries, query =>
            query.Contains("take 21", StringComparison.Ordinal)
        );
    }

    [Fact]
    public async Task ExactlyTwentyVisitsHaveNoNext()
    {
        VisitStatsResponse answer = (
            await Api(WithVisits(20)).GetAsync(Owner(), default)
        ).Value;

        Assert.Equal(20, answer.Latest.Count);
        Assert.Null(answer.LatestNext);
    }

    [Fact]
    public async Task TheLastPageStartsBeforeTheGivenTimeAndHasNoNext()
    {
        Logs logs = WithVisits(10);

        VisitLatestPage page = (
            await Api(logs)
                .GetLatestAsync(Owner(), Iso(_now.AddMinutes(-20)), default)
        ).Value;

        Assert.Equal(10, page.Lines.Count);
        Assert.Null(page.Next);
        Assert.Contains(
            "datetime(2026-12-17T11:40:00.0000000Z)",
            logs.Queries.Single(),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AFullPageWithMoreBehindItSetsNext()
    {
        Logs logs = WithVisits(25);

        VisitLatestPage page = (
            await Api(logs).GetLatestAsync(Owner(), Iso(_now), default)
        ).Value;

        Assert.Equal(20, page.Lines.Count);
        Assert.Equal(page.Lines[^1].At, page.Next);
    }

    [Fact]
    public async Task APageWithNothingOlderIsEmptyWithNoNext()
    {
        VisitLatestPage page = (
            await Api(WithVisits(0)).GetLatestAsync(Owner(), Iso(_now), default)
        ).Value;

        Assert.Empty(page.Lines);
        Assert.Null(page.Next);
    }

    [Theory]
    [InlineData(Role.Guest)]
    [InlineData(Role.Crew)]
    [InlineData(Role.Lookout)]
    [InlineData(Role.Editor)]
    public async Task EveryRoleButOwnerGetsANotFoundAndNothingIsRead(Role role)
    {
        Logs logs = WithVisits(5);

        Result<VisitLatestPage> answer = await Api(logs)
            .GetLatestAsync(
                ApiHarness.SignedIn(Guid.NewGuid(), role),
                Iso(_now),
                default
            );

        Assert.Equal(ErrorKind.NotFound, answer.Error?.Kind);
        Assert.Equal(404, ApiProblems.StatusCodeFor(answer.Error!, true));
        Assert.Empty(logs.Queries);
    }

    [Fact]
    public async Task ANobodyAnonymousGetsANotFound()
    {
        Result<VisitLatestPage> answer = await Api(WithVisits(5))
            .GetLatestAsync(new NashaPrincipal(), Iso(_now), default);

        Assert.Equal(ErrorKind.NotFound, answer.Error?.Kind);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("yesterday")]
    [InlineData("2026-13-45")]
    public async Task AMissingOrBadBeforeIsAValidationErrorAndReadsNothing(
        string? before
    )
    {
        Logs logs = WithVisits(5);

        Result<VisitLatestPage> answer = await Api(logs)
            .GetLatestAsync(Owner(), before, default);

        Assert.Equal(ErrorKind.Validation, answer.Error?.Kind);
        Assert.Equal(400, ApiProblems.StatusCodeFor(answer.Error!, true));
        Assert.Empty(logs.Queries);
    }

    [Fact]
    public async Task LocalAnswersAnEmptyPageAndAsksNothing()
    {
        Logs logs = WithVisits(5, available: false);

        VisitLatestPage page = (
            await Api(logs).GetLatestAsync(Owner(), Iso(_now), default)
        ).Value;

        Assert.Empty(page.Lines);
        Assert.Null(page.Next);
        Assert.Empty(logs.Queries);
    }
}
