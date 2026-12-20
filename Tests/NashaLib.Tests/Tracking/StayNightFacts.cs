/*
 * Module Name
 *
 *      StayNightFacts.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-privacy.md section 5
 *
 * Abstract
 *
 *      Open item #75, the night counters: a night is a local midnight in the
 *      boat's time zone inside a Stay's closed span, counted by the Stay's kind
 *      for every stored Stay from the start date, the open one, a hidden one
 *      and one inside a zone included. A kind change is recounted by the
 *      processing run that the kind route asks for.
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
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public sealed class StayNightFacts
{
    private static readonly DateTimeOffset _since = new(
        2025,
        1,
        1,
        0,
        0,
        0,
        TimeSpan.Zero
    );

    private static readonly DateTimeOffset _computedAt = new(
        2026,
        6,
        1,
        0,
        0,
        0,
        TimeSpan.Zero
    );

    private static Segment StayOf(
        DateTimeOffset start,
        DateTimeOffset end,
        StayKind? kind = StayKind.Marina,
        bool open = false,
        bool visible = true
    ) =>
        LifetimeStatsCalculatorFacts.Seg(
            start,
            end,
            0,
            SegmentKind.Stay,
            open
        ) with
        {
            StayKind = kind,
            StayKindSource = kind is null ? null : ValueSource.Default,
            PublicVisible = visible,
        };

    private static LifetimeStats Calculate(
        string zone,
        params Segment[] segments
    ) =>
        LifetimeStatsCalculator.Calculate(
            new LifetimeStatsRequest(
                [
                    .. segments.Select(segment =>
                        segment with
                        {
                            StartTimeZone = zone,
                            EndTimeZone = zone,
                        }
                    ),
                ],
                _since,
                _computedAt
            )
        );

    private static int Nights(
        string zone,
        DateTimeOffset start,
        DateTimeOffset end
    ) => Calculate(zone, StayOf(start, end)).NightsInMarina;

    private static DateTimeOffset Utc(
        int month,
        int day,
        int hour,
        int minute = 0
    ) => new(2026, month, day, hour, minute, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(2, 20, 0)]
    [InlineData(22, 30, 1)]
    [InlineData(12, 12 + 72, 3)]
    [InlineData(12, 12 + 48, 2)]
    public void AStaySpanningZeroOneOrThreeMidnightsIsThatManyNights(
        int startHour,
        int endHour,
        int expected
    )
    {
        DateTimeOffset start = Utc(5, 10, 0).AddHours(startHour);

        Assert.Equal(
            expected,
            Nights("UTC", start, Utc(5, 10, 0).AddHours(endHour))
        );
    }

    [Fact]
    public void AStayEndingExactlyAtMidnightAndOneStartingExactlyAtMidnightEachCountThatNightAndBothEndsCountToo()
    {
        Assert.Equal(1, Nights("UTC", Utc(5, 10, 20), Utc(5, 11, 0)));
        Assert.Equal(0, Nights("UTC", Utc(5, 10, 20), Utc(5, 10, 23, 59)));
        Assert.Equal(1, Nights("UTC", Utc(5, 11, 0), Utc(5, 11, 10)));
        Assert.Equal(
            0,
            Nights("UTC", Utc(5, 11, 0).AddMilliseconds(1), Utc(5, 11, 10))
        );
        Assert.Equal(3, Nights("UTC", Utc(5, 10, 0), Utc(5, 12, 0)));
    }

    [Fact]
    public void ALocalMidnightIsCountedInTheBoatsZoneNotInUtc()
    {
        // 20:00 to 03:00 UTC on the 10th and 11th is 16:00 to 23:00 in New York
        // in May: no midnight there, one in UTC.
        Assert.Equal(1, Nights("UTC", Utc(5, 10, 20), Utc(5, 11, 3)));
        Assert.Equal(
            0,
            Nights("America/New_York", Utc(5, 10, 20), Utc(5, 11, 3))
        );
        Assert.Equal(
            1,
            Nights("America/New_York", Utc(5, 10, 20), Utc(5, 11, 5))
        );
    }

    [Theory]
    [InlineData("America/New_York", 3, 7, 3, 9)]
    [InlineData("America/New_York", 10, 31, 11, 2)]
    [InlineData("Asia/Beirut", 3, 28, 3, 30)]
    [InlineData("Pacific/Auckland", 9, 26, 9, 28)]
    public void ADaylightSavingNightIsOneNightAndAMissingMidnightIsStillAMidnight(
        string zone,
        int month,
        int day,
        int endMonth,
        int endDay
    )
    {
        // Noon local on the first day to noon local on the last: two midnights
        // over a clock change, whichever way it moves.
        TimeZoneInfo tz = TimeZoneInfo.FindSystemTimeZoneById(zone);
        DateTimeOffset start = new DateTimeOffset(
            new DateTime(2026, month, day, 12, 0, 0),
            tz.GetUtcOffset(new DateTime(2026, month, day, 12, 0, 0))
        ).ToUniversalTime();
        DateTimeOffset end = new DateTimeOffset(
            new DateTime(2026, endMonth, endDay, 12, 0, 0),
            tz.GetUtcOffset(new DateTime(2026, endMonth, endDay, 12, 0, 0))
        ).ToUniversalTime();

        Assert.Equal(2, Nights(zone, start, end));
    }

    [Fact]
    public void TheCountAgreesWithTheSplittersSpansLocalMidnightForEveryRangeOverAYearOfClockChanges()
    {
        foreach (
            string zone in new[]
            {
                "America/New_York",
                "Asia/Beirut",
                "Australia/Lord_Howe",
                "Europe/London",
            }
        )
        {
            TimeZoneInfo tz = TimeZoneInfo.FindSystemTimeZoneById(zone);
            for (int hourIdx = 0; hourIdx < 24 * 366; hourIdx += 5)
            {
                DateTimeOffset start = _since.AddHours(hourIdx).AddMinutes(17);
                foreach (int lengthHours in new[] { 0, 1, 7, 20, 25, 50 })
                {
                    DateTimeOffset end = start.AddHours(lengthHours);
                    Assert.Equal(
                        LegStaySplitter.SpansLocalMidnight(start, end, tz),
                        LegStaySplitter.LocalMidnightsBetween(start, end, tz)
                            > 0
                    );
                }
            }
        }
    }

    [Fact]
    public void OnlyStaysStartingAtOrAfterTheStartDateCountAndTheOpenOneHiddenOnesAndAStayInsideAZoneDo()
    {
        LifetimeStats stats = Calculate(
            "UTC",
            StayOf(_since.AddHours(-26), _since.AddHours(-2)),
            StayOf(_since.AddHours(-1), _since.AddHours(30)),
            StayOf(Utc(5, 10, 20), Utc(5, 11, 6), open: true),
            StayOf(Utc(5, 12, 20), Utc(5, 13, 6), visible: false),
            StayOf(Utc(5, 14, 20), Utc(5, 15, 6)) with
            {
                Centre = new GeoPoint(40, 40),
            }
        );

        // The first starts before the date; the second starts one hour before
        // it, so it does not count either.
        Assert.Equal(3, stats.NightsInMarina);
    }

    [Fact]
    public void TheNightsAreSummedByKindAndAStayWithNoKindIsAMarina()
    {
        LifetimeStats stats = Calculate(
            "UTC",
            StayOf(Utc(5, 10, 20), Utc(5, 13, 6), StayKind.Anchor),
            StayOf(Utc(5, 20, 20), Utc(5, 21, 6), StayKind.Anchor),
            StayOf(Utc(6, 1, 20), Utc(6, 2, 6), StayKind.Mooring),
            StayOf(Utc(6, 10, 20), Utc(6, 12, 6), StayKind.Marina),
            StayOf(Utc(6, 20, 20), Utc(6, 21, 6), kind: null)
        );

        Assert.Equal(
            (4, 1, 3),
            (stats.NightsAtAnchor, stats.NightsOnMooring, stats.NightsInMarina)
        );
        Assert.Equal(0, stats.CountriesVisited);
    }

    [Fact]
    public void MilesAndPassagesAreTheSameWithOrWithoutStays()
    {
        Segment leg = LifetimeStatsCalculatorFacts.Seg(
            Utc(5, 10, 8),
            Utc(5, 10, 18),
            1852 * 3
        );
        Segment stay = StayOf(Utc(5, 10, 20), Utc(5, 11, 6), StayKind.Anchor);

        LifetimeStats alone = Calculate("UTC", leg);
        LifetimeStats both = Calculate("UTC", leg, stay);

        Assert.Equal(
            (alone.MilesSailedNm, alone.Passages),
            (both.MilesSailedNm, both.Passages)
        );
        Assert.Equal((3.0, 1), (both.MilesSailedNm, both.Passages));
    }

    [Fact]
    public async Task ChangingAKindAsksForARunWhoseSecondStepMovesTheNightsToTheNewKind()
    {
        CancellationToken none = CancellationToken.None;
        ProcessHarness harness = new();
        await harness.SeedAsync();
        await harness.Runner.RunAsync(Vessels.Nasha, harness.Request(), none);
        LifetimeStats before = (
            await harness.StatsStore.GetAsync(Vessels.Nasha, none)
        ).Value!;
        Segment stay = (
            await harness.Segments.ListAsync(
                Vessels.Nasha,
                new SegmentRange(),
                none
            )
        ).Value.First(segment => segment.Kind == SegmentKind.Stay);
        StayKindApi api = new(
            harness.Segments,
            new NoCache(),
            harness.Requests,
            harness.Audit,
            new RunLock(
                new InMemoryProcessRunStore(),
                new InMemoryAuditLog(),
                TimeProvider.System
            ),
            new RoleGuard(),
            harness.Time
        );

        Result<StayKindResponse> set = await api.SetAsync(
            LogbookApiFixture.Owner,
            stay.Id,
            new StayKindRequest(StayKind.Anchor),
            none
        );
        ProcessHandling handling = await harness.Handler.HandleAsync(
            Vessels.Nasha,
            1,
            none
        );

        Assert.True(set.IsSuccess);
        Assert.Single(harness.Queue.Sent);
        Assert.Equal(ProcessHandling.Handled, handling);
        LifetimeStats after = (
            await harness.StatsStore.GetAsync(Vessels.Nasha, none)
        ).Value!;
        int moved = LegStaySplitter.LocalMidnightsBetween(
            stay.Start,
            stay.End,
            TimeZoneInfo.FindSystemTimeZoneById("UTC")
        );
        Assert.True(before.NightsInMarina >= moved && moved >= 1);
        Assert.Equal(
            (moved, before.NightsInMarina - moved),
            (after.NightsAtAnchor, after.NightsInMarina)
        );
        Assert.Equal(
            (before.MilesSailedNm, before.Passages),
            (after.MilesSailedNm, after.Passages)
        );
    }

    private sealed class NoCache : IPublicAnswerCache
    {
        public void Clear() { }
    }
}
