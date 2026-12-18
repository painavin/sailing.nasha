/*
 * Module Name
 *
 *      LegStaySplitterFacts.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-processing.md section 5.3
 *
 * Abstract
 *
 *      Facts about the leg and stay splitter (D0, gps-fix-processing section
 *      5.3): the 2025-trip shape, the midnight rule, every edge, and the
 *      invariants.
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

public sealed class LegStaySplitterFacts
{
    // Midnight is 00:00 UTC here; tracks start at 12:00, so a stop of 14 hours
    // or more spans one.
    private static readonly SplitRules _defaults = new(
        new SegmentOptions(),
        "UTC"
    );

    private static readonly TimeSpan _night = TimeSpan.FromMinutes(840);

    private static LegStaySplit Split(
        IEnumerable<GpsFix> gpsFixes,
        SplitRules? options = null
    ) =>
        new LegStaySplitter(
            FakeZones.Always((options ?? _defaults).BoatTimeZone)
        ).Split(Vessels.Nasha, [.. gpsFixes], options ?? _defaults);

    private static LegStaySplit Split(
        SyntheticTrack track,
        SplitRules? options = null
    ) => Split(track.GpsFixes, options);

    private static IEnumerable<SegmentKind> Kinds(LegStaySplit split) =>
        split.Segments.Select(segment => segment.Kind);

    private static void AssertInvariants(LegStaySplit split)
    {
        Assert.Equal(
            split.GpsFixesRead,
            split.Invalid + split.Duplicates + split.Outliers + split.Accepted
        );
        // A Leg shares its boundary GPS fix with the Stay beside it: that
        // GPS fix is in two segments. A Stay that ends at the first GPS fix
        // after a sat-still gap does not contain it.
        int shared = Enumerable
            .Range(1, Math.Max(0, split.Segments.Count - 1))
            .Count(segmentIdx =>
                split.Segments[segmentIdx - 1].End
                    == split.Segments[segmentIdx].Start
                && split.Segments[segmentIdx - 1].EndPosition
                    == split.Segments[segmentIdx].StartPosition
            );
        Assert.Equal(
            split.Accepted,
            split.Segments.Sum(segment => segment.GpsFixes)
                - shared
                + split.DroppedLegGpsFixes
        );
        Assert.Equal(
            split.Segments.Count,
            split
                .Segments.Select(segment => segment.Id)
                .Distinct(StringComparer.Ordinal)
                .Count()
        );
        for (
            int segmentIdx = 0;
            segmentIdx < split.Segments.Count;
            segmentIdx++
        )
        {
            Segment segment = split.Segments[segmentIdx];
            Assert.True(segment.Start <= segment.End);
            if (segmentIdx > 0)
            {
                Segment previous = split.Segments[segmentIdx - 1];
                Assert.True(
                    previous.End < segment.Start
                        || (
                            previous.End == segment.Start
                            && previous.Kind != segment.Kind
                        ),
                    "segments overlap or are out of order"
                );
            }
        }
    }

    // Thirteen stays (each spends a midnight) and thirteen legs, the shape of
    // the 2025 trip.
    private static SyntheticTrack Trip(bool withSog = true)
    {
        SyntheticTrack track = new SyntheticTrack(withSog).Start();
        for (int pairIdx = 0; pairIdx < 13; pairIdx++)
        {
            track.Stay(1260).Sail(180);
        }

        return track;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ATripOfThirteenStaysAndThirteenLegsGivesExactlyThat(
        bool withSog
    )
    {
        LegStaySplit split = Split(Trip(withSog));

        Assert.Equal(13, split.Legs);
        Assert.Equal(13, split.Stays);
        Assert.Equal(0, split.DroppedLegs);
        Assert.Equal(0, split.Outliers);
        Assert.Equal(
            Enumerable
                .Range(0, 26)
                .Select(segmentIdx =>
                    segmentIdx % 2 == 0 ? SegmentKind.Stay : SegmentKind.Leg
                ),
            Kinds(split)
        );
        AssertInvariants(split);

        // 3 hours at 5 knots is 15 nm; the leg runs from the Stay's last
        // GPS fix to the next Stay's first (shared boundary GPS fixes).
        Assert.All(
            split.Segments.Where(segment => segment.Kind == SegmentKind.Leg),
            leg =>
            {
                Assert.InRange(leg.DistanceM / 1852, 13.5, 15.5);
                // The arrival step ends at the Stay's first GPS fix, which sits 20
                // m east of its anchor point: 0.04 degrees of course.
                Assert.True(
                    Math.Min(
                        leg.AvgCourseDegTrue!.Value,
                        360 - leg.AvgCourseDegTrue.Value
                    ) < 0.1
                );
                Assert.Equal(0, leg.GapCount);
            }
        );
        Assert.All(
            split.Segments.Where(segment => segment.Kind == SegmentKind.Stay),
            stay =>
            {
                Assert.NotNull(stay.Centre);
                Assert.InRange(stay.RadiusM!.Value, 0, 50);
                Assert.Null(stay.AvgCourseDegTrue);
                Assert.True(stay.End - stay.Start >= TimeSpan.FromHours(20));
            }
        );
    }

    [Fact]
    public void OnlyTheLastSegmentIsOpen()
    {
        LegStaySplit split = Split(Trip());

        Assert.True(split.Segments[^1].Open);
        Assert.All(split.Segments.Take(split.Segments.Count - 1), segment =>
            Assert.False(segment.Open)
        );
    }

    [Fact]
    public void ATripEndingAtAnchorLeavesTheOpenStayOpen()
    {
        LegStaySplit split = Split(
            new SyntheticTrack().Start().Stay(840).Sail(60).Stay(1320)
        );

        Assert.Equal(
            [SegmentKind.Stay, SegmentKind.Leg, SegmentKind.Stay],
            Kinds(split)
        );
        Assert.True(split.Segments[^1].Open);
        Assert.False(split.Segments[1].Open);
    }

    [Fact]
    public void AStopOfFourHoursWithNoMidnightIsAPauseInsideOneLeg()
    {
        LegStaySplit split = Split(
            new SyntheticTrack().Start().Sail(60).Stay(240).Sail(60)
        );

        Segment leg = Assert.Single(split.Segments);
        Assert.Equal(SegmentKind.Leg, leg.Kind);
        Assert.True(leg.StoppedSeconds >= TimeSpan.FromHours(3).TotalSeconds);
        AssertInvariants(split);
    }

    [Fact]
    public void AFortyMinuteStopSpanningMidnightIsAStay()
    {
        // Sail to 23:30, stopped GPS fixes 23:35 to 00:15 (40 minutes), sail
        // on.
        LegStaySplit split = Split(
            new SyntheticTrack().Start().Sail(690).Stay(45).Sail(60)
        );

        Assert.Equal(
            [SegmentKind.Leg, SegmentKind.Stay, SegmentKind.Leg],
            Kinds(split)
        );
        Assert.Equal(
            TimeSpan.FromMinutes(40),
            split.Segments[1].End - split.Segments[1].Start
        );
    }

    [Fact]
    public void AStopEndingExactlyAtMidnightSpentIt()
    {
        // Stopped GPS fixes 23:25 to 00:00: 35 minutes, the last one at the
        // stroke of midnight.
        LegStaySplit split = Split(
            new SyntheticTrack().Start().Sail(680).Stay(40).Sail(60)
        );

        Assert.Equal(
            [SegmentKind.Leg, SegmentKind.Stay, SegmentKind.Leg],
            Kinds(split)
        );
    }

    [Fact]
    public void AStopWhoseStoppedGpsFixesSpanExactlyTheMinimumTimeCountsAndOneGpsFixShortDoesNot()
    {
        // Seven GPS fixes five minutes apart (23:35 to 00:05) span exactly 30
        // minutes; six (23:35 to 00:00) span 25.
        LegStaySplit exact = Split(
            new SyntheticTrack().Start().Sail(690).Stay(35).Sail(60)
        );
        LegStaySplit short25 = Split(
            new SyntheticTrack().Start().Sail(690).Stay(30).Sail(60)
        );

        Assert.Equal(
            [SegmentKind.Leg, SegmentKind.Stay, SegmentKind.Leg],
            Kinds(exact)
        );
        Assert.Equal(
            TimeSpan.FromMinutes(30),
            exact.Segments[1].End - exact.Segments[1].Start
        );
        Assert.Equal([SegmentKind.Leg], Kinds(short25));
        AssertInvariants(short25);
    }

    [Theory]
    [InlineData("2030-03-09T04:30:00Z", "2030-03-09T05:30:00Z", true)]
    [InlineData("2030-03-09T05:01:00Z", "2030-03-09T06:30:00Z", false)]
    [InlineData("2030-03-11T03:50:00Z", "2030-03-11T04:10:00Z", true)]
    [InlineData("2030-03-11T04:01:00Z", "2030-03-11T05:30:00Z", false)]
    [InlineData("2030-03-10T05:30:00Z", "2030-03-11T04:30:00Z", true)]
    [InlineData("2030-11-03T04:30:00Z", "2030-11-04T04:30:00Z", false)]
    [InlineData("2030-11-03T04:30:00Z", "2030-11-04T05:00:00Z", true)]
    public void ALocalMidnightIsFoundAcrossDaylightSavingChanges(
        string start,
        string end,
        bool expected
    )
    {
        TimeZoneInfo zone = TimeZoneInfo.FindSystemTimeZoneById(
            "America/New_York"
        );

        Assert.Equal(
            expected,
            LegStaySplitter.SpansLocalMidnight(
                DateTimeOffset.Parse(start),
                DateTimeOffset.Parse(end),
                zone
            )
        );
    }

    [Fact]
    public void TheBoatTimeZoneDecidesWhichStopsSpendAMidnight()
    {
        // 12:00 UTC to 02:00 UTC next day is a night in UTC; in a zone nine
        // hours ahead local midnight is 15:00 UTC, also inside, but 18 hours
        // ahead it is 06:00 UTC, outside.
        SyntheticTrack track = new SyntheticTrack().Start().Stay(840).Sail(60);

        Assert.Equal(
            1,
            Split(track, new SplitRules(new SegmentOptions(), "UTC")).Stays
        );
        Assert.Equal(
            0,
            Split(
                track,
                new SplitRules(new SegmentOptions(), "Pacific/Kiritimati")
            ).Stays
        );
    }

    [Fact]
    public void AStayWanderingJustInsideTheDiameterCountsAndJustOutsideDoesNot()
    {
        Assert.Equal(
            1,
            Split(new SyntheticTrack().Start().Stay(840, wobbleM: 399)).Stays
        );
        Assert.Equal(
            0,
            Split(new SyntheticTrack().Start().Stay(840, wobbleM: 401)).Stays
        );
    }

    [Fact]
    public void ABoatSwingingOnItsChainStaysOneStayWhereARadiusFromTheFirstGpsFixWouldSplitIt()
    {
        // The boat sits 180 m either side of the anchor: 360 m apart, within
        // the 400 m diameter.
        SyntheticTrack track = new SyntheticTrack()
            .Start()
            .Stay(840, wobbleM: 360);

        LegStaySplit split = Split(track);

        Assert.Equal([SegmentKind.Stay], Kinds(split));
        Assert.InRange(split.Segments[0].RadiusM!.Value, 170, 190);
    }

    [Fact]
    public void ASingleMissingGpsFixMidLegDoesNotSplitIt()
    {
        SyntheticTrack track = new SyntheticTrack()
            .Start()
            .Stay(840)
            .Sail(120)
            .Stay(1320);
        track.GpsFixes.RemoveAt(1 + 168 + 10);

        LegStaySplit split = Split(track);

        Assert.Equal(
            [SegmentKind.Stay, SegmentKind.Leg, SegmentKind.Stay],
            Kinds(split)
        );
        Assert.Equal(0, split.Gaps);
    }

    [Fact]
    public void ABriefSpeedSpikeInAStayOrADipInALegSplitsNothing()
    {
        SyntheticTrack track = new SyntheticTrack()
            .Start()
            .Stay(840)
            .Sail(120)
            .Stay(1320);
        int spikeIdx = 12;
        track.GpsFixes[spikeIdx] = track.GpsFixes[spikeIdx] with
        {
            SogMps = 4 * 1852.0 / 3600,
        };
        int dipIdx = 1 + 168 + 12;
        track.GpsFixes[dipIdx] = track.GpsFixes[dipIdx] with
        {
            SogMps = 0.1 * 1852.0 / 3600,
        };

        LegStaySplit split = Split(track);

        Assert.Equal(
            [SegmentKind.Stay, SegmentKind.Leg, SegmentKind.Stay],
            Kinds(split)
        );
        AssertInvariants(split);
    }

    [Fact]
    public void AGpsFixThatJumpsFasterThanTheGateIsDroppedAndCounted()
    {
        SyntheticTrack track = new SyntheticTrack()
            .Start()
            .Stay(840)
            .Sail(120)
            .Stay(1320);
        int jumpIdx = 1 + 168 + 10;
        track.GpsFixes[jumpIdx] = track.GpsFixes[jumpIdx] with
        {
            Latitude = track.GpsFixes[jumpIdx].Latitude + 0.09,
        };

        LegStaySplit split = Split(track);

        Assert.Equal(1, split.Outliers);
        Assert.Equal(
            [SegmentKind.Stay, SegmentKind.Leg, SegmentKind.Stay],
            Kinds(split)
        );
        AssertInvariants(split);
    }

    [Fact]
    public void ASpeedJustUnderTheGateIsKeptAndJustOverIsDropped()
    {
        SplitRules gate = new(
            new SegmentOptions { MaxPlausibleSpeedKn = 20 },
            "UTC"
        );
        SyntheticTrack under = new SyntheticTrack()
            .Start()
            .Sail(10, knots: 19.5, stepMinutes: 5);
        SyntheticTrack over = new SyntheticTrack()
            .Start()
            .Sail(10, knots: 20.5, stepMinutes: 5);

        Assert.Equal(0, Split(under, gate).Outliers);
        Assert.Equal(2, Split(over, gate).Outliers);
    }

    [Fact]
    public void AnEighteenHourGapSpanningMidnightWithAShortMoveIsAnOvernightStay()
    {
        // 14:00 to 08:05 next day, 3 km apart: 0.09 kn across the gap, so the
        // boat sat still with the tracker off.
        LegStaySplit split = Split(
            new SyntheticTrack()
                .Start()
                .Stay(120)
                .Silence(TimeSpan.FromHours(18), moveNorthM: 3_000)
                .Stay(120)
        );

        Segment stay = Assert.Single(split.Segments);
        Assert.Equal(SegmentKind.Stay, stay.Kind);
        Assert.Equal(1, stay.GapCount);
        Assert.Equal(1, split.Gaps);
        Assert.Equal(
            TimeSpan.FromMinutes(18 * 60 + 5).TotalSeconds,
            stay.GapSeconds
        );
        Assert.Equal(1 + 24 + 24, stay.GpsFixes);
        Assert.Equal(stay.Start, SyntheticTrack.Origin);
    }

    [Fact]
    public void TheSameGapWithA300KmMoveIsALegThatWasNotTrackedForAWhile()
    {
        LegStaySplit split = Split(
            new SyntheticTrack()
                .Start()
                .Stay(120)
                .Silence(TimeSpan.FromHours(18), moveNorthM: 300_000)
                .Stay(120)
        );

        Segment leg = Assert.Single(split.Segments);
        Assert.Equal(SegmentKind.Leg, leg.Kind);
        Assert.Equal(1, leg.GapCount);
        Assert.Equal(1, split.Gaps);
        // Nothing is invented across the gap: its straight line is not
        // distance.
        Assert.True(leg.DistanceM < 10_000);
    }

    [Fact]
    public void AGapOfFiveHoursWithAShortMoveAndNoMidnightIsAPause()
    {
        // 13:00 to 18:00, 500 m apart.
        LegStaySplit split = Split(
            new SyntheticTrack()
                .Start()
                .Sail(60)
                .Silence(TimeSpan.FromHours(5), moveNorthM: 500)
                .Ping(TimeSpan.FromMinutes(1), sogKn: 4)
                .Sail(60)
        );

        Segment leg = Assert.Single(split.Segments);
        Assert.Equal((SegmentKind.Leg, 1), (leg.Kind, leg.GapCount));
        AssertInvariants(split);
    }

    [Fact]
    public void AGapWithTheBoatStillAcrossMidnightIsAStayEvenWithNoStoppedGpsFixes()
    {
        // The device was off at anchor: the GPS fix before the gap was
        // underway, the one after reports stopped, and the boat sat still for
        // 13 hours. (The GPS fix after a gap is tested on its own speed; a fast
        // one would start the Leg, see the tests below.)
        LegStaySplit split = Split(
            new SyntheticTrack()
                .Start()
                .Sail(60)
                .Silence(TimeSpan.FromHours(13))
                .Ping(TimeSpan.FromMinutes(1), sogKn: 0)
                .Sail(60)
        );

        Assert.Equal(
            [SegmentKind.Leg, SegmentKind.Stay, SegmentKind.Leg],
            Kinds(split)
        );
        Segment stay = split.Segments[1];
        Assert.Equal((2, 1), (stay.GpsFixes, stay.GapCount));
        Assert.True(stay.End - stay.Start > TimeSpan.FromHours(13));
        AssertInvariants(split);
    }

    // The GPS fix after a gap is tested on its own speed; the gap's average
    // only decides the one before it and the state going in.
    private static (List<GpsFix> GpsFixes, int PingIdx) StayGapThenPing(
        double? pingSogKn,
        bool withSog = true
    )
    {
        // A night at anchor from 12:00 (it spans midnight), 1 h 41 min of
        // silence with the boat 100 m off, then one GPS fix, then 60 minutes of
        // sailing.
        SyntheticTrack track = new SyntheticTrack(withSog)
            .Start()
            .Stay(840)
            .Silence(TimeSpan.FromMinutes(101), moveNorthM: 100);
        int pingIdx = track.GpsFixes.Count;
        track.Ping(TimeSpan.Zero, sogKn: pingSogKn).Sail(60);
        return (track.GpsFixes, pingIdx);
    }

    [Fact]
    public void AFastGpsFixAfterAGapStartsTheLegAtThatGpsFixAndTheStaysTimeRunsToIt()
    {
        (List<GpsFix> gpsFixes, int pingIdx) = StayGapThenPing(pingSogKn: 3.2);

        LegStaySplit split = Split(gpsFixes);

        Assert.Equal([SegmentKind.Stay, SegmentKind.Leg], Kinds(split));
        // The Stay's time runs to the first GPS fix after the sat-still gap;
        // that GPS fix is not a member.
        Assert.Equal(gpsFixes[pingIdx].Time, split.Segments[0].End);
        Assert.Equal(gpsFixes[pingIdx].Time, split.Segments[1].Start);
        Assert.Equal(pingIdx, split.Segments[0].GpsFixes);
        Assert.Equal(
            new GeoPoint(
                gpsFixes[pingIdx - 1].Latitude,
                gpsFixes[pingIdx - 1].Longitude
            ),
            split.Segments[0].EndPosition
        );
        AssertInvariants(split);
    }

    [Fact]
    public void AStoppedGpsFixAfterAnUntrackedPassageStartsTheStayAtThatGpsFix()
    {
        // Underway for an hour, 3 hours untracked 20 km on (1.2 kn across the
        // gap), then a GPS fix that reports stopped and a night at anchor.
        SyntheticTrack track = new SyntheticTrack()
            .Start()
            .Sail(60)
            .Silence(TimeSpan.FromHours(3), moveNorthM: 20_000);
        int pingIdx = track.GpsFixes.Count;
        track.Ping(TimeSpan.Zero, sogKn: 0).Stay(840);

        LegStaySplit split = Split(track.GpsFixes);

        Assert.Equal([SegmentKind.Leg, SegmentKind.Stay], Kinds(split));
        Assert.Equal(track.GpsFixes[pingIdx - 1].Time, split.Segments[0].End);
        Assert.Equal(track.GpsFixes[pingIdx].Time, split.Segments[1].Start);
        AssertInvariants(split);
    }

    [Fact]
    public void WithoutSpeedOverGroundTheGpsFixAfterAGapBehavesAsBefore()
    {
        // Derived speed across a gap is the gap's own average, so the GPS fix
        // after it is judged as the gap was: still, so it stays in the Stay.
        (List<GpsFix> gpsFixes, int pingIdx) = StayGapThenPing(
            pingSogKn: 3.2,
            withSog: false
        );

        LegStaySplit split = Split(gpsFixes);

        Assert.Equal([SegmentKind.Stay, SegmentKind.Leg], Kinds(split));
        Assert.Equal(gpsFixes[pingIdx].Time, split.Segments[0].End);
        Assert.Equal(pingIdx + 1, split.Segments[0].GpsFixes);
    }

    [Fact]
    public void AGapWithTheBoatStillOnBothSidesIsOneStay()
    {
        (List<GpsFix> gpsFixes, int pingIdx) = StayGapThenPing(pingSogKn: 0);

        LegStaySplit split = Split(gpsFixes);

        Assert.Equal([SegmentKind.Stay, SegmentKind.Leg], Kinds(split));
        Assert.Equal(
            (1, pingIdx + 1),
            (split.Segments[0].GapCount, split.Segments[0].GpsFixes)
        );
        Assert.Equal(gpsFixes[pingIdx].Time, split.Segments[0].End);
    }

    [Fact]
    public void AMovingGapKeepsTheLegWholeAndCountsTheGap()
    {
        LegStaySplit split = Split(
            new SyntheticTrack()
                .Start()
                .Sail(60)
                .Silence(TimeSpan.FromHours(3), moveNorthM: 20_000)
                .Stay(60)
        );

        Segment leg = Assert.Single(split.Segments);
        Assert.Equal((SegmentKind.Leg, 1), (leg.Kind, leg.GapCount));
        Assert.Equal(TimeSpan.FromMinutes(185).TotalSeconds, leg.GapSeconds);
    }

    [Fact]
    public void AGapExactlyTheGapHoursIsNotAGapAndOneSecondMoreIs()
    {
        LegStaySplit exact = Split(
            new SyntheticTrack().Start().Stay(240, stepMinutes: 60)
        );
        Assert.Equal(0, exact.Gaps);
        Assert.Equal(0, Assert.Single(exact.Segments).GapCount);

        SyntheticTrack over = new SyntheticTrack()
            .Start()
            .Stay(240, stepMinutes: 60);
        over.GpsFixes[^1] = over.GpsFixes[^1] with
        {
            Time = over.GpsFixes[^1].Time + TimeSpan.FromSeconds(1),
        };
        LegStaySplit split = Split(over);
        Assert.Equal(1, split.Gaps);
        Assert.Equal(1, Assert.Single(split.Segments).GapCount);
    }

    [Fact]
    public void GapHoursTakesFractions()
    {
        SplitRules options = new(new SegmentOptions { GapHours = 0.5 }, "UTC");

        Assert.Equal(TimeSpan.FromMinutes(30), options.Segments.Gap);
        Assert.True(
            Split(
                new SyntheticTrack().Start().Stay(120, stepMinutes: 31),
                options
            ).Gaps > 0
        );
        Assert.Equal(
            0,
            Split(
                new SyntheticTrack().Start().Stay(120, stepMinutes: 30),
                options
            ).Gaps
        );
    }

    [Fact]
    public void GpsFixesOutOfOrderOrDuplicatedGiveTheSameSegments()
    {
        SyntheticTrack track = new SyntheticTrack()
            .Start()
            .Stay(840)
            .Sail(120)
            .Stay(1320);
        LegStaySplit expected = Split(track);
        List<GpsFix> scrambled = track
            .GpsFixes.AsEnumerable()
            .Reverse()
            .ToList();
        scrambled.Add(track.GpsFixes[5]);
        scrambled.Add(track.GpsFixes[5] with { SourceGpsFixId = "other-id" });

        LegStaySplit split = Split(scrambled);

        Assert.Equal(expected.Segments, split.Segments);
        Assert.Equal(2, split.Duplicates);
    }

    [Fact]
    public void InvalidGpsFixesAreDroppedAndCounted()
    {
        SyntheticTrack track = new SyntheticTrack().Start().Stay(60);
        track.GpsFixes[3] = track.GpsFixes[3] with { Valid = false };

        LegStaySplit split = Split(track);

        Assert.Equal(1, split.Invalid);
        AssertInvariants(split);
    }

    [Fact]
    public void OneGpsFixOnlyAndNoGpsFixesGiveNoSegments()
    {
        LegStaySplit one = Split(new SyntheticTrack().Start());
        Assert.Empty(one.Segments);
        Assert.Equal(1, one.DroppedLegs);
        Assert.Equal(1, one.DroppedLegGpsFixes);
        AssertInvariants(one);

        LegStaySplit none = Split([]);
        Assert.Empty(none.Segments);
        Assert.Equal(0, none.GpsFixesRead);
    }

    [Fact]
    public void ALegOfFewerGpsFixesThanTheMinimumIsDroppedAndCounted()
    {
        SyntheticTrack track = new SyntheticTrack()
            .Start()
            .Stay(840)
            .Sail(25)
            .Stay(1320);

        LegStaySplit kept = Split(
            track,
            new SplitRules(new SegmentOptions { MinLegGpsFixes = 3 }, "UTC")
        );
        LegStaySplit dropped = Split(
            track,
            new SplitRules(new SegmentOptions { MinLegGpsFixes = 8 }, "UTC")
        );

        Assert.Equal(1, kept.Legs);
        Assert.Equal(0, dropped.Legs);
        Assert.True(dropped.DroppedLegs >= 1);
        AssertInvariants(dropped);
    }

    [Fact]
    public void ALoneMovedGpsFixBetweenTwoNightsJoinsTheNextStay()
    {
        LegStaySplit split = Split(
            new SyntheticTrack().Start().Stay(840).Sail(5).Stay(1320)
        );

        Assert.Equal([SegmentKind.Stay, SegmentKind.Stay], Kinds(split));
        AssertInvariants(split);
    }

    [Fact]
    public void TheSameGpsFixesGiveTheSameSegments()
    {
        SyntheticTrack track = Trip();
        LegStaySplit first = Split(track);
        LegStaySplit second = Split(track);

        Assert.Equal(first.Segments, second.Segments);
        Assert.Equal(
            first.Segments.Select(segment => segment.Id),
            second.Segments.Select(segment => segment.Id)
        );
    }

    [Fact]
    public void AStayStraddlingTheAntimeridianHasACentreNearIt()
    {
        LegStaySplit split = Split(
            new SyntheticTrack(longitude: 179.9999)
                .Start()
                .Stay(840, wobbleM: 30)
        );

        Segment stay = Assert.Single(split.Segments);
        Assert.InRange(Math.Abs(stay.Centre!.Longitude), 179.99, 180);
        Assert.InRange(stay.RadiusM!.Value, 0, 60);
    }

    [Fact]
    public void ALegAcrossTheAntimeridianHasASensibleLength()
    {
        LegStaySplit split = Split(
            new SyntheticTrack(longitude: 179.99).Start().Sail(60, east: true)
        );

        Segment leg = Assert.Single(split.Segments);
        Assert.InRange(leg.DistanceM, 7_000, 10_000);
        Assert.InRange(leg.AvgCourseDegTrue!.Value, 89, 91);
    }

    // The segments cover every accepted GPS fix exactly once and never overlap,
    // whatever the log looks like.
    [Fact]
    public void RandomLogsKeepTheCoverageAndOrderingInvariants()
    {
        for (int seed = 1; seed <= 60; seed++)
        {
            Random random = new(seed);
            SyntheticTrack track = new SyntheticTrack(
                withSog: random.Next(2) == 0
            ).Start();
            for (int stepIdx = 0; stepIdx < 20; stepIdx++)
            {
                switch (random.Next(4))
                {
                    case 0:
                        track.Stay(
                            random.Next(1, 24) * 5,
                            wobbleM: random.Next(0, 250)
                        );
                        break;
                    case 1:
                        track.Sail(
                            random.Next(1, 30) * 5,
                            knots: 1 + random.NextDouble() * 12
                        );
                        break;
                    case 2:
                        track.Silence(
                            TimeSpan.FromMinutes(random.Next(30, 1100)),
                            random.Next(2) * random.Next(0, 90_000)
                        );
                        // Each ping is its own few metres off, so no GPS fix
                        // shares a position with another and AssertInvariants
                        // can tell a shared boundary from a Stay's end time.
                        track.Ping(
                            TimeSpan.FromMinutes(5),
                            offNorthM: stepIdx + 1
                        );
                        break;
                    default:
                        track.Stay(random.Next(1, 200) * 5);
                        break;
                }
            }

            AssertInvariants(Split(track));
        }
    }
}
