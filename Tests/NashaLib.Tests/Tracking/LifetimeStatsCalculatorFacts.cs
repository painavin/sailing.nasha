/*
 * Module Name
 *
 *      LifetimeStatsCalculatorFacts.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-serving.md section 6
 *      docs/architecture/tracking/gps-fix-privacy.md section 5
 *
 * Abstract
 *
 *      The lifetime-stats calculator: the miles are the sum of the stored
 *      closed Leg segments that lie wholly between the start and the cutoff
 *      (both ends inclusive), Stays and the open segment count nothing, each
 *      Leg is one passage, and the countries are the distinct stored ones of
 *      the Stays and the Leg ends. Positions are synthetic.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using NashaLib.Common;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public class LifetimeStatsCalculatorFacts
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
        2025,
        6,
        2,
        0,
        0,
        0,
        TimeSpan.Zero
    );

    internal static Segment Seg(
        DateTimeOffset start,
        DateTimeOffset end,
        double distanceM,
        SegmentKind kind = SegmentKind.Leg,
        bool open = false
    ) =>
        new(
            Vessels.Nasha,
            kind,
            start,
            end,
            new GeoPoint(0, 0),
            new GeoPoint(0, 0),
            10,
            distanceM,
            distanceM,
            0,
            0,
            null,
            0,
            null,
            0,
            0,
            open
        )
        {
            Centre = kind == SegmentKind.Stay ? new GeoPoint(0, 0) : null,
            RadiusM = kind == SegmentKind.Stay ? 50.0 : null,
            StayKind = kind == SegmentKind.Stay ? StayKind.Marina : null,
            StayKindSource =
                kind == SegmentKind.Stay ? ValueSource.Default : null,
        };

    private static LifetimeStats Calculate(params Segment[] segments) =>
        LifetimeStatsCalculator.Calculate(
            new LifetimeStatsRequest(segments, _since, _computedAt)
        );

    private static Segment Leg(
        DateTimeOffset start,
        double distanceM,
        bool open = false
    ) => Seg(start, start.AddHours(2), distanceM, SegmentKind.Leg, open);

    [Fact]
    public void MilesAreTheSumOfTheLegsInNauticalMiles()
    {
        LifetimeStats stats = Calculate(
            Leg(_since.AddDays(1), 1852),
            Leg(_since.AddDays(3), 1852 * 2.04)
        );

        Assert.Equal(3.0, stats.MilesSailedNm);
    }

    [Fact]
    public void TheSameSegmentsGiveTheSameNumbers()
    {
        Segment[] segments = new[]
        {
            Leg(_since.AddDays(1), 777),
            Leg(_since.AddDays(2), 5555),
        };

        Assert.Equal(
            Calculate(segments),
            Calculate(segments),
            new LifetimeStatsComparer()
        );
    }

    [Fact]
    public void ThePlainValuesAreSetOnTheRecord()
    {
        LifetimeStats stats = Calculate();

        Assert.Equal((_since, _computedAt), (stats.Since, stats.ComputedAt));
    }

    [Fact]
    public void ALegStartingExactlyOnSinceCountsAndOneStartingBeforeItDoesNot()
    {
        Segment on = Leg(_since, 1852);
        Segment before = Leg(_since.AddMilliseconds(-1), 1852 * 5);

        Assert.Equal(1.0, Calculate(on, before).MilesSailedNm);
    }

    [Fact]
    public void AnOpenLegCountsAndAStayNeverDoes()
    {
        Segment open = Leg(_since.AddDays(2), 1852 * 3, open: true);
        Segment stay = Seg(
            _since.AddDays(1),
            _since.AddDays(2),
            1852 * 9,
            SegmentKind.Stay
        );

        Assert.Equal(
            4.0,
            Calculate(Leg(_since.AddDays(1), 1852), open, stay).MilesSailedNm
        );
    }

    [Fact]
    public void NoSegmentsCountNothing()
    {
        Assert.Equal(0, Calculate().MilesSailedNm);
    }

    [Fact]
    public void EachLegIsOnePassageOpenOrClosedAndStaysNeverCount()
    {
        Segment open = Leg(_since.AddDays(5), 100, open: true);
        Segment stay = Seg(
            _since.AddDays(1),
            _since.AddDays(2),
            1852 * 9,
            SegmentKind.Stay
        );

        Assert.Equal(
            3,
            Calculate(
                Leg(_since.AddDays(1), 1852),
                Leg(_since.AddDays(3), 50),
                open,
                stay
            ).Passages
        );
    }

    [Fact]
    public void ALegBeforeSinceIsNotAPassageAndOneExactlyOnSinceIs()
    {
        Assert.Equal(
            1,
            Calculate(
                Leg(_since, 1852),
                Leg(_since.AddMilliseconds(-1), 1852)
            ).Passages
        );
    }

    [Fact]
    public void NoSegmentsOrOnlyStaysGiveZeroPassages()
    {
        Assert.Equal(0, Calculate().Passages);
        Assert.Equal(
            0,
            Calculate(
                Seg(_since.AddDays(1), _since.AddDays(2), 0, SegmentKind.Stay)
            ).Passages
        );
    }

    [Fact]
    public void CountriesAreZeroWithNoneStoredAndMilesPassagesAndNightsAreMeasured()
    {
        LifetimeStats stats = Calculate(Leg(_since.AddDays(1), 1852));

        Assert.Equal(
            [0, 0, 0, 1, 0],
            [
                stats.NightsAtAnchor,
                stats.NightsOnMooring,
                stats.NightsInMarina,
                stats.NightsOnPassage,
                stats.CountriesVisited,
            ]
        );
        Assert.Equal(1, stats.Passages);
    }

    private static Segment In(Segment segment, string? country) =>
        segment with
        {
            Country = country,
        };

    [Fact]
    public void CountriesAreTheDistinctStoredCountriesOverTheStaysOnlyAndALegCountsNone()
    {
        LifetimeStats stats = Calculate(
            In(Leg(_since.AddDays(1), 1852), "ZZ"),
            In(
                Seg(_since.AddDays(2), _since.AddDays(3), 0, SegmentKind.Stay),
                "AB"
            ),
            In(Leg(_since.AddDays(4), 1852), "AC"),
            In(
                Seg(_since.AddDays(5), _since.AddDays(6), 0, SegmentKind.Stay),
                "AB"
            ),
            In(
                Seg(_since.AddDays(7), _since.AddDays(8), 0, SegmentKind.Stay),
                "AC"
            )
        );

        Assert.Equal(2, stats.CountriesVisited);
    }

    [Fact]
    public void ASegmentWithNoStoredCountryOrAnInvalidOneCountsForNothing()
    {
        LifetimeStats stats = Calculate(
            Leg(_since.AddDays(1), 1852),
            In(
                Seg(_since.AddDays(2), _since.AddDays(3), 0, SegmentKind.Stay),
                "usa"
            ),
            In(
                Seg(_since.AddDays(4), _since.AddDays(5), 0, SegmentKind.Stay),
                "AA"
            )
        );

        Assert.Equal(1, stats.CountriesVisited);
    }

    [Fact]
    public void AnOpenStayAndAHiddenStayCountTheirCountries()
    {
        Segment open = In(
            Seg(
                _since.AddDays(1),
                _since.AddDays(2),
                0,
                SegmentKind.Stay,
                open: true
            ),
            "AA"
        );
        Segment hidden = In(
            Seg(_since.AddDays(3), _since.AddDays(4), 0, SegmentKind.Stay),
            "AC"
        ) with
        {
            PublicVisible = false,
        };

        Assert.Equal(2, Calculate(open, hidden).CountriesVisited);
    }

    [Fact]
    public void ACountrySegmentBeforeTheStartDateIsNotCounted()
    {
        LifetimeStats stats = Calculate(
            In(
                Seg(
                    _since.AddDays(-3),
                    _since.AddDays(-2),
                    0,
                    SegmentKind.Stay
                ),
                "AA"
            ),
            In(
                Seg(_since.AddDays(1), _since.AddDays(2), 0, SegmentKind.Stay),
                "AC"
            )
        );

        Assert.Equal(1, stats.CountriesVisited);
    }

    [Fact]
    public void ResultsAreEqualIgnoringOnlyTheComputedTimes()
    {
        LifetimeStats stats = Calculate(Leg(_since.AddDays(1), 1852));

        Assert.True(
            stats.SameResultAs(
                stats with
                {
                    ComputedAt = _computedAt.AddHours(1),
                }
            )
        );
        Assert.False(
            stats.SameResultAs(
                stats with
                {
                    MilesSailedNm = stats.MilesSailedNm + 0.1,
                }
            )
        );
        Assert.False(
            stats.SameResultAs(stats with { Passages = stats.Passages + 1 })
        );
        Assert.False(stats.SameResultAs(null));
    }

    internal sealed class LifetimeStatsComparer
        : IEqualityComparer<LifetimeStats>
    {
        public bool Equals(LifetimeStats? left, LifetimeStats? right) =>
            left is not null
            && left.SameResultAs(right)
            && left.ComputedAt == right!.ComputedAt;

        public int GetHashCode(LifetimeStats stats) =>
            stats.MilesSailedNm.GetHashCode();
    }
}
