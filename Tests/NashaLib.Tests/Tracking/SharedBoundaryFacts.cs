/*
 * Module Name
 *
 *      SharedBoundaryFacts.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-processing.md section 5.3
 *
 * Abstract
 *
 *      A Leg shares its boundary GPS fix with the Stay beside it: it starts at
 *      the Stay's last GPS fix and ends at the next Stay's first, unless a gap
 *      lies between. Positions are synthetic; the zone is fixed to UTC by a
 *      fake lookup so midnights are where the tracks say.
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
using NashaLib.Common;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public sealed class SharedBoundaryFacts
{
    private static readonly SplitRules _rules = new(
        new SegmentOptions(),
        "UTC"
    );

    private static LegStaySplit Split(
        IReadOnlyList<GpsFix> gpsFixes,
        SplitRules? rules = null
    ) =>
        new LegStaySplitter(FakeZones.Always("UTC")).Split(
            Vessels.Nasha,
            gpsFixes,
            rules ?? _rules
        );

    private static double PathM(IEnumerable<GpsFix> gpsFixes)
    {
        List<GpsFix> list = [.. gpsFixes];
        return Enumerable
            .Range(1, list.Count - 1)
            .Sum(gpsFixIdx =>
                TrackSimplifier.DistanceMetres(
                    list[gpsFixIdx - 1],
                    list[gpsFixIdx]
                )
            );
    }

    private static List<GpsFix> Between(
        IReadOnlyList<GpsFix> gpsFixes,
        DateTimeOffset start,
        DateTimeOffset end
    ) =>
        [
            .. gpsFixes.Where(gpsFix =>
                gpsFix.Time >= start && gpsFix.Time <= end
            ),
        ];

    private static SyntheticTrack StayLegStay() =>
        new SyntheticTrack().Start().Stay(840).Sail(120).Stay(1320);

    [Fact]
    public void ALegAfterAStayStartsAtTheStaysLastGpsFixAndEndsAtTheNextStaysFirst()
    {
        SyntheticTrack track = StayLegStay();

        LegStaySplit split = Split(track.GpsFixes);

        Assert.Equal(
            [SegmentKind.Stay, SegmentKind.Leg, SegmentKind.Stay],
            split.Segments.Select(segment => segment.Kind)
        );
        (Segment before, Segment leg, Segment after) = (
            split.Segments[0],
            split.Segments[1],
            split.Segments[2]
        );
        Assert.Equal(before.End, leg.Start);
        Assert.Equal(after.Start, leg.End);
        Assert.Equal(before.EndPosition, leg.StartPosition);
        Assert.Equal(after.StartPosition, leg.EndPosition);
        List<GpsFix> inLeg = Between(track.GpsFixes, leg.Start, leg.End);
        Assert.Equal(inLeg.Count, leg.GpsFixes);
        Assert.Equal(PathM(inLeg), leg.DistanceM, 3);
        Assert.Equal(
            track.GpsFixes.Count + 2,
            split.Segments.Sum(segment => segment.GpsFixes)
        );
    }

    [Fact]
    public void TheBoundaryStepsAreMovementAndTheLegHasNoStoppedTime()
    {
        LegStaySplit split = Split(StayLegStay().GpsFixes);

        Segment leg = split.Segments[1];
        Assert.Equal((leg.End - leg.Start).TotalSeconds, leg.MovingSeconds, 3);
        Assert.Equal(0, leg.StoppedSeconds);
        Assert.Equal(
            leg.DistanceM / (leg.End - leg.Start).TotalSeconds,
            leg.AvgSogMps!.Value,
            6
        );
    }

    [Fact]
    public void TheStaysAreExactlyWhatTheyWereWithoutTheLeg()
    {
        SyntheticTrack track = StayLegStay();
        Segment alone = Assert.Single(
            Split(track.GpsFixes.Take(169).ToList()).Segments
        );

        LegStaySplit split = Split(track.GpsFixes);

        Assert.Equal(alone with { Open = false }, split.Segments[0]);
        Assert.Equal(169, split.Segments[0].GpsFixes);
        Assert.Equal(
            track.GpsFixes.Count - 169 - split.Segments[2].GpsFixes + 2,
            split.Segments[1].GpsFixes
        );
    }

    [Fact]
    public void TheMilesGrowByExactlyTheTwoBoundarySteps()
    {
        SyntheticTrack track = StayLegStay();
        LegStaySplit split = Split(track.GpsFixes);
        (Segment before, Segment leg, Segment after) = (
            split.Segments[0],
            split.Segments[1],
            split.Segments[2]
        );
        List<GpsFix> own =
        [
            .. track.GpsFixes.Where(gpsFix =>
                gpsFix.Time > before.End && gpsFix.Time < after.Start
            ),
        ];
        GpsFix last = track.GpsFixes.Single(gpsFix =>
            gpsFix.Time == before.End
        );
        GpsFix first = track.GpsFixes.Single(gpsFix =>
            gpsFix.Time == after.Start
        );

        double departure = TrackSimplifier.DistanceMetres(last, own[0]);
        double arrival = TrackSimplifier.DistanceMetres(own[^1], first);

        Assert.True(departure > 0 && arrival > 0);
        Assert.Equal(PathM(own) + departure + arrival, leg.DistanceM, 3);
    }

    [Fact]
    public void AGapLongerThanTheGapSettingWithTheBoatStillSharesNothing()
    {
        // A night, 1 h 41 min of silence 100 m off, a fast GPS fix, then
        // sailing: the Leg starts at the fast GPS fix.
        SyntheticTrack track = new SyntheticTrack()
            .Start()
            .Stay(840)
            .Silence(TimeSpan.FromMinutes(101), moveNorthM: 100);
        int pingIdx = track.GpsFixes.Count;
        track.Ping(TimeSpan.Zero, sogKn: 3.2).Sail(60);

        LegStaySplit split = Split(track.GpsFixes);

        Assert.Equal(
            [SegmentKind.Stay, SegmentKind.Leg],
            split.Segments.Select(segment => segment.Kind)
        );
        Assert.Equal(track.GpsFixes[pingIdx].Time, split.Segments[1].Start);
        Assert.Equal(pingIdx, split.Segments[0].GpsFixes);
        Assert.NotEqual(
            split.Segments[0].EndPosition,
            split.Segments[1].StartPosition
        );
        Assert.Equal(
            track.GpsFixes.Count,
            split.Segments.Sum(segment => segment.GpsFixes)
        );
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void AGapExactlyTheGapSettingStillSharesAndOneSecondMoreDoesNot(
        int extraSeconds,
        bool shares
    )
    {
        // A night at anchor, then a fast GPS fix 60 minutes (the 1 h setting)
        // and extraSeconds after the last still one, then sailing.
        SyntheticTrack track = new SyntheticTrack().Start().Stay(840);
        int pingIdx = track.GpsFixes.Count;
        track
            .Ping(
                TimeSpan.FromMinutes(60) + TimeSpan.FromSeconds(extraSeconds),
                sogKn: 3.2
            )
            .Sail(60);

        LegStaySplit split = Split(track.GpsFixes);

        Assert.Equal(
            [SegmentKind.Stay, SegmentKind.Leg],
            split.Segments.Select(segment => segment.Kind)
        );
        Assert.Equal(
            shares ? split.Segments[0].End : track.GpsFixes[pingIdx].Time,
            split.Segments[1].Start
        );
        Assert.Equal(
            track.GpsFixes.Count - pingIdx + (shares ? 1 : 0),
            split.Segments[1].GpsFixes
        );
    }

    [Fact]
    public void AGapWithTheBoatUnderWayStartsTheLegAtTheGpsFixBeforeTheGapAndNoGpsFixIsInASegmentTwice()
    {
        // The Stay ends at its last still GPS fix; the GPS fix before the gap
        // is relabelled moving, so the Leg's own GPS fixes start there and it
        // shares the Stay's last one.
        SyntheticTrack track = new SyntheticTrack()
            .Start()
            .Stay(840)
            .Silence(TimeSpan.FromHours(2), moveNorthM: 20_000);
        int beforeGapIdx = track.GpsFixes.Count - 1;
        track.Sail(60);

        LegStaySplit split = Split(track.GpsFixes);

        Assert.Equal(
            [SegmentKind.Stay, SegmentKind.Leg],
            split.Segments.Select(segment => segment.Kind)
        );
        (Segment stay, Segment leg) = (split.Segments[0], split.Segments[1]);
        Assert.Equal(1, leg.GapCount);
        Assert.Equal(track.GpsFixes[beforeGapIdx - 1].Time, stay.End);
        Assert.Equal(stay.End, leg.Start);
        foreach (Segment segment in split.Segments)
        {
            List<GpsFix> inside = Between(
                track.GpsFixes,
                segment.Start,
                segment.End
            );
            Assert.Equal(inside.Count, segment.GpsFixes);
            Assert.Equal(
                inside.Count,
                inside.Select(gpsFix => gpsFix.Time).Distinct().Count()
            );
        }

        Assert.Equal(
            track.GpsFixes.Count + 1,
            split.Segments.Sum(segment => segment.GpsFixes)
        );
    }

    [Fact]
    public void ALegBelowTheMinimumIsJudgedOnItsOwnGpsFixesAndItsNeighboursShareNothing()
    {
        SyntheticTrack track = new SyntheticTrack()
            .Start()
            .Stay(840)
            .Sail(25)
            .Stay(1320);
        LegStaySplit loose = Split(
            track.GpsFixes,
            new SplitRules(new SegmentOptions { MinLegGpsFixes = 2 }, "UTC")
        );
        Segment leg = Assert.Single(loose.Segments, segment =>
            segment.Kind == SegmentKind.Leg
        );
        int own = leg.GpsFixes - 2;

        LegStaySplit atMinimum = Split(
            track.GpsFixes,
            new SplitRules(new SegmentOptions { MinLegGpsFixes = own }, "UTC")
        );
        LegStaySplit belowMinimum = Split(
            track.GpsFixes,
            new SplitRules(
                new SegmentOptions { MinLegGpsFixes = own + 1 },
                "UTC"
            )
        );

        Assert.Equal(1, atMinimum.Legs);
        Assert.Equal(0, belowMinimum.Legs);
        Assert.Equal(
            (1, own),
            (belowMinimum.DroppedLegs, belowMinimum.DroppedLegGpsFixes)
        );
        Assert.Equal(
            [SegmentKind.Stay, SegmentKind.Stay],
            belowMinimum.Segments.Select(segment => segment.Kind)
        );
        Assert.True(
            belowMinimum.Segments[0].End < belowMinimum.Segments[1].Start
        );
        Assert.Equal(
            track.GpsFixes.Count - own,
            belowMinimum.Segments.Sum(segment => segment.GpsFixes)
        );
    }

    [Fact]
    public void TheFirstLegOfTheDataAndALegAfterADroppedLegHaveNothingToShare()
    {
        SyntheticTrack track = new SyntheticTrack()
            .Start()
            .Sail(120)
            .Stay(1320);

        LegStaySplit split = Split(track.GpsFixes);

        Segment leg = split.Segments[0];
        Assert.Equal(SegmentKind.Leg, leg.Kind);
        Assert.Equal(track.GpsFixes[0].Time, leg.Start);
        Assert.Equal(split.Segments[1].Start, leg.End);
    }

    [Fact]
    public async Task AnIncrementalRunEqualsAFullReprocessWhateverTheCutAroundTheStayToLegBoundary()
    {
        List<GpsFix> all = StayLegStay().GpsFixes;
        LegStaySplit whole = Split(all);
        DateTimeOffset stayLast = whole.Segments[0].End;
        DateTimeOffset stayFirst = whole.Segments[2].Start;
        PassageLogRig reference = new();
        await reference.WriteAsync(all);
        await reference.ReprocessAsync();
        List<Segment> expected = await reference.StoredAsync();
        int lastIdx = all.FindIndex(gpsFix => gpsFix.Time == stayLast);
        int firstIdx = all.FindIndex(gpsFix => gpsFix.Time == stayFirst);

        // Cuts before, at and after the Stay's last GPS fix and the next Stay's
        // first, and in the middle of the Leg.
        foreach (
            int cut in new[]
            {
                lastIdx - 1,
                lastIdx,
                lastIdx + 1,
                lastIdx + 2,
                lastIdx + 3,
                lastIdx + 10,
                firstIdx - 1,
                firstIdx,
                firstIdx + 1,
                firstIdx + 2,
                firstIdx + 30,
            }
        )
        {
            PassageLogRig live = new();
            await live.WriteAsync(all.Take(cut));
            await live.ProcessAsync();
            await live.WriteAsync(all.Skip(cut));
            await live.ProcessAsync();

            Assert.Equal(expected, await live.StoredAsync());
        }
    }

    [Fact]
    public async Task AnOpenLegResumedFromItsCheckpointEndsAtTheNextStaysFirstGpsFixWhateverTheCut()
    {
        List<GpsFix> all = new SyntheticTrack()
            .Start()
            .Stay(840)
            .Sail(60 * 24 * 3, 5, 10)
            .Stay(900, 10)
            .GpsFixes;
        LegStaySplit whole = Split(all);
        DateTimeOffset stayFirst = whole.Segments[^1].Start;
        PassageLogRig reference = new();
        await reference.WriteAsync(all);
        await reference.ReprocessAsync();
        List<Segment> expected = await reference.StoredAsync();
        int firstIdx = all.FindIndex(gpsFix => gpsFix.Time == stayFirst);

        for (int cut = firstIdx - 8; cut <= firstIdx + 3; cut++)
        {
            PassageLogRig live = new();
            await live.WriteAsync(all.Take(cut));
            await live.ProcessAsync();
            await live.WriteAsync(all.Skip(cut));
            await live.ProcessAsync();

            Assert.Equal(expected, await live.StoredAsync());
        }
    }

    [Fact]
    public async Task AnOwnerHiddenLegStaysHiddenAfterAReprocessThatMovesItsStartAndNoStayIsHidden()
    {
        List<GpsFix> all = StayLegStay().GpsFixes;
        PassageLogRig rig = new();
        await rig.WriteAsync(all);
        await rig.ReprocessAsync();
        List<Segment> current = await rig.StoredAsync();
        (Segment stay, Segment leg) = (current[0], current[1]);

        // As stored before the rule: the Leg started one GPS fix after the
        // Stay's last, under another id, and the Owner had hidden it.
        Segment old = leg with
        {
            Start = stay.End.AddMinutes(5),
            PublicVisible = false,
        };
        await rig.Inner.DeleteAsync(
            Vessels.Nasha,
            [stay.Id, leg.Id, current[2].Id],
            CancellationToken.None
        );
        await rig.Inner.UpsertAsync(
            Vessels.Nasha,
            [stay, old, current[2]],
            CancellationToken.None
        );
        Assert.NotEqual(old.Id, leg.Id);

        SegmentsRun run = await rig.ReprocessAsync();

        List<Segment> reprocessed = await rig.StoredAsync();
        Assert.Equal(
            leg.Id,
            Assert
                .Single(reprocessed, segment => segment.Kind == SegmentKind.Leg)
                .Id
        );
        Assert.All(
            reprocessed.Where(segment => segment.Kind == SegmentKind.Leg),
            segment => Assert.False(segment.PublicVisible)
        );
        Assert.All(
            reprocessed.Where(segment => segment.Kind == SegmentKind.Stay),
            segment => Assert.True(segment.PublicVisible)
        );
        Assert.Equal(1, run.HiddenByOverlap);
    }

    [Fact]
    public void TheTraceSeesTheSharedGpsFixesAsOverlappingIndexes()
    {
        List<GpsFix> all = StayLegStay().GpsFixes;
        SplitTraceLog log = new();

        LegStaySplit split = new LegStaySplitter(FakeZones.Always("UTC")).Split(
            new SplitRequest(Vessels.Nasha, all, _rules) { Trace = log }
        );

        List<SegmentBuiltEvent> built =
        [
            .. log.Events.OfType<SegmentBuiltEvent>(),
        ];
        Assert.Equal(split.Segments.Count, built.Count);
        Assert.Equal(built[0].LastIdx, built[1].FirstIdx);
        Assert.Equal(built[1].LastIdx, built[2].FirstIdx);
        Assert.Equal(
            split.Segments,
            new LegStaySplitter(FakeZones.Always("UTC"))
                .Split(Vessels.Nasha, all, _rules)
                .Segments
        );
    }
}
