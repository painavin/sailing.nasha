// Facts about the leg and stay splitter (D0, D1): the 2025-trip shape, every edge in the brief, and the invariants.
using System;
using System.Collections.Generic;
using System.Linq;

using NashaLib.Common;
using NashaLib.Tracking;

using Xunit;


namespace NashaLib.Tests;

public sealed class LegStaySplitterFacts
{
    private static readonly SegmentOptions _defaults = new();

    private static LegStaySplit Split(IEnumerable<PositionFix> fixes, SegmentOptions? options = null) =>
        new LegStaySplitter().Split(Vessels.Nasha, [.. fixes], options ?? _defaults);

    private static LegStaySplit Split(SyntheticTrack track, SegmentOptions? options = null) => Split(track.Fixes, options);

    private static void AssertInvariants(LegStaySplit split)
    {
        Assert.Equal(split.FixesRead, split.Invalid + split.Duplicates + split.Outliers + split.Accepted);
        Assert.Equal(split.Accepted, split.Segments.Sum(segment => segment.Fixes) + split.DroppedLegFixes);
        Assert.Equal(split.Segments.Count, split.Segments.Select(segment => segment.Id).Distinct(StringComparer.Ordinal).Count());
        for (var segmentIdx = 0; segmentIdx < split.Segments.Count; segmentIdx++)
        {
            var segment = split.Segments[segmentIdx];
            Assert.True(segment.Start <= segment.End);
            if (segmentIdx > 0)
            {
                Assert.True(split.Segments[segmentIdx - 1].End < segment.Start, "segments overlap or are out of order");
            }
        }
    }

