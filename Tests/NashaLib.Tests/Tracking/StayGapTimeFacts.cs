/*
 * Module Name
 *
 *      StayGapTimeFacts.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-processing.md section 5.3
 *
 * Abstract
 *
 *      A Stay's time runs to the first GPS fix after a sat-still gap, and that
 *      GPS fix is not a member. Positions are synthetic; the zone is fixed to
 *      UTC by a fake lookup, and tracks start at 12:00 so a 17 h silence spans
 *      midnight.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public sealed class StayGapTimeFacts
{
    private static readonly SplitRules _rules = new(
        new SegmentOptions(),
        "UTC"
    );

    private static LegStaySplit Split(
        IReadOnlyList<GpsFix> gpsFixes,
        ISplitTrace? trace = null
    ) =>
        new LegStaySplitter(FakeZones.Always("UTC")).Split(
            new SplitRequest(Vessels.Nasha, gpsFixes, _rules) { Trace = trace }
        );

    private static IEnumerable<SegmentKind> Kinds(LegStaySplit split) =>
        split.Segments.Select(segment => segment.Kind);

    // `arrival` GPS fixes at anchor, a 17 h silence 1.1 km on, then a GPS fix
    // already under way at 5.5 kn and an hour of sailing.
    private static (List<GpsFix> GpsFixes, int PingIdx) ArriveSilentDepart(
        int stayMinutes
    )
    {
        SyntheticTrack track = new SyntheticTrack()
            .Start()
            .Stay(stayMinutes)
            .Silence(TimeSpan.FromHours(17), moveNorthM: 1_100);
        int pingIdx = track.GpsFixes.Count;
        return (
            track.Ping(TimeSpan.Zero, sogKn: 5.5).Sail(60).GpsFixes,
            pingIdx
        );
    }

    [Fact]
    public void OneArrivalGpsFixThenALongSilentNightIsAOneGpsFixStayThatEndsAtTheDepartureGpsFix()
    {
        (List<GpsFix> gpsFixes, int pingIdx) = ArriveSilentDepart(
            stayMinutes: 0
        );

        LegStaySplit split = Split(gpsFixes);

        Assert.Equal([SegmentKind.Stay, SegmentKind.Leg], Kinds(split));
        Segment stay = split.Segments[0];
        Assert.Equal(1, stay.GpsFixes);
        Assert.Equal(gpsFixes[0].Time, stay.Start);
        Assert.Equal(gpsFixes[pingIdx].Time, stay.End);
        Assert.Equal(
            new GeoPoint(gpsFixes[0].Latitude, gpsFixes[0].Longitude),
            stay.EndPosition
        );
        Assert.Equal(gpsFixes[pingIdx].Time, split.Segments[1].Start);
    }

    [Fact]
    public void SixStoppedGpsFixesThenASilentNightIsASixGpsFixStayThatEndsAtTheDepartureGpsFix()
    {
        // 25 minutes of stopped GPS fixes is under the minimum on its own; the
        // silent night makes the Stay.
        (List<GpsFix> gpsFixes, int pingIdx) = ArriveSilentDepart(
            stayMinutes: 25
        );

        LegStaySplit split = Split(gpsFixes);

        Assert.Equal([SegmentKind.Stay, SegmentKind.Leg], Kinds(split));
        Assert.Equal(6, split.Segments[0].GpsFixes);
        Assert.Equal(gpsFixes[pingIdx].Time, split.Segments[0].End);
        Assert.Equal(gpsFixes[pingIdx].Time, split.Segments[1].Start);
        Assert.Equal(gpsFixes.Count - pingIdx, split.Segments[1].GpsFixes);
    }

    [Fact]
    public void TheTraceShowsTheStayCandidateWithItsExtendedTimeAndTracingChangesNothing()
    {
        (List<GpsFix> gpsFixes, int pingIdx) = ArriveSilentDepart(
            stayMinutes: 25
        );
        SplitTraceLog log = new();

        LegStaySplit traced = Split(gpsFixes, log);

        Assert.Equal(Split(gpsFixes).Segments, traced.Segments);
        StayAttemptEvent attempt = log
            .Events.OfType<StayAttemptEvent>()
            .First(item => item.Verdict == StayVerdict.Stay);
        Assert.Equal(
            (gpsFixes[pingIdx].Time - gpsFixes[0].Time).TotalSeconds,
            attempt.DurationSeconds
        );
        Assert.Equal(
            traced.Segments[0].End,
            log.Events.OfType<SegmentBuiltEvent>()
                .First(item => item.Kind == SegmentKind.Stay)
                .End
        );
    }

    [Fact]
    public void ASatStillSilenceWithinOneLocalDayIsNoStay()
    {
        // 12:00 to 17:00, 500 m apart: the boat sat still but spent no
        // midnight.
        SyntheticTrack track = new SyntheticTrack()
            .Start()
            .Silence(TimeSpan.FromHours(5), moveNorthM: 500)
            .Ping(TimeSpan.Zero, sogKn: 5.5)
            .Sail(60);

        LegStaySplit split = Split(track.GpsFixes);

        Assert.Equal([SegmentKind.Leg], Kinds(split));
    }

    [Fact]
    public void AnUnderwayGapIsNotExtendedAndMakesNoStay()
    {
        // 17 h and 300 km is 9.5 kn across the gap: the boat was under way, not
        // at anchor.
        SyntheticTrack track = new SyntheticTrack()
            .Start()
            .Silence(TimeSpan.FromHours(17), moveNorthM: 300_000)
            .Ping(TimeSpan.Zero, sogKn: 5.5)
            .Sail(60);

        LegStaySplit split = Split(track.GpsFixes);

        Assert.Equal([SegmentKind.Leg], Kinds(split));
    }

    [Fact]
    public void ASlowGpsFixAfterASatStillGapIsAMemberAndTheStayEndsAtItsLastMember()
    {
        SyntheticTrack track = new SyntheticTrack()
            .Start()
            .Silence(TimeSpan.FromHours(17), moveNorthM: 1_100);
        int pingIdx = track.GpsFixes.Count;
        List<GpsFix> gpsFixes = track
            .Ping(TimeSpan.Zero, sogKn: 0)
            .Stay(10)
            .Sail(60)
            .GpsFixes;

        LegStaySplit split = Split(gpsFixes);

        Assert.Equal([SegmentKind.Stay, SegmentKind.Leg], Kinds(split));
        Assert.Equal(pingIdx + 3, split.Segments[0].GpsFixes);
        Assert.Equal(gpsFixes[pingIdx + 2].Time, split.Segments[0].End);
    }

    [Fact]
    public void AStopEndedByTheBoatMovingOffKeepsItsLastMemberTimeAsItsEnd()
    {
        List<GpsFix> gpsFixes = new SyntheticTrack()
            .Start()
            .Stay(840)
            .Sail(120)
            .GpsFixes;

        LegStaySplit split = Split(gpsFixes);

        Assert.Equal(gpsFixes[168].Time, split.Segments[0].End);
        Assert.Equal(169, split.Segments[0].GpsFixes);
    }

    [Fact]
    public void ADataEndWithAStoppedStretchKeepsTheLastMemberTimeAndStaysOpen()
    {
        List<GpsFix> gpsFixes = new SyntheticTrack().Start().Stay(840).GpsFixes;

        Segment stay = Assert.Single(Split(gpsFixes).Segments);

        Assert.Equal(gpsFixes[^1].Time, stay.End);
        Assert.True(stay.Open);
    }

    [Fact]
    public async Task AnIncrementalRunEqualsAFullReprocessWhateverTheCutAroundTheDepartureGpsFix()
    {
        (List<GpsFix> all, int pingIdx) = ArriveSilentDepart(stayMinutes: 25);
        PassageLogRig reference = new();
        await reference.WriteAsync(all);
        await reference.ReprocessAsync();
        List<Segment> expected = await reference.StoredAsync();
        Assert.Equal(
            all[pingIdx].Time,
            expected.First(segment => segment.Kind == SegmentKind.Stay).End
        );

        foreach (
            int cut in new[]
            {
                pingIdx - 1,
                pingIdx,
                pingIdx + 1,
                pingIdx + 4,
                pingIdx + 20,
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
}
