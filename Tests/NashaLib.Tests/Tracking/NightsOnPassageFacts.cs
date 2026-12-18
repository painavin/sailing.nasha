/*
 * Module Name
 *
 *      NightsOnPassageFacts.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-privacy.md section 5
 *
 * Abstract
 *
 *      The fourth night counter: nights on passage, the local midnights inside
 *      every stored Leg, counted live like the miles. Positions are made up.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public sealed class NightsOnPassageFacts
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

    private static CancellationToken None => CancellationToken.None;

    private static Segment LegOf(
        DateTimeOffset start,
        DateTimeOffset end,
        string? zone = "UTC",
        bool open = false,
        bool visible = true
    ) =>
        LifetimeStatsCalculatorFacts.Seg(
            start,
            end,
            1000,
            SegmentKind.Leg,
            open
        ) with
        {
            StartTimeZone = zone,
            EndTimeZone = zone,
            PublicVisible = visible,
        };

    private static LifetimeStats Calculate(params Segment[] segments) =>
        LifetimeStatsCalculator.Calculate(
            new LifetimeStatsRequest(segments, _since, _computedAt)
            {
                Zones = FakeZones.Always(null),
            }
        );

    private static DateTimeOffset Utc(int month, int day, int hour) =>
        new(2026, month, day, hour, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ALegCountsTheLocalMidnightsBetweenItsStartAndEndAndAStayAddsNoneToIt()
    {
        Assert.Equal(
            0,
            Calculate(LegOf(Utc(5, 10, 2), Utc(5, 10, 20))).NightsOnPassage
        );
        Assert.Equal(
            1,
            Calculate(LegOf(Utc(5, 10, 20), Utc(5, 11, 6))).NightsOnPassage
        );
        Assert.Equal(
            5,
            Calculate(LegOf(Utc(5, 10, 12), Utc(5, 15, 12))).NightsOnPassage
        );
        Assert.Equal(
            0,
            Calculate(
                LifetimeStatsCalculatorFacts.Seg(
                    Utc(5, 10, 12),
                    Utc(5, 15, 12),
                    0,
                    SegmentKind.Stay
                )
            ).NightsOnPassage
        );
    }

    [Fact]
    public void EveryStoredLegCountsTheOpenOneAndAHiddenOneToo()
    {
        LifetimeStats stats = Calculate(
            LegOf(Utc(5, 10, 12), Utc(5, 12, 12)),
            LegOf(Utc(5, 20, 12), Utc(5, 22, 12), open: true),
            LegOf(Utc(6, 1, 12), Utc(6, 3, 12), visible: false)
        );

        Assert.Equal(6, stats.NightsOnPassage);
    }

    [Fact]
    public void ALegBeforeSinceIsNotCountedAndOneExactlyOnSinceIs()
    {
        Assert.Equal(
            1,
            Calculate(
                LegOf(_since, _since.AddHours(12)),
                LegOf(_since.AddDays(-3), _since.AddDays(-1))
            ).NightsOnPassage
        );
    }

    [Fact]
    public void TheLegsOwnStoredStartZoneDecidesWhereTheMidnightIsAndAClockChangeIsFollowed()
    {
        DateTimeOffset start = new(2026, 5, 10, 14, 0, 0, TimeSpan.Zero);

        Assert.Equal(
            1,
            Calculate(
                LegOf(start, start.AddHours(2), "Asia/Tokyo")
            ).NightsOnPassage
        );
        Assert.Equal(
            0,
            Calculate(LegOf(start, start.AddHours(2), "UTC")).NightsOnPassage
        );
        Assert.Equal(
            2,
            Calculate(
                LegOf(
                    new DateTimeOffset(2026, 11, 1, 3, 0, 0, TimeSpan.Zero),
                    new DateTimeOffset(2026, 11, 2, 12, 0, 0, TimeSpan.Zero),
                    "America/New_York"
                )
            ).NightsOnPassage
        );
    }

    [Fact]
    public void ALegWithNoStoredZoneIsCountedInTheZoneTheLookupGivesAtItsStart()
    {
        DateTimeOffset start = new(2026, 5, 10, 14, 0, 0, TimeSpan.Zero);
        Segment leg = LegOf(start, start.AddHours(2), null);

        Assert.Equal(
            1,
            LifetimeStatsCalculator
                .Calculate(
                    new LifetimeStatsRequest([leg], _since, _computedAt)
                    {
                        Zones = FakeZones.Always("Asia/Tokyo"),
                    }
                )
                .NightsOnPassage
        );
        Assert.Equal(0, Calculate(leg).NightsOnPassage);
    }

    [Fact]
    public void ARecordStoredBeforeTheCounterReadsZeroAndTheResultDiffersSoTheNextRecountWritesIt()
    {
        LifetimeStats stored = Calculate();
        LifetimeStats recounted = Calculate(
            LegOf(Utc(5, 10, 12), Utc(5, 12, 12))
        );

        Assert.Equal(0, stored.NightsOnPassage);
        Assert.False(recounted.SameResultAs(stored));
    }

    [Fact]
    public async Task AStoredRecordKeepsTheCounter()
    {
        InMemoryLifetimeStatsStore store = new();
        LifetimeStats stats = Calculate(LegOf(Utc(5, 10, 12), Utc(5, 12, 12)));

        await store.UpsertAsync(Vessels.Nasha, stats, None);

        Assert.Equal(
            2,
            (await store.GetAsync(Vessels.Nasha, None)).Value!.NightsOnPassage
        );
    }
}