    // Thirteen stays and thirteen legs, the shape of the 2025 trip.
    private static SyntheticTrack Trip(bool withSog = true)
    {
        var track = new SyntheticTrack(withSog).Start();
        for (var pairIdx = 0; pairIdx < 13; pairIdx++)
        {
            track.Stay(480).Sail(180);
        }

        return track;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ATripOfThirteenStaysAndThirteenLegsGivesExactlyThat(bool withSog)
    {
        var split = Split(Trip(withSog));

        Assert.Equal(13, split.Legs);
        Assert.Equal(13, split.Stays);
        Assert.Equal(0, split.DroppedLegs);
        Assert.Equal(0, split.Outliers);
        Assert.Equal(
            Enumerable.Range(0, 26).Select(segmentIdx => segmentIdx % 2 == 0 ? SegmentKind.Stay : SegmentKind.Leg),
            split.Segments.Select(segment => segment.Kind));
        AssertInvariants(split);

        // 3 hours at 5 knots is 15 nm; the leg's own fixes miss the first step (a few percent).
        Assert.All(split.Segments.Where(segment => segment.Kind == SegmentKind.Leg), leg =>
        {
            Assert.InRange(leg.DistanceM / 1852, 13.5, 15.5);
            Assert.True(Math.Min(leg.AvgCourseDegTrue!.Value, 360 - leg.AvgCourseDegTrue.Value) < 0.01);
            Assert.Equal(0, leg.GapCount);
        });
        Assert.All(split.Segments.Where(segment => segment.Kind == SegmentKind.Stay), stay =>
        {
            Assert.NotNull(stay.Centre);
            Assert.InRange(stay.RadiusM!.Value, 0, 50);
            Assert.Null(stay.AvgCourseDegTrue);
            Assert.True(stay.End - stay.Start >= TimeSpan.FromHours(7));
        });
    }

    [Fact]
    public void OnlyTheLastSegmentIsOpen()
    {
        var split = Split(Trip());

        Assert.True(split.Segments[^1].Open);
        Assert.All(split.Segments.Take(split.Segments.Count - 1), segment => Assert.False(segment.Open));
    }

    [Fact]
    public void ATripEndingAtAnchorLeavesTheOpenStayOpen()
    {
        var split = Split(new SyntheticTrack().Start().Stay(60).Sail(60).Stay(120));

        Assert.Equal([SegmentKind.Stay, SegmentKind.Leg, SegmentKind.Stay], split.Segments.Select(segment => segment.Kind));
        Assert.True(split.Segments[^1].Open);
        Assert.False(split.Segments[1].Open);
    }

    [Fact]
    public void AStayWhoseStoppedFixesSpanExactlyTheMinimumTimeCounts()
    {
        // Seven fixes five minutes apart: the stopped stretch starts at the first slow fix and spans exactly 30 minutes.
        var split = Split(new SyntheticTrack().Start().Sail(60).Stay(35).Sail(60));

        Assert.Equal([SegmentKind.Leg, SegmentKind.Stay, SegmentKind.Leg], split.Segments.Select(segment => segment.Kind));
        Assert.Equal(TimeSpan.FromMinutes(30), split.Segments[1].End - split.Segments[1].Start);
    }

    [Fact]
    public void AStopOneFixShortOfTheMinimumIsPartOfTheLeg()
    {
        var split = Split(new SyntheticTrack().Start().Sail(60).Stay(30).Sail(60));

        Assert.Equal([SegmentKind.Leg], split.Segments.Select(segment => segment.Kind));
        AssertInvariants(split);
    }

    [Fact]
    public void AStayWanderingJustInsideTheRadiusCountsAndJustOutsideDoesNot()
    {
        Assert.Equal(1, Split(new SyntheticTrack().Start().Stay(60, wobbleM: 199)).Stays);
        Assert.Equal(0, Split(new SyntheticTrack().Start().Stay(60, wobbleM: 201)).Stays);
    }

    [Fact]
    public void ASingleMissingFixMidLegDoesNotSplitIt()
    {
        var track = new SyntheticTrack().Start().Stay(60).Sail(120).Stay(60);
        track.Fixes.RemoveAt(12 + 1 + 10);

        var split = Split(track);

        Assert.Equal([SegmentKind.Stay, SegmentKind.Leg, SegmentKind.Stay], split.Segments.Select(segment => segment.Kind));
        Assert.Equal(0, split.Gaps);
    }

    [Fact]
    public void ABriefSpeedSpikeInAStayOrADipInALegSplitsNothing()
    {
        var track = new SyntheticTrack().Start().Stay(120).Sail(120).Stay(120);
        var spikeIdx = 12;
        track.Fixes[spikeIdx] = track.Fixes[spikeIdx] with { SogMps = 4 * 1852.0 / 3600 };
        var dipIdx = 24 + 12;
        track.Fixes[dipIdx] = track.Fixes[dipIdx] with { SogMps = 0.1 * 1852.0 / 3600 };

        var split = Split(track);

        Assert.Equal([SegmentKind.Stay, SegmentKind.Leg, SegmentKind.Stay], split.Segments.Select(segment => segment.Kind));
        AssertInvariants(split);
    }

    [Fact]
    public void AStopLongerThanTheStayMinimumInTheMiddleOfAPassageIsAStay()
    {
        // Forty minutes of nothing outlasts both the hysteresis and the 30 minute stay minimum.
        var split = Split(new SyntheticTrack().Start().Sail(60).Stay(40).Sail(60));

        Assert.Equal([SegmentKind.Leg, SegmentKind.Stay, SegmentKind.Leg], split.Segments.Select(segment => segment.Kind));
    }

    [Fact]
    public void AFixThatJumpsFasterThanTheGateIsDroppedAndCounted()
    {
        var track = new SyntheticTrack().Start().Stay(60).Sail(120).Stay(60);
        var jumpIdx = 12 + 1 + 10;
        track.Fixes[jumpIdx] = track.Fixes[jumpIdx] with { Latitude = track.Fixes[jumpIdx].Latitude + 0.09 };

        var split = Split(track);

        Assert.Equal(1, split.Outliers);
        Assert.Equal([SegmentKind.Stay, SegmentKind.Leg, SegmentKind.Stay], split.Segments.Select(segment => segment.Kind));
        AssertInvariants(split);
    }

    [Fact]
    public void ASpeedJustUnderTheGateIsKeptAndJustOverIsDropped()
    {
        var gate = new SegmentOptions { MaxPlausibleSpeedKn = 20 };
        var under = new SyntheticTrack().Start().Sail(10, knots: 19.5, stepMinutes: 5);
        var over = new SyntheticTrack().Start().Sail(10, knots: 20.5, stepMinutes: 5);

        Assert.Equal(0, Split(under, gate).Outliers);
        Assert.Equal(2, Split(over, gate).Outliers);
    }

    [Fact]
    public void AGapInsideOneStayLeavesOneStayWithTheGapCounted()
    {
        var split = Split(new SyntheticTrack().Start().Stay(120).Silence(TimeSpan.FromHours(3)).Stay(120));

        var stay = Assert.Single(split.Segments);
        Assert.Equal(SegmentKind.Stay, stay.Kind);
        Assert.Equal(1, stay.GapCount);
        Assert.Equal(1, split.Gaps);
        Assert.Equal(TimeSpan.FromMinutes(185).TotalSeconds, stay.GapSeconds);
        Assert.Equal(1 + 24 + 24, stay.Fixes);
    }

    [Fact]
    public void AGapBetweenTwoPlacesEndsTheFirstSegmentAndStartsTheNext()
    {
        var split = Split(new SyntheticTrack().Start().Stay(120).Silence(TimeSpan.FromHours(2), moveNorthM: 5_000).Stay(120));

        Assert.Equal([SegmentKind.Stay, SegmentKind.Stay], split.Segments.Select(segment => segment.Kind));
        Assert.All(split.Segments, stay => Assert.Equal(0, stay.GapCount));
        Assert.Equal(1, split.Gaps);
        AssertInvariants(split);
    }

    [Fact]
    public void AGapWithTheBoatInTheSamePlaceIsAStayEvenWithNoStoppedFixes()
    {
        // The device was off at anchor: the last fix before and the first after are both underway, yet the boat sat still for 13 hours.
        var split = Split(new SyntheticTrack().Start().Sail(60).Silence(TimeSpan.FromHours(13)).Ping(TimeSpan.FromMinutes(1), sogKn: 4).Sail(60));

        Assert.Equal([SegmentKind.Leg, SegmentKind.Stay, SegmentKind.Leg], split.Segments.Select(segment => segment.Kind));
        var stay = split.Segments[1];
        Assert.Equal((2, 1), (stay.Fixes, stay.GapCount));
        Assert.True(stay.End - stay.Start > TimeSpan.FromHours(13));
        AssertInvariants(split);
    }

    [Fact]
    public void AGapBetweenAMovingLegAndALaterStayEndsTheLegAtTheLastFix()
    {
        var split = Split(new SyntheticTrack().Start().Sail(60).Silence(TimeSpan.FromHours(3), moveNorthM: 20_000).Stay(60));

        Assert.Equal([SegmentKind.Leg, SegmentKind.Stay], split.Segments.Select(segment => segment.Kind));
        Assert.Equal(0, split.Segments[0].GapCount);
    }

    [Fact]
    public void AGapExactlyTheGapHoursIsNotAGapAndOneSecondMoreIs()
    {
        var exact = Split(new SyntheticTrack().Start().Stay(240, stepMinutes: 60));
        Assert.Equal(0, exact.Gaps);
        Assert.Equal(0, Assert.Single(exact.Segments).GapCount);

        var over = new SyntheticTrack().Start().Stay(240, stepMinutes: 60);
        over.Fixes[^1] = over.Fixes[^1] with { Time = over.Fixes[^1].Time + TimeSpan.FromSeconds(1) };
        var split = Split(over);
        Assert.Equal(1, split.Gaps);
        Assert.Equal(1, Assert.Single(split.Segments).GapCount);
    }

    [Fact]
    public void GapHoursTakesFractions()
    {
        var options = new SegmentOptions { GapHours = 0.5 };

        Assert.Equal(TimeSpan.FromMinutes(30), options.Gap);
        Assert.True(Split(new SyntheticTrack().Start().Stay(120, stepMinutes: 31), options).Gaps > 0);
        Assert.Equal(0, Split(new SyntheticTrack().Start().Stay(120, stepMinutes: 30), options).Gaps);
    }

    [Fact]
    public void FixesOutOfOrderOrDuplicatedGiveTheSameSegments()
    {
        var track = new SyntheticTrack().Start().Stay(60).Sail(120).Stay(60);
        var expected = Split(track);
        var scrambled = track.Fixes.AsEnumerable().Reverse().ToList();
        scrambled.Add(track.Fixes[5]);
        scrambled.Add(track.Fixes[5] with { SourceFixId = "other-id" });

        var split = Split(scrambled);

        Assert.Equal(expected.Segments, split.Segments);
        Assert.Equal(2, split.Duplicates);
    }

    [Fact]
    public void InvalidFixesAreDroppedAndCounted()
    {
        var track = new SyntheticTrack().Start().Stay(60);
        track.Fixes[3] = track.Fixes[3] with { Valid = false };

        var split = Split(track);

        Assert.Equal(1, split.Invalid);
        AssertInvariants(split);
    }

    [Fact]
    public void OneFixOnlyAndNoFixesGiveNoSegments()
    {
        var one = Split(new SyntheticTrack().Start());
        Assert.Empty(one.Segments);
        Assert.Equal(1, one.DroppedLegs);
        Assert.Equal(1, one.DroppedLegFixes);
        AssertInvariants(one);

        var none = Split([]);
        Assert.Empty(none.Segments);
        Assert.Equal(0, none.FixesRead);
    }

    [Fact]
    public void ALoneFixBetweenTwoStaysIsDroppedAsALegOfOneFix()
    {
        var split = Split(new SyntheticTrack().Start().Stay(60).Sail(5).Stay(60));

        Assert.Equal([SegmentKind.Stay, SegmentKind.Stay], split.Segments.Select(segment => segment.Kind));
        AssertInvariants(split);
    }

    [Fact]
    public void TheSameFixesGiveTheSameSegmentsAndANewVersionChangesTheVersionString()
    {
        var track = Trip();
        var first = Split(track);
        var second = Split(track);

        Assert.Equal(first.Segments, second.Segments);
        Assert.Equal(first.Segments.Select(segment => segment.Id), second.Segments.Select(segment => segment.Id));
        var changed = new SegmentOptions { StayMinMinutes = 45 };
        Assert.NotEqual(_defaults.SplitterVersion, changed.SplitterVersion);
        Assert.All(first.Segments, segment => Assert.Equal(_defaults.SplitterVersion, segment.SplitterVersion));
        Assert.StartsWith(LegStaySplitter.RulesVersion + ";", _defaults.SplitterVersion, StringComparison.Ordinal);
    }

    [Fact]
    public void AStayStraddlingTheAntimeridianHasACentreNearIt()
    {
        var split = Split(new SyntheticTrack(longitude: 179.9999).Start().Stay(60, wobbleM: 30));

        var stay = Assert.Single(split.Segments);
        Assert.InRange(Math.Abs(stay.Centre!.Longitude), 179.99, 180);
        Assert.InRange(stay.RadiusM!.Value, 0, 60);
    }

    [Fact]
    public void ALegAcrossTheAntimeridianHasASensibleLength()
    {
        var split = Split(new SyntheticTrack(longitude: 179.99).Start().Sail(60, east: true));

        var leg = Assert.Single(split.Segments);
        Assert.InRange(leg.DistanceM, 7_000, 10_000);
        Assert.InRange(leg.AvgCourseDegTrue!.Value, 89, 91);
    }

    // The segments cover every accepted fix exactly once and never overlap, whatever the track looks like.
    [Fact]
    public void RandomTracksKeepTheCoverageAndOrderingInvariants()
    {
        for (var seed = 1; seed <= 60; seed++)
        {
            var random = new Random(seed);
            var track = new SyntheticTrack(withSog: random.Next(2) == 0).Start();
            for (var stepIdx = 0; stepIdx < 20; stepIdx++)
            {
                switch (random.Next(4))
                {
                    case 0:
                        track.Stay(random.Next(1, 24) * 5, wobbleM: random.Next(0, 250));
                        break;
                    case 1:
                        track.Sail(random.Next(1, 30) * 5, knots: 1 + random.NextDouble() * 12);
                        break;
                    case 2:
                        track.Silence(TimeSpan.FromMinutes(random.Next(30, 400)), random.Next(2) * random.Next(0, 9_000));
                        track.Ping(TimeSpan.FromMinutes(5));
                        break;
                    default:
                        track.Stay(random.Next(1, 6) * 5);
                        break;
                }
            }

            AssertInvariants(Split(track));
        }
    }
}
