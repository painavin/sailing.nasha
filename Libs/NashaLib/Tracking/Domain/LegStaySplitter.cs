/*
 * Module Name
 *
 *      LegStaySplitter.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-processing.md section 5.3
 *      docs/architecture/tracking/gps-fix-privacy.md section 5
 *
 * Abstract
 *
 *      Cuts a vessel's GPS fixes into Legs and Stays. Clean
 *      (PositionLogCleaner), cut at gaps, label moving or stopped with
 *      hysteresis, then find Stays in the stopped stretches with the stay-point
 *      method of Li et al. (2008): a run of GPS fixes within a radius of its
 *      first GPS fix for a minimum time. Everything between Stays is a Leg.
 *      Pure: no I/O, no clock. Distances are haversine on a sphere of
 *      6,371,008.8 m (within about 0.5% of the ellipsoid).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;

namespace NashaLib.Tracking;

// Counts are what the processor reports; GPS fixes read = Invalid + Duplicates
// + Outliers + Accepted. Accepted GPS fixes are in at least one segment except
// DroppedLegGpsFixes (a Leg of fewer than 2 GPS fixes is not a segment); a Leg
// shares its boundary GPS fix with the Stay beside it.
public sealed record LegStaySplit(
    IReadOnlyList<Segment> Segments,
    int GpsFixesRead,
    int Invalid,
    int Duplicates,
    int Outliers,
    int Accepted,
    int Gaps,
    int DroppedLegs,
    int DroppedLegGpsFixes
)
{
    // The checkpoint asked to resume from does not match the GPS fixes: nothing
    // was split, the caller starts the Leg again from its start.
    public bool ResumeRejected { get; init; }

    public int Legs =>
        Segments.Count(segment => segment.Kind == SegmentKind.Leg);

    public int Stays =>
        Segments.Count(segment => segment.Kind == SegmentKind.Stay);
}

// RestartAt: GPS fixes before it are context only (the cleaner and the speed of
// its first GPS fix look one back); only segments starting at or after it are
// built.
public sealed class SplitRequest(
    string vesselId,
    IReadOnlyList<GpsFix> gpsFixes,
    SplitRules rules
)
{
    public string VesselId { get; } =
        vesselId ?? throw new ArgumentNullException(nameof(vesselId));

    public IReadOnlyList<GpsFix> GpsFixes { get; } =
        gpsFixes ?? throw new ArgumentNullException(nameof(gpsFixes));

    public SplitRules Rules { get; } =
        rules ?? throw new ArgumentNullException(nameof(rules));

    public DateTimeOffset? RestartAt { get; init; }

    // The stored open Leg to carry on, with its checkpoint: GpsFixes then start
    // with the checkpoint's own GPS fix and only the ones after it are new.
    public Segment? Resume { get; init; }

    // Times of GPS fixes where the Owner ended a Leg by hand: the GPS fix is
    // where a Stay starts (Segment.OwnerEndAt; no stay-minutes or midnight
    // test), and the Leg before it ends there.
    public IReadOnlyList<DateTimeOffset> OwnerCuts { get; init; } = [];

    // A developer's observer; null in production. It only watches: Split
    // returns the same segments with or without it.
    public ISplitTrace? Trace { get; init; }
}

public interface ILegStaySplitter
{
    LegStaySplit Split(SplitRequest request);

    LegStaySplit Split(
        string vesselId,
        IReadOnlyList<GpsFix> gpsFixes,
        SplitRules rules
    ) => Split(new SplitRequest(vesselId, gpsFixes, rules));
}

public sealed class LegStaySplitter(IPositionZones zones) : ILegStaySplitter
{
    public LegStaySplitter()
        : this(GeoPositionZones.Instance) { }

    public LegStaySplit Split(
        string vesselId,
        IReadOnlyList<GpsFix> gpsFixes,
        SplitRules rules
    ) => Split(new SplitRequest(vesselId, gpsFixes, rules));

    public LegStaySplit Split(SplitRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        string vesselId = request.VesselId;
        IReadOnlyList<GpsFix> gpsFixes = request.GpsFixes;
        SplitRules rules = request.Rules;
        SegmentOptions options = rules.Segments;

        CleanedGpsFixes cleaned = PositionLogCleaner.Clean(
            gpsFixes,
            options,
            request.Trace
        );
        IReadOnlyList<GpsFix> accepted = cleaned.Accepted;
        double[] speeds = SpeedsOf(accepted);
        List<(Segment Segment, int EndIdx)> built = new();
        Drops drops = new();
        int gaps = 0;
        int firstIdx = 0;
        ResumeInfo? resume = null;
        if (request.Resume is { Checkpoint: { } checkpoint } resumeLeg)
        {
            // The checkpoint's own GPS fix must be the first accepted one;
            // otherwise it is not trusted.
            if (
                accepted.Count == 0
                || accepted[0].Time != checkpoint.Time
                || accepted[0].Latitude != checkpoint.Latitude
                || accepted[0].Longitude != checkpoint.Longitude
            )
            {
                return new LegStaySplit([], gpsFixes.Count, 0, 0, 0, 0, 0, 0, 0)
                {
                    ResumeRejected = true,
                };
            }

            resume = new ResumeInfo(resumeLeg, checkpoint);
            firstIdx = 1;
        }
        else
        {
            while (
                request.RestartAt is { } restartAt
                && firstIdx < accepted.Count
                && accepted[firstIdx].Time < restartAt
            )
            {
                firstIdx++;
            }
        }

        for (
            int gpsFixIdx = Math.Max(1, firstIdx);
            gpsFixIdx < accepted.Count;
            gpsFixIdx++
        )
        {
            if (
                accepted[gpsFixIdx].Time - accepted[gpsFixIdx - 1].Time
                > options.Gap
            )
            {
                gaps++;
            }
        }

        ZoneSource zoneSource = new(zones, rules.BoatTimeZone);
        RunContext context = new(options, zoneSource, resume, built, drops)
        {
            Trace = request.Trace,
            OwnerCutMs = request
                .OwnerCuts.Select(cut => cut.ToUnixTimeMilliseconds())
                .ToHashSet(),
        };
        SplitRun(vesselId, accepted, speeds, firstIdx, accepted.Count, context);

        // The resumed Leg ends at its checkpoint when the next GPS fixes start
        // a Stay, or when there are none: it is then built from the checkpoint
        // alone.
        if (
            resume is not null
            && (built.Count == 0 || built[0].Segment.Start != resume.Leg.Start)
        )
        {
            if (resume.Checkpoint.GpsFixes >= options.MinLegGpsFixes)
            {
                // The Stay that starts right after the checkpoint GPS fix
                // shares its first GPS fix with the Leg, as a Reprocess does.
                bool shareEnd =
                    built.Count > 0
                    && built[0].Segment.Kind == SegmentKind.Stay
                    && WithinGap(accepted, options, 0, 1);
                int closedTo = shareEnd ? 2 : 1;
                Segment closed = Measure(
                    vesselId,
                    SegmentKind.Leg,
                    accepted,
                    speeds,
                    new bool[accepted.Count],
                    1,
                    closedTo,
                    options,
                    zoneSource,
                    new MeasureExtras { Resume = resume, SharedEnd = shareEnd }
                );
                built.Insert(0, (closed, closedTo - 1));
                EmitBuilt(request.Trace, closed, 0, closedTo - 1);
            }
            else
            {
                // A Leg too short to be one is dropped here as well, so a
                // Reprocess and a run agree.
                drops.Legs++;
                drops.GpsFixes += resume.Checkpoint.GpsFixes;
                request.Trace?.Emit(
                    new LegDroppedEvent(
                        0,
                        0,
                        resume.Checkpoint.GpsFixes,
                        options.MinLegGpsFixes
                    )
                );
            }
        }

        List<Segment> segments = built.Select(item => item.Segment).ToList();
        if (built.Count > 0 && built[^1].EndIdx == accepted.Count - 1)
        {
            segments[^1] = segments[^1] with { Open = true };
        }

        return new LegStaySplit(
            segments,
            gpsFixes.Count,
            cleaned.Invalid,
            cleaned.Duplicates,
            cleaned.Outliers,
            accepted.Count,
            gaps,
            drops.Legs,
            drops.GpsFixes
        );
    }

    private static void SplitRun(
        string vesselId,
        IReadOnlyList<GpsFix> gpsFixes,
        double[] speeds,
        int from,
        int to,
        RunContext context
    )
    {
        SegmentOptions options = context.Options;
        ZoneSource zones = context.Zones;
        List<(Segment Segment, int EndIdx)> built = context.Built;
        Drops drops = context.Drops;
        bool[] moving = LabelMotion(gpsFixes, speeds, from, to, context);

        // An Owner's cut GPS fix starts a Stay, so it is stopped whatever its
        // speed was.
        for (int cutIdx = from; cutIdx < to; cutIdx++)
        {
            if (context.IsCut(gpsFixes[cutIdx]))
            {
                moving[cutIdx] = false;
            }
        }

        // -1 is "leg" (moving, or stopped for too short a time to be a Stay); 0
        // and up are Stay numbers.
        int[] group = new int[gpsFixes.Count];
        Array.Fill(group, -1, from, to - from);
        int stayNumber = 0;
        int stopIdx = from;
        while (stopIdx < to)
        {
            if (moving[stopIdx])
            {
                stopIdx++;
                continue;
            }

            int stopEnd = stopIdx;
            while (stopEnd < to && !moving[stopEnd])
            {
                stopEnd++;
            }

            context.Trace?.Emit(new StopRunEvent(stopIdx, stopEnd - 1));
            stayNumber = MarkStays(
                gpsFixes,
                group,
                stopIdx,
                stopEnd,
                stayNumber,
                context
            );
            stopIdx = stopEnd;
        }

        int startIdx = from;
        while (startIdx < to)
        {
            int endIdx = startIdx + 1;
            while (endIdx < to && group[endIdx] == group[startIdx])
            {
                endIdx++;
            }

            if (group[startIdx] >= 0)
            {
                bool byOwner = context.CutStays.Contains(group[startIdx]);
                // A stay that runs to the end of its stopped stretch ends at
                // the first GPS fix after a sat-still gap (the "leaving time").
                DateTimeOffset? leaveTime =
                    endIdx < to
                        ? LeaveTime(gpsFixes, options, endIdx - 1)
                        : null;
                Segment stay = Measure(
                    vesselId,
                    SegmentKind.Stay,
                    gpsFixes,
                    speeds,
                    moving,
                    startIdx,
                    endIdx,
                    options,
                    zones,
                    new MeasureExtras { EndTime = leaveTime }
                );

                // The Owner's Stay is Laid up, hidden until the Owner shows it.
                if (byOwner)
                {
                    stay = stay with
                    {
                        StayKind = StayKind.LaidUp,
                        StayKindSource = ValueSource.Owner,
                        PublicVisible = false,
                    };
                }

                built.Add((stay, endIdx - 1));
                EmitBuilt(context.Trace, stay, startIdx, endIdx - 1);
            }
            else if (
                endIdx - startIdx >= options.MinLegGpsFixes
                || (context.Resume is not null && startIdx == from)
            )
            {
                // The minimum was judged on the Leg's own GPS fixes; it then
                // reaches back to the Stay's last and on to the next Stay's
                // first when no gap lies between.
                bool shareStart =
                    startIdx > from
                    && WithinGap(gpsFixes, options, startIdx - 1, startIdx);
                bool shareEnd =
                    endIdx < to
                    && WithinGap(gpsFixes, options, endIdx - 1, endIdx);
                int legFrom = shareStart ? startIdx - 1 : startIdx;
                int legTo = shareEnd ? endIdx + 1 : endIdx;

                // A Leg that runs to the end of the data keeps a checkpoint at
                // a moving GPS fix at least MovingSpan behind the last one (an
                // optimisation, not an exactness guarantee).
                MeasureExtras extras = new()
                {
                    Resume = startIdx == from ? context.Resume : null,
                    SnapshotAt =
                        endIdx == to
                            ? SettledIndex(
                                gpsFixes,
                                moving,
                                startIdx,
                                endIdx,
                                options
                            )
                            : -1,
                    SharedStart = shareStart,
                    SharedEnd = shareEnd,
                };
                Segment leg = Measure(
                    vesselId,
                    SegmentKind.Leg,
                    gpsFixes,
                    speeds,
                    moving,
                    legFrom,
                    legTo,
                    options,
                    zones,
                    extras
                );
                if (endIdx < to && context.CutStays.Contains(group[endIdx]))
                {
                    leg = leg with
                    {
                        OwnerEndAt = gpsFixes[endIdx].Time.ToUniversalTime(),
                    };
                }

                SegmentCheckpoint? checkpoint = extras.Snapshot
                    ?? (endIdx == to ? extras.Resume?.Checkpoint : null);
                built.Add(
                    (
                        checkpoint is null
                            ? leg
                            : leg with
                            {
                                Checkpoint = checkpoint,
                            },
                        legTo - 1
                    )
                );
                EmitBuilt(context.Trace, leg, legFrom, legTo - 1);
                if (extras.Snapshot is { } snapshot)
                {
                    context.Trace?.Emit(
                        new CheckpointEvent(
                            extras.SnapshotAt,
                            snapshot.GpsFixes
                        )
                    );
                }
            }
            else
            {
                drops.Legs++;
                drops.GpsFixes += endIdx - startIdx;
                context.Trace?.Emit(
                    new LegDroppedEvent(
                        startIdx,
                        endIdx - 1,
                        endIdx - startIdx,
                        options.MinLegGpsFixes
                    )
                );
            }

            startIdx = endIdx;
        }
    }

    // A boundary GPS fix is shared only across an unbroken stretch: the two
    // GPS fixes either side of it are not more than Gap apart.
    private static bool WithinGap(
        IReadOnlyList<GpsFix> gpsFixes,
        SegmentOptions options,
        int earlierIdx,
        int laterIdx
    ) => gpsFixes[laterIdx].Time - gpsFixes[earlierIdx].Time <= options.Gap;

    // The time of the GPS fix after a sat-still gap that follows the GPS fix at
    // lastIdx (a gap slower than MovingSpeedKn, as LabelMotion judges it); null
    // when there is none.
    private static DateTimeOffset? LeaveTime(
        IReadOnlyList<GpsFix> gpsFixes,
        SegmentOptions options,
        int lastIdx
    )
    {
        if (lastIdx + 1 >= gpsFixes.Count)
        {
            return null;
        }

        GpsFix before = gpsFixes[lastIdx];
        GpsFix after = gpsFixes[lastIdx + 1];
        double gapSpeedMps =
            TrackSimplifier.DistanceMetres(before, after)
            / (after.Time - before.Time).TotalSeconds;
        bool satStill =
            after.Time - before.Time > options.Gap
            && gapSpeedMps
                <= options.MovingSpeedKn
                    * PositionLogCleaner.MetresPerSecondPerKnot;
        return satStill ? after.Time.ToUniversalTime() : null;
    }

    // The latest moving GPS fix of the Leg run [from, to) that is older than
    // the last by MovingSpan; -1 if none.
    private static int SettledIndex(
        IReadOnlyList<GpsFix> gpsFixes,
        bool[] moving,
        int from,
        int to,
        SegmentOptions options
    )
    {
        DateTimeOffset latest = gpsFixes[to - 1].Time - options.MovingSpan;
        for (int gpsFixIdx = to - 2; gpsFixIdx >= from; gpsFixIdx--)
        {
            if (moving[gpsFixIdx] && gpsFixes[gpsFixIdx].Time <= latest)
            {
                return gpsFixIdx;
            }
        }

        return -1;
    }

    // Speed over ground from the GPS fix when it has one, else from the
    // distance over time to the GPS fix before (the first uses the one after).
    private static double[] SpeedsOf(IReadOnlyList<GpsFix> gpsFixes)
    {
        double[] speeds = new double[gpsFixes.Count];
        for (int gpsFixIdx = 0; gpsFixIdx < gpsFixes.Count; gpsFixIdx++)
        {
            if (gpsFixes[gpsFixIdx].SogMps is { } sog)
            {
                speeds[gpsFixIdx] = sog;
            }
            else if (gpsFixes.Count > 1)
            {
                (GpsFix? earlier, GpsFix? later) =
                    gpsFixIdx > 0
                        ? (gpsFixes[gpsFixIdx - 1], gpsFixes[gpsFixIdx])
                        : (gpsFixes[0], gpsFixes[1]);
                speeds[gpsFixIdx] =
                    TrackSimplifier.DistanceMetres(earlier, later)
                    / (later.Time - earlier.Time).TotalSeconds;
            }
        }

        return speeds;
    }

    // Hysteresis: a change of state counts only once the new state has lasted
    // MovingMinutes, and then it counts from where it began. Continuing: the
    // GPS fix before `from` is the settled one of a checkpoint, so the state
    // starts moving with no candidate and a gap is judged against it.
    private static bool[] LabelMotion(
        IReadOnlyList<GpsFix> gpsFixes,
        double[] speeds,
        int from,
        int to,
        RunContext context
    )
    {
        SegmentOptions options = context.Options;
        ISplitTrace? trace = context.Trace;
        bool continuing = context.Resume is not null;
        bool[] moving = new bool[gpsFixes.Count];
        double thresholdMps =
            options.MovingSpeedKn * PositionLogCleaner.MetresPerSecondPerKnot;
        bool isMoving = continuing;
        int candidateIdx = -1;
        for (int gpsFixIdx = from; gpsFixIdx < to; gpsFixIdx++)
        {
            bool isGap =
                (gpsFixIdx > from || continuing)
                && gpsFixes[gpsFixIdx].Time - gpsFixes[gpsFixIdx - 1].Time
                    > options.Gap;
            double gapSpeedMps = 0;
            bool fast = false;
            if (isGap)
            {
                // Tracking was silent. Slower across the gap than MovingSpeedKn
                // means the boat sat still (the GPS fix before the gap is
                // stopped, wherever it drifted); otherwise it was underway
                // untracked, so it is moving. Neither ends a segment. The
                // verdict sets the state going into the GPS fix after the gap,
                // which is then tested on its own speed below, never forced.
                gapSpeedMps =
                    TrackSimplifier.DistanceMetres(
                        gpsFixes[gpsFixIdx - 1],
                        gpsFixes[gpsFixIdx]
                    )
                    / (
                        gpsFixes[gpsFixIdx].Time - gpsFixes[gpsFixIdx - 1].Time
                    ).TotalSeconds;
                isMoving = gapSpeedMps > thresholdMps;
                moving[gpsFixIdx - 1] = isMoving;
                candidateIdx = -1;
            }

            fast = speeds[gpsFixIdx] > thresholdMps;
            if (!isMoving)
            {
                if (!fast)
                {
                    candidateIdx = -1;
                }
                else
                {
                    candidateIdx = candidateIdx < 0 ? gpsFixIdx : candidateIdx;
                    if (
                        gpsFixes[gpsFixIdx].Time - gpsFixes[candidateIdx].Time
                        >= options.MovingSpan
                    )
                    {
                        trace?.Emit(
                            new BackdateEvent(candidateIdx, gpsFixIdx, true)
                        );
                        isMoving = true;
                        Array.Fill(
                            moving,
                            true,
                            candidateIdx,
                            gpsFixIdx - candidateIdx + 1
                        );
                        candidateIdx = -1;
                    }
                }
            }
            else
            {
                moving[gpsFixIdx] = true;
                if (fast)
                {
                    candidateIdx = -1;
                }
                else
                {
                    candidateIdx = candidateIdx < 0 ? gpsFixIdx : candidateIdx;
                    if (
                        gpsFixes[gpsFixIdx].Time - gpsFixes[candidateIdx].Time
                        >= options.MovingSpan
                    )
                    {
                        trace?.Emit(
                            new BackdateEvent(candidateIdx, gpsFixIdx, false)
                        );
                        isMoving = false;
                        Array.Fill(
                            moving,
                            false,
                            candidateIdx,
                            gpsFixIdx - candidateIdx + 1
                        );
                        candidateIdx = -1;
                    }
                }
            }

            if (trace is not null)
            {
                trace.Emit(
                    new LabelStepEvent(
                        gpsFixIdx,
                        gpsFixes[gpsFixIdx].Time,
                        speeds[gpsFixIdx],
                        gpsFixes[gpsFixIdx].SogMps is null
                            ? SpeedSource.Derived
                            : SpeedSource.Sog,
                        thresholdMps,
                        fast,
                        isGap,
                        isGap ? gapSpeedMps : null,
                        isMoving,
                        candidateIdx,
                        candidateIdx < 0
                            ? 0
                            : (
                                gpsFixes[gpsFixIdx].Time
                                - gpsFixes[candidateIdx].Time
                            ).TotalSeconds,
                        options.MovingSpan.TotalSeconds
                    )
                );
            }
        }

        return moving;
    }

    // The diameter is the largest distance between any two GPS fixes of the
    // stay (an anchored boat swings round both ways). It is measured within
    // each stretch of unbroken tracking: across a gap the boat is only known to
    // have been slow.
    private static bool FitsDiameter(
        IReadOnlyList<GpsFix> gpsFixes,
        SegmentOptions options,
        int firstIdx,
        int newIdx
    )
    {
        for (int gpsFixIdx = newIdx - 1; gpsFixIdx >= firstIdx; gpsFixIdx--)
        {
            if (
                gpsFixes[gpsFixIdx + 1].Time - gpsFixes[gpsFixIdx].Time
                > options.Gap
            )
            {
                break;
            }

            if (
                TrackSimplifier.DistanceMetres(
                    gpsFixes[gpsFixIdx],
                    gpsFixes[newIdx]
                ) > options.StayDiameterM
            )
            {
                return false;
            }
        }

        return true;
    }

    // A local 00:00 at or between the two times; closed at both ends, so a stop
    // that ends exactly at midnight spent it.
    internal static bool SpansLocalMidnight(
        DateTimeOffset start,
        DateTimeOffset end,
        TimeZoneInfo zone
    )
    {
        DateTime firstDay = TimeZoneInfo.ConvertTime(start, zone).Date;
        for (int dayOffset = 0; dayOffset <= 1; dayOffset++)
        {
            DateTimeOffset midnight = LocalMidnightUtc(
                firstDay.AddDays(dayOffset),
                zone
            );
            if (midnight >= start)
            {
                return midnight <= end;
            }
        }

        return false;
    }

    // How many local 00:00s fall at or between the two times (closed at both
    // ends); more than 0 exactly when SpansLocalMidnight is true.
    // gps-fix-privacy section 5: one night each.
    internal static int LocalMidnightsBetween(
        DateTimeOffset start,
        DateTimeOffset end,
        TimeZoneInfo zone
    )
    {
        if (end < start)
        {
            return 0;
        }

        int nights = 0;
        DateTime firstDay = TimeZoneInfo.ConvertTime(start, zone).Date;
        DateTime lastDay = TimeZoneInfo.ConvertTime(end, zone).Date;
        for (
            DateTime day = firstDay;
            day <= lastDay.AddDays(1);
            day = day.AddDays(1)
        )
        {
            DateTimeOffset midnight = LocalMidnightUtc(day, zone);
            if (midnight >= start && midnight <= end)
            {
                nights++;
            }
        }

        return nights;
    }

    // A zone that skips its midnight (some do, on a clock change) starts its
    // day at the first valid time.
    private static DateTimeOffset LocalMidnightUtc(
        DateTime localDate,
        TimeZoneInfo zone
    )
    {
        DateTime local = DateTime.SpecifyKind(
            localDate,
            DateTimeKind.Unspecified
        );
        while (zone.IsInvalidTime(local))
        {
            local = local.AddMinutes(30);
        }

        return new DateTimeOffset(
            local,
            zone.GetUtcOffset(local)
        ).ToUniversalTime();
    }

    // Li et al. stay points (with a diameter, not a radius from the first
    // GPS fix) inside one stopped stretch [from, to); returns the next free
    // Stay number.
    private static int MarkStays(
        IReadOnlyList<GpsFix> gpsFixes,
        int[] group,
        int from,
        int to,
        int stayNumber,
        RunContext context
    )
    {
        SegmentOptions options = context.Options;
        ZoneSource zones = context.Zones;
        ISplitTrace? trace = context.Trace;
        int anchorIdx = from;
        while (anchorIdx < to)
        {
            int nextIdx = anchorIdx + 1;
            double diameterM = 0;
            while (
                nextIdx < to
                && FitsDiameter(gpsFixes, options, anchorIdx, nextIdx)
            )
            {
                if (trace is not null)
                {
                    diameterM = Math.Max(
                        diameterM,
                        FarthestEarlierM(gpsFixes, options, anchorIdx, nextIdx)
                    );
                }

                nextIdx++;
            }

            // The midnight is tested in the zone at the candidate's own centre,
            // not in one zone for the whole log. A candidate that reaches the
            // end of the stretch lasts until the first GPS fix after a
            // sat-still gap.
            DateTimeOffset endTime = (
                nextIdx == to ? LeaveTime(gpsFixes, options, nextIdx - 1) : null
            ) ?? gpsFixes[nextIdx - 1].Time;
            bool byOwner = context.IsCut(gpsFixes[anchorIdx]);
            bool isStay =
                byOwner
                || (
                    endTime - gpsFixes[anchorIdx].Time >= options.StayMin
                    && SpansLocalMidnight(
                        gpsFixes[anchorIdx].Time,
                        endTime,
                        zones.InfoAt(CentreOf(gpsFixes, anchorIdx, nextIdx))
                    )
                );
            if (trace is not null)
            {
                trace.Emit(
                    StayAttempt(
                        gpsFixes,
                        options,
                        zones,
                        anchorIdx,
                        nextIdx,
                        to,
                        diameterM,
                        endTime,
                        isStay
                    )
                );
            }

            if (isStay)
            {
                if (byOwner)
                {
                    context.CutStays.Add(stayNumber);
                }

                Array.Fill(group, stayNumber++, anchorIdx, nextIdx - anchorIdx);
                anchorIdx = nextIdx;
            }
            else
            {
                anchorIdx++;
            }
        }

        return stayNumber;
    }

    // Trace only: the largest distance from the GPS fix at newIdx back to the
    // earlier ones of its unbroken stretch, which FitsDiameter tests against
    // the limit.
    private static double FarthestEarlierM(
        IReadOnlyList<GpsFix> gpsFixes,
        SegmentOptions options,
        int firstIdx,
        int newIdx
    )
    {
        double farthestM = 0;
        for (int gpsFixIdx = newIdx - 1; gpsFixIdx >= firstIdx; gpsFixIdx--)
        {
            if (
                gpsFixes[gpsFixIdx + 1].Time - gpsFixes[gpsFixIdx].Time
                > options.Gap
            )
            {
                break;
            }

            farthestM = Math.Max(
                farthestM,
                TrackSimplifier.DistanceMetres(
                    gpsFixes[gpsFixIdx],
                    gpsFixes[newIdx]
                )
            );
        }

        return farthestM;
    }

    // Trace only: the candidate [anchorIdx, nextIdx) and why it was or was not
    // a Stay; the midnight is looked at again, in the same zone, only to show
    // it.
    private static StayAttemptEvent StayAttempt(
        IReadOnlyList<GpsFix> gpsFixes,
        SegmentOptions options,
        ZoneSource zones,
        int anchorIdx,
        int nextIdx,
        int to,
        double diameterM,
        DateTimeOffset endTime,
        bool isStay
    )
    {
        TimeSpan duration = endTime - gpsFixes[anchorIdx].Time;
        bool tested = duration >= options.StayMin;
        TimeZoneInfo? zone = tested
            ? zones.InfoAt(CentreOf(gpsFixes, anchorIdx, nextIdx))
            : null;
        StayVerdict verdict =
            isStay ? StayVerdict.Stay
            : tested ? StayVerdict.NoMidnight
            : StayVerdict.TooShort;
        return new StayAttemptEvent(
            anchorIdx,
            nextIdx - 1,
            nextIdx < to ? nextIdx : null,
            nextIdx < to
                ? FarthestEarlierM(gpsFixes, options, anchorIdx, nextIdx)
                : null,
            nextIdx - anchorIdx,
            duration.TotalSeconds,
            options.StayMin.TotalSeconds,
            diameterM,
            options.StayDiameterM,
            tested,
            zone?.Id,
            zone is null
                ? null
                : TimeZoneInfo.ConvertTime(gpsFixes[anchorIdx].Time, zone),
            zone is null ? null : TimeZoneInfo.ConvertTime(endTime, zone),
            isStay,
            verdict,
            isStay ? nextIdx : anchorIdx + 1
        );
    }

    private static void EmitBuilt(
        ISplitTrace? trace,
        Segment segment,
        int firstIdx,
        int lastIdx
    )
    {
        trace?.Emit(
            new SegmentBuiltEvent(
                segment.Kind,
                firstIdx,
                lastIdx,
                segment.Start,
                segment.End,
                segment.GpsFixes,
                segment.DistanceM,
                segment.StartTimeZone,
                segment.EndTimeZone
            )
        );
    }

    private static Segment Measure(
        string vesselId,
        SegmentKind kind,
        IReadOnlyList<GpsFix> gpsFixes,
        double[] speeds,
        bool[] moving,
        int from,
        int to,
        SegmentOptions options,
        ZoneSource zones,
        MeasureExtras? extras = null
    )
    {
        // A resumed Leg carries on from its checkpoint: the sums start there,
        // in the same order a Reprocess adds them, and its start is the stored
        // one.
        SegmentCheckpoint? seed = extras?.Resume?.Checkpoint;
        Segment? origin = extras?.Resume?.Leg;
        GpsFix last = gpsFixes[to - 1];
        GeoPoint startPosition = origin?.StartPosition
            ?? new GeoPoint(gpsFixes[from].Latitude, gpsFixes[from].Longitude);
        DateTimeOffset startTime = origin?.Start
            ?? gpsFixes[from].Time.ToUniversalTime();
        double distance = seed?.DistanceM ?? 0,
            movingSeconds = seed?.MovingSeconds ?? 0,
            stoppedSeconds = seed?.StoppedSeconds ?? 0;
        double gapSeconds = seed?.GapSeconds ?? 0,
            maxSog = seed?.MaxSogMps ?? 0,
            east = seed?.East ?? 0,
            north = seed?.North ?? 0;
        int gapCount = seed?.GapCount ?? 0;
        int snapshotAt = extras?.SnapshotAt ?? -1;
        for (int gpsFixIdx = from; gpsFixIdx < to; gpsFixIdx++)
        {
            if (gpsFixIdx - 1 == snapshotAt && snapshotAt >= from)
            {
                extras!.Snapshot = Snapshot(
                    gpsFixes[snapshotAt],
                    (seed?.GpsFixes ?? 0) + snapshotAt - from + 1,
                    distance,
                    movingSeconds,
                    stoppedSeconds,
                    gapCount,
                    gapSeconds,
                    maxSog,
                    east,
                    north
                );
            }

            maxSog = Math.Max(maxSog, speeds[gpsFixIdx]);
            if (gpsFixIdx == from && seed is null)
            {
                continue;
            }

            double step = TrackSimplifier.DistanceMetres(
                gpsFixes[gpsFixIdx - 1],
                gpsFixes[gpsFixIdx]
            );
            double seconds = (
                gpsFixes[gpsFixIdx].Time - gpsFixes[gpsFixIdx - 1].Time
            ).TotalSeconds;
            if (
                gpsFixes[gpsFixIdx].Time - gpsFixes[gpsFixIdx - 1].Time
                > options.Gap
            )
            {
                // No position is invented: the straight line across a gap is
                // neither distance nor course.
                gapCount++;
                gapSeconds += seconds;
                continue;
            }

            distance += step;
            // The departure and arrival steps at a shared boundary are
            // movement, whatever the Stay's own GPS fix was labelled.
            bool boundaryStep =
                (extras?.SharedStart == true && gpsFixIdx == from + 1)
                || (extras?.SharedEnd == true && gpsFixIdx == to - 1);
            if (kind == SegmentKind.Leg && (moving[gpsFixIdx] || boundaryStep))
            {
                movingSeconds += seconds;
            }
            else
            {
                stoppedSeconds += seconds;
            }

            double bearing = BearingRadians(
                gpsFixes[gpsFixIdx - 1],
                gpsFixes[gpsFixIdx]
            );
            east += step * Math.Sin(bearing);
            north += step * Math.Cos(bearing);
        }

        double activeSeconds = movingSeconds + stoppedSeconds;
        double? course =
            kind == SegmentKind.Leg
            && Math.Sqrt(east * east + north * north) > 1e-6
                ? (Math.Atan2(east, north) * 180 / Math.PI + 360) % 360
                : null;
        Segment segment = new(
            vesselId,
            kind,
            startTime,
            extras?.EndTime ?? last.Time.ToUniversalTime(),
            startPosition,
            new GeoPoint(last.Latitude, last.Longitude),
            (seed?.GpsFixes ?? 0) + to - from,
            distance,
            TrackSimplifier.DistanceMetres(
                startPosition.Latitude,
                startPosition.Longitude,
                last.Latitude,
                last.Longitude
            ),
            movingSeconds,
            stoppedSeconds,
            kind == SegmentKind.Leg && activeSeconds > 0
                ? distance / activeSeconds
                : null,
            kind == SegmentKind.Leg ? maxSog : null,
            course,
            gapCount,
            gapSeconds,
            false
        );
        if (kind == SegmentKind.Leg)
        {
            return segment with
            {
                StartTimeZone = zones.IdAt(segment.StartPosition),
                EndTimeZone = zones.IdAt(segment.EndPosition),
            };
        }

        GeoPoint centre = CentreOf(gpsFixes, from, to);
        string? stayZone = zones.IdAt(centre);
        double radius = 0.0;
        for (int gpsFixIdx = from; gpsFixIdx < to; gpsFixIdx++)
        {
            radius = Math.Max(
                radius,
                TrackSimplifier.DistanceMetres(
                    centre.Latitude,
                    centre.Longitude,
                    gpsFixes[gpsFixIdx].Latitude,
                    gpsFixes[gpsFixIdx].Longitude
                )
            );
        }

        Segment stay = segment with
        {
            Centre = centre,
            RadiusM = radius,
            StartTimeZone = stayZone,
            EndTimeZone = stayZone,
        };
        (StayKind guessedKind, ValueSource guessedSource) =
            StayKindDetector.Guess(stay, options, zones.InfoAt(centre));
        return stay with
        {
            StayKind = guessedKind,
            StayKindSource = guessedSource,
            PublicVisible = !StayKindDetector.HidesByDefault(
                guessedKind,
                guessedSource
            ),
        };
    }

    private static SegmentCheckpoint Snapshot(
        GpsFix gpsFix,
        int count,
        double distance,
        double movingSeconds,
        double stoppedSeconds,
        int gapCount,
        double gapSeconds,
        double maxSog,
        double east,
        double north
    ) =>
        new(
            gpsFix.Time.ToUniversalTime(),
            gpsFix.Latitude,
            gpsFix.Longitude,
            count,
            distance,
            movingSeconds,
            stoppedSeconds,
            gapCount,
            gapSeconds,
            maxSog,
            east,
            north
        );

    // The mean of unit vectors, so a stay either side of the antimeridian still
    // has a sensible centre.
    private static GeoPoint CentreOf(
        IReadOnlyList<GpsFix> gpsFixes,
        int from,
        int to
    )
    {
        double x = 0,
            y = 0,
            z = 0;
        for (int gpsFixIdx = from; gpsFixIdx < to; gpsFixIdx++)
        {
            double lat = gpsFixes[gpsFixIdx].Latitude * Math.PI / 180;
            double lon = gpsFixes[gpsFixIdx].Longitude * Math.PI / 180;
            x += Math.Cos(lat) * Math.Cos(lon);
            y += Math.Cos(lat) * Math.Sin(lon);
            z += Math.Sin(lat);
        }

        return Math.Sqrt(x * x + y * y + z * z) < 1e-9
            ? new GeoPoint(gpsFixes[from].Latitude, gpsFixes[from].Longitude)
            : new GeoPoint(
                Math.Atan2(z, Math.Sqrt(x * x + y * y)) * 180 / Math.PI,
                Math.Atan2(y, x) * 180 / Math.PI
            );
    }

    private static double BearingRadians(GpsFix from, GpsFix to)
    {
        double fromLat = from.Latitude * Math.PI / 180;
        double toLat = to.Latitude * Math.PI / 180;
        double deltaLon = (to.Longitude - from.Longitude) * Math.PI / 180;
        return Math.Atan2(
            Math.Sin(deltaLon) * Math.Cos(toLat),
            Math.Cos(fromLat) * Math.Sin(toLat)
                - Math.Sin(fromLat) * Math.Cos(toLat) * Math.Cos(deltaLon)
        );
    }

    // The zone the lookup finds at a position, stored on the segment; null when
    // it cannot say. The fallback is used for the midnight test only, never
    // stored as if it had been found.
    private sealed class ZoneSource(IPositionZones lookup, string fallbackId)
    {
        public string? IdAt(GeoPoint point) =>
            lookup.ZoneIdAt(point.Latitude, point.Longitude) is { } id
            && SegmentZones.Find(id) is not null
                ? id
                : null;

        public TimeZoneInfo InfoAt(GeoPoint point) =>
            SegmentZones.Find(IdAt(point))
            ?? SegmentZones.Find(fallbackId)
            ?? TimeZoneInfo.Utc;
    }

    private sealed record ResumeInfo(Segment Leg, SegmentCheckpoint Checkpoint);

    private sealed class RunContext(
        SegmentOptions options,
        ZoneSource zones,
        ResumeInfo? resume,
        List<(Segment Segment, int EndIdx)> built,
        Drops drops
    )
    {
        public ISplitTrace? Trace { get; init; }

        public SegmentOptions Options { get; } = options;

        public ZoneSource Zones { get; } = zones;

        public ResumeInfo? Resume { get; } = resume;

        public List<(Segment Segment, int EndIdx)> Built { get; } = built;

        public Drops Drops { get; } = drops;

        // The Owner's cuts as epoch milliseconds, and the Stay numbers that
        // were started by one.
        public HashSet<long> OwnerCutMs { get; init; } = [];

        public HashSet<int> CutStays { get; } = [];

        public bool IsCut(GpsFix gpsFix) =>
            OwnerCutMs.Contains(gpsFix.Time.ToUnixTimeMilliseconds());
    }

    private sealed class MeasureExtras
    {
        public ResumeInfo? Resume { get; init; }

        public int SnapshotAt { get; init; } = -1;

        // A Stay's end time when it is later than its last member (see
        // LeaveTime).
        public DateTimeOffset? EndTime { get; init; }

        public bool SharedStart { get; init; }

        public bool SharedEnd { get; init; }

        public SegmentCheckpoint? Snapshot { get; set; }
    }

    private sealed class Drops
    {
        public int Legs { get; set; }

        public int GpsFixes { get; set; }
    }
}
