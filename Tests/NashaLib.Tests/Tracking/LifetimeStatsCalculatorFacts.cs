/*
 * Module Name
 *
 *      LifetimeStatsCalculatorFacts.cs
 *
 * Abstract
 *
 *      The lifetime-stats calculator (L9, S3): the miles are the sum of the stored Leg segments that lie wholly between the
 *      start and the cutoff (both ends inclusive), Stays count nothing, and the five undetected counters are 0 and pending.
 *      Positions are synthetic.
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
    private static readonly DateTimeOffset _since = new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset _cutoff = new(2025, 6, 1, 0, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset _computedAt = new(2025, 6, 2, 0, 0, 0, TimeSpan.Zero);

    internal static Segment Seg(DateTimeOffset start, DateTimeOffset end, double distanceM, SegmentKind kind = SegmentKind.Leg, bool open = false) =>
        new(Vessels.Nasha, kind, start, end, new GeoPoint(0, 0), new GeoPoint(0, 0), 10, distanceM, distanceM, 0, 0, null, 0, null, 0, 0, open, "test");

    internal static PublicPassage Pass(DateTimeOffset start, DateTimeOffset end, double distanceM) =>
        new(start, end, distanceM, [new PublicPoint(start, 10, 20), new PublicPoint(end, 10.1, 20)]);

    private static LifetimeStats Calculate(params PublicPassage[] passages) =>
        LifetimeStatsCalculator.Calculate(new LifetimeStatsRequest(passages, 0, _since, _cutoff, _computedAt));

    [Fact]
    public void MilesAreTheSumOfThePublishedPassagesInNauticalMiles()
    {
        var stats = Calculate(
            Pass(_since.AddDays(1), _since.AddDays(1).AddHours(2), 1852),
            Pass(_since.AddDays(3), _since.AddDays(3).AddHours(2), 1852 * 2.04));

        Assert.Equal(3.0, stats.MilesSailedNm);
    }

    [Fact]
    public void TheSamePassagesGiveTheSameNumbers()
    {
        var passages = new[] { Pass(_since.AddDays(1), _since.AddDays(1).AddHours(2), 777), Pass(_since.AddDays(2), _since.AddDays(2).AddHours(2), 5555) };

        Assert.Equal(Calculate(passages), Calculate(passages), new LifetimeStatsComparer());
    }

    [Fact]
    public void ThePlainValuesAreSetOnTheRecord()
    {
        var stats = Calculate();

        Assert.Equal((_since, _cutoff, _computedAt, LifetimeStatsCalculator.DetectorVersion), (stats.Since, stats.ComputedThrough, stats.ComputedAt, stats.DetectorVersion));
        Assert.Equal("published-passages-1", stats.DetectorVersion);
    }

    [Fact]
    public void APassageStartingExactlyOnSinceCountsAndOneStartingBeforeItDoesNot()
    {
        var on = Pass(_since, _since.AddHours(2), 1852);
        var before = Pass(_since.AddMilliseconds(-1), _since.AddHours(3), 1852 * 5);

        Assert.Equal(1.0, Calculate(on, before).MilesSailedNm);
    }

    [Fact]
    public void APassageEndingExactlyOnTheCutoffCountsAndOneEndingAMillisecondAfterItDoesNot()
    {
        var on = Pass(_cutoff.AddHours(-2), _cutoff, 1852);
        var late = Pass(_cutoff.AddHours(-2), _cutoff.AddMilliseconds(1), 1852 * 5);

        Assert.Equal(1.0, Calculate(on, late).MilesSailedNm);
    }

    [Fact]
    public void NoPassagesCountNothing()
    {
        Assert.Equal(0, Calculate().MilesSailedNm);
    }

    [Fact]
    public void TheMilesOfThePassagesTheCapDroppedAreAddedToo()
    {
        var stats = LifetimeStatsCalculator.Calculate(new LifetimeStatsRequest([Pass(_since.AddDays(1), _since.AddDays(1).AddHours(1), 1852)], 1852 * 4, _since, _cutoff, _computedAt));

        Assert.Equal(5.0, stats.MilesSailedNm);
    }

    [Fact]
    public void TheFiveUndetectedCountersAreZeroAndMarkedPending()
    {
        var stats = Calculate(Pass(_since.AddDays(1), _since.AddDays(1).AddHours(1), 1852));

        Assert.Equal([0, 0, 0, 0, 0], [stats.Passages, stats.NightsAtAnchor, stats.NightsOnMooring, stats.NightsInMarina, stats.CountriesVisited]);
        Assert.Equal("published-passages-1", stats.Sources[LifetimeCounters.MilesSailed]);
        Assert.All(
            new[] { LifetimeCounters.Passages, LifetimeCounters.NightsAtAnchor, LifetimeCounters.NightsOnMooring, LifetimeCounters.NightsInMarina, LifetimeCounters.CountriesVisited },
            counter => Assert.Equal(LifetimeSources.Pending, stats.Sources[counter]));
        Assert.Equal(LifetimeCounters.All.Count, stats.Sources.Count);
    }

    [Fact]
    public void ResultsAreEqualIgnoringOnlyTheComputedTimes()
    {
        var stats = Calculate(Pass(_since.AddDays(1), _since.AddDays(1).AddHours(1), 1852));

        Assert.True(stats.SameResultAs(stats with { ComputedAt = _computedAt.AddHours(1), ComputedThrough = _cutoff.AddHours(1) }));
        Assert.False(stats.SameResultAs(stats with { MilesSailedNm = stats.MilesSailedNm + 0.1 }));
        Assert.False(stats.SameResultAs(stats with { Sources = new Dictionary<string, string>(stats.Sources) { [LifetimeCounters.Passages] = "x" } }));
        Assert.False(stats.SameResultAs(null));
    }

    internal sealed class LifetimeStatsComparer : IEqualityComparer<LifetimeStats>
    {
        public bool Equals(LifetimeStats? left, LifetimeStats? right) => left is not null && left.SameResultAs(right) && left.ComputedAt == right!.ComputedAt;

        public int GetHashCode(LifetimeStats stats) => stats.MilesSailedNm.GetHashCode();
    }
}
