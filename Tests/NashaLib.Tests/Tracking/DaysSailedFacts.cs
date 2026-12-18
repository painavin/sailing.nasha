/*
 * Module Name
 *
 *      DaysSailedFacts.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-processing.md section 7.1
 *
 * Abstract
 *
 *      The fifth counter: days sailed, the distinct local calendar dates
 *      touched by every stored Leg. Positions are made up.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using NashaLib.Common;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public sealed class DaysSailedFacts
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

    private static int Days(params Segment[] segments) =>
        LifetimeStatsCalculator
            .Calculate(
                new LifetimeStatsRequest(segments, _since, _computedAt)
                {
                    Zones = FakeZones.Always(null),
                }
            )
            .DaysSailed;

    private static DateTimeOffset Utc(int month, int day, int hour) =>
        new(2026, month, day, hour, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ALegOverMidnightTouchesTwoDatesAndOneInsideADayTouchesOne()
    {
        Assert.Equal(1, Days(LegOf(Utc(5, 10, 2), Utc(5, 10, 20))));
        Assert.Equal(2, Days(LegOf(Utc(5, 10, 20), Utc(5, 11, 6))));
        Assert.Equal(46, Days(LegOf(Utc(5, 1, 12), Utc(5, 1, 12).AddDays(45))));
    }

    [Fact]
    public void TwoLegsOnTheSameDayCountOnce()
    {
        Assert.Equal(
            2,
            Days(
                LegOf(Utc(5, 10, 2), Utc(5, 10, 5)),
                LegOf(Utc(5, 10, 8), Utc(5, 10, 11)),
                LegOf(Utc(5, 11, 1), Utc(5, 11, 2))
            )
        );
    }

    [Fact]
    public void AnOpenLegAndAHiddenLegCountAndAStayDoesNot()
    {
        Assert.Equal(
            3,
            Days(
                LegOf(Utc(5, 10, 2), Utc(5, 10, 5), open: true),
                LegOf(Utc(5, 12, 2), Utc(5, 12, 5), visible: false),
                LegOf(Utc(5, 14, 2), Utc(5, 14, 5))
            )
        );
        Assert.Equal(
            0,
            Days(
                LifetimeStatsCalculatorFacts.Seg(
                    Utc(5, 10, 12),
                    Utc(5, 15, 12),
                    0,
                    SegmentKind.Stay
                )
            )
        );
    }

    [Fact]
    public void ALegBeforeSinceIsSkippedAndOneStartingExactlyOnSinceCounts()
    {
        Assert.Equal(
            1,
            Days(
                LegOf(_since, _since.AddHours(5)),
                LegOf(_since.AddDays(-3), _since.AddDays(-2))
            )
        );
    }

    [Fact]
    public void ALegIsCountedInItsOwnZoneAndDatesFromDifferentZonesMeetAsPlainDates()
    {
        // 20:00 UTC on 10 May is 05:00 on 11 May in Tokyo: that Leg touches 11
        // May, and the UTC Leg on 11 May is the same date.
        Assert.Equal(
            1,
            Days(
                LegOf(Utc(5, 10, 20), Utc(5, 10, 21), "Asia/Tokyo"),
                LegOf(Utc(5, 11, 2), Utc(5, 11, 3), "UTC")
            )
        );
        Assert.Equal(
            2,
            Days(
                LegOf(Utc(5, 10, 20), Utc(5, 10, 21), "Asia/Tokyo"),
                LegOf(Utc(5, 10, 2), Utc(5, 10, 3), "UTC")
            )
        );
    }
}
