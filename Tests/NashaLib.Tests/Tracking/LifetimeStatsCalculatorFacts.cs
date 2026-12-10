/*
 * Module Name
 *
 *      LifetimeStatsCalculatorFacts.cs
 *
 * Abstract
 *
 *      The lifetime-stats calculator (L9, S3): the same fixes give the same numbers, both ends of the range are
 *      inclusive, legs are not bridged, noise is dropped, and the five undetected counters are 0 and pending.
 *      Positions are synthetic: points along a line, made from distances, not places.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using NashaLib.Common;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public class LifetimeStatsCalculatorFacts
{
    private const double MetresPerDegree = 6_371_008.8 * Math.PI / 180;

    private static readonly DateTimeOffset _since = new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset _cutoff = new(2025, 6, 1, 0, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset _computedAt = new(2025, 6, 2, 0, 0, 0, TimeSpan.Zero);

    // A point this many metres north of the origin of a synthetic line.
    private static PositionFix Fix(string id, DateTimeOffset time, double metresNorth, bool valid = true) =>
        new(Vessels.Nasha, "test", FixSourceKind.Import, id, time, metresNorth / MetresPerDegree, 0, valid);

    private static LifetimeStats Calculate(IReadOnlyList<PositionFix> fixes, LegSplitter? splitter = null) =>
        LifetimeStatsCalculator.Calculate(new LifetimeStatsRequest(fixes, _since, _cutoff, _computedAt) { LegSplitter = splitter ?? LifetimeStatsCalculator.PlaceholderSplit });

    // Fixes ten minutes apart, each stepMetres further along the line, starting at start.
    private static List<PositionFix> Line(DateTimeOffset start, int count, double stepMetres = 1000, double firstMetres = 0) =>
        [.. Enumerable.Range(0, count).Select(fixIdx => Fix($"f{fixIdx}", start.AddMinutes(10 * fixIdx), firstMetres + stepMetres * fixIdx))];

    [Fact]
    public void MilesAreTheGreatCircleDistanceAlongTheLegInNauticalMiles()
    {
        var stats = Calculate(Line(_since.AddDays(1), 4));

        Assert.Equal(1.6, stats.MilesSailedNm);
    }

    [Fact]
    public void TheSameFixesGiveTheSameNumbers()
    {
        var fixes = Line(_since.AddDays(1), 30, 777);

        Assert.Equal(Calculate(fixes), Calculate(fixes), new LifetimeStatsComparer());
    }

    [Fact]
    public void ThePlainValuesAreSetOnTheRecord()
    {
        var stats = Calculate(Line(_since.AddDays(1), 2));

        Assert.Equal((_since, _cutoff, _computedAt, LifetimeStatsCalculator.DetectorVersion), (stats.Since, stats.ComputedThrough, stats.ComputedAt, stats.DetectorVersion));
        Assert.Equal("gap-legs-0", stats.DetectorVersion);
    }

    [Fact]
    public void AFixExactlyOnSinceCountsAndOneBeforeItDoesNot()
    {
        var before = Fix("before", _since.AddMinutes(-10), -1000);
        var onSince = Fix("on", _since, 0);
        var after = Fix("after", _since.AddMinutes(10), 1000);

        Assert.Equal(0.5, Calculate([before, onSince, after]).MilesSailedNm);

        var seen = new List<PositionFix>();
        Calculate([before, onSince, after], fixes => { seen.AddRange(fixes); return []; });
        Assert.Equal(["on", "after"], seen.Select(fix => fix.SourceFixId));
    }

    [Fact]
    public void AFixExactlyOnTheCutoffCountsAndOneMillisecondAfterItDoesNot()
    {
        var seen = new List<PositionFix>();
        var fixes = new[]
        {
            Fix("a", _cutoff.AddMinutes(-10), 0),
            Fix("on", _cutoff, 1000),
            Fix("late", _cutoff.AddMilliseconds(1), 2000),
        };

        Calculate(fixes, kept => { seen.AddRange(kept); return []; });

        Assert.Equal(["a", "on"], seen.Select(fix => fix.SourceFixId));
        Assert.Equal(0.5, Calculate(fixes).MilesSailedNm);
    }

    [Fact]
    public void LegsAreNotBridgedAcrossAGap()
    {
        var first = Line(_since.AddDays(1), 2);
        var second = Line(_since.AddDays(1).AddHours(7), 2, firstMetres: 500_000);

        var stats = Calculate([.. first, .. second]);

        // Two 1 km legs; bridging would add the 499 km between them.
        Assert.Equal(1.1, stats.MilesSailedNm);
    }

    [Fact]
    public void ASingleFixCountsNothing()
    {
        Assert.Equal(0, Calculate([Fix("only", _since.AddDays(1), 0)]).MilesSailedNm);
        Assert.Equal(0, Calculate([]).MilesSailedNm);
    }

    [Fact]
    public void InvalidFixesAreIgnored()
    {
        var fixes = Line(_since.AddDays(1), 3);
        fixes.Insert(1, Fix("bad", fixes[0].Time.AddMinutes(5), 900_000, valid: false));

        Assert.Equal(1.1, Calculate(fixes).MilesSailedNm);
    }

    [Fact]
    public void AnImplausibleJumpIsDroppedAndTheNextGoodFixCountsFromTheLastGoodOne()
    {
        var start = _since.AddDays(1);
        var fixes = new[]
        {
            Fix("a", start, 0),
            Fix("b", start.AddMinutes(10), 1000),
            Fix("jump", start.AddMinutes(20), 500_000),
            Fix("c", start.AddMinutes(30), 2000),
        };

        Assert.Equal(1.1, Calculate(fixes).MilesSailedNm);
    }

    [Fact]
    public void AFixAtTheSameTimeButFarAwayIsDropped()
    {
        var start = _since.AddDays(1);

        Assert.Equal(0, Calculate([Fix("a", start, 0), Fix("b", start, 5000)]).MilesSailedNm);
    }

    [Fact]
    public void ASpeedJustUnderTheLimitCountsAndJustOverIsDropped()
    {
        var start = _since.AddDays(1);
        var limitMetresPerSecond = LifetimeStatsCalculator.MaxSpeedKnots * LifetimeStatsCalculator.MetresPerNauticalMile / 3600;

        Assert.Equal(0.5, Calculate([Fix("a", start, 0), Fix("b", start.AddSeconds(1000 / (limitMetresPerSecond * 0.99)), 1000)]).MilesSailedNm);
        Assert.Equal(0, Calculate([Fix("a", start, 0), Fix("b", start.AddSeconds(1000 / (limitMetresPerSecond * 1.5)), 1000)]).MilesSailedNm);
    }

    [Fact]
    public void WanderBelowTheMinimumStepAddsNothingButSlowDriftStillAddsUp()
    {
        var start = _since.AddDays(1);
        var wander = Enumerable.Range(0, 20).Select(fixIdx => Fix($"w{fixIdx}", start.AddMinutes(fixIdx), fixIdx % 2 * 10)).ToList();
        var drift = Enumerable.Range(0, 100).Select(fixIdx => Fix($"d{fixIdx}", start.AddSeconds(36 * fixIdx), 10.0 * fixIdx)).ToList();

        Assert.Equal(0, Calculate(wander).MilesSailedNm);

        // 99 steps of 10 m: stepping only from the last counted position keeps the whole 990 m.
        Assert.Equal(0.5, Calculate(drift).MilesSailedNm);
    }

    [Fact]
    public void AfterTooManyGlitchesInARowTheNextFixIsTheNewStart()
    {
        var start = _since.AddDays(1);
        var fixes = new List<PositionFix> { Fix("bad-first", start, 0) };
        fixes.AddRange(Enumerable.Range(1, 5).Select(fixIdx => Fix($"g{fixIdx}", start.AddMinutes(10 * fixIdx), 1_000_000 + 1000.0 * fixIdx)));

        // Four dropped, then the fifth is the new start and nothing is counted for it; only its successor's 1 km is.
        Assert.Equal(0.5, Calculate(fixes).MilesSailedNm);
    }

    [Fact]
    public void TheFiveUndetectedCountersAreZeroAndMarkedPending()
    {
        var stats = Calculate(Line(_since.AddDays(1), 5));

        Assert.Equal([0, 0, 0, 0, 0], [stats.Passages, stats.NightsAtAnchor, stats.NightsOnMooring, stats.NightsInMarina, stats.CountriesVisited]);
        Assert.Equal("gap-legs-0", stats.Sources[LifetimeCounters.MilesSailed]);
        Assert.All(
            new[] { LifetimeCounters.Passages, LifetimeCounters.NightsAtAnchor, LifetimeCounters.NightsOnMooring, LifetimeCounters.NightsInMarina, LifetimeCounters.CountriesVisited },
            counter => Assert.Equal(LifetimeSources.Pending, stats.Sources[counter]));
        Assert.Equal(LifetimeCounters.All.Count, stats.Sources.Count);
    }

    [Fact]
    public void WithNoFixesEverythingIsZeroAndStillPending()
    {
        var stats = Calculate([]);

        Assert.Equal(0, stats.MilesSailedNm);
        Assert.Equal(LifetimeSources.GapLegs0, stats.Sources[LifetimeCounters.MilesSailed]);
    }

    [Fact]
    public void ResultsAreEqualIgnoringOnlyTheComputedTimes()
    {
        var stats = Calculate(Line(_since.AddDays(1), 4));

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
