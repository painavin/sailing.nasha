/*
 * Module Name
 *
 *      LegStaySplitter.cs
 *
 * Abstract
 *
 *      D1: cuts a vessel's fixes into Legs and Stays. Clean (PositionLogCleaner), cut at gaps, label moving or stopped
 *      with hysteresis, then find Stays in the stopped stretches with the stay-point method of Li et al. (2008): a run
 *      of fixes within a radius of its first fix for a minimum time. Everything between Stays is a Leg. Pure: no I/O,
 *      no clock. Distances are haversine on a sphere of 6,371,008.8 m (within about 0.5% of the ellipsoid).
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

// Counts are what the processor reports; Fixes read = Invalid + Duplicates + Outliers + Accepted. Accepted fixes are in
// exactly one segment except DroppedLegFixes (a Leg of fewer than 2 fixes is not a segment).
public sealed record LegStaySplit(
    IReadOnlyList<Segment> Segments,
    int FixesRead,
    int Invalid,
    int Duplicates,
    int Outliers,
    int Accepted,
    int Gaps,
    int DroppedLegs,
    int DroppedLegFixes)
{
    public int Legs => Segments.Count(segment => segment.Kind == SegmentKind.Leg);

    public int Stays => Segments.Count(segment => segment.Kind == SegmentKind.Stay);
}

public interface ILegStaySplitter
{
    LegStaySplit Split(string vesselId, IReadOnlyList<PositionFix> fixes, SegmentOptions options);
}

public sealed class LegStaySplitter : ILegStaySplitter
{
    // Bumped whenever the rules change; SegmentOptions.SplitterVersion adds the threshold values.
    public const string RulesVersion = "1";

    public LegStaySplit Split(string vesselId, IReadOnlyList<PositionFix> fixes, SegmentOptions options)
    {
        ArgumentNullException.ThrowIfNull(vesselId);
        ArgumentNullException.ThrowIfNull(fixes);
        ArgumentNullException.ThrowIfNull(options);

        var cleaned = PositionLogCleaner.Clean(fixes, options);
        var accepted = cleaned.Accepted;
        var speeds = SpeedsOf(accepted);
        var version = options.SplitterVersion;
        var built = new List<(Segment Segment, int EndIdx)>();
        var drops = new Drops();
        var gaps = 0;
        var runStart = 0;
        for (var fixIdx = 1; fixIdx <= accepted.Count; fixIdx++)
        {
            var isGap = fixIdx < accepted.Count && accepted[fixIdx].Time - accepted[fixIdx - 1].Time > options.Gap;
            if (isGap)
            {
                gaps++;
            }

            // Same place before and after a gap: tracking was off while stopped, so the run goes on across it.
            var endsRun = fixIdx == accepted.Count
                || isGap && TrackSimplifier.DistanceMetres(accepted[fixIdx - 1], accepted[fixIdx]) > options.StayRadiusM;
            if (endsRun)
            {
                SplitRun(vesselId, accepted, speeds, runStart, fixIdx, options, version, built, drops);
                runStart = fixIdx;
            }
        }

        var segments = built.Select(item => item.Segment).ToList();
        if (built.Count > 0 && built[^1].EndIdx == accepted.Count - 1)
        {
            segments[^1] = segments[^1] with { Open = true };
        }

        return new LegStaySplit(
            segments, fixes.Count, cleaned.Invalid, cleaned.Duplicates, cleaned.Outliers, accepted.Count, gaps, drops.Legs, drops.Fixes);
    }

    private static void SplitRun(
        string vesselId,
        IReadOnlyList<PositionFix> fixes,
        double[] speeds,
        int from,
        int to,
        SegmentOptions options,
        string version,
        List<(Segment Segment, int EndIdx)> built,
        Drops drops)
    {
        var moving = LabelMotion(fixes, speeds, from, to, options);

        // -1 is "leg" (moving, or stopped for too short a time to be a Stay); 0 and up are Stay numbers.
        var group = new int[fixes.Count];
        Array.Fill(group, -1, from, to - from);
        var stayNumber = 0;
        var stopIdx = from;
        while (stopIdx < to)
        {
            if (moving[stopIdx])
            {
                stopIdx++;
                continue;
            }

            var stopEnd = stopIdx;
            while (stopEnd < to && !moving[stopEnd])
            {
                stopEnd++;
            }

            stayNumber = MarkStays(fixes, group, stopIdx, stopEnd, stayNumber, options);
            stopIdx = stopEnd;
        }

        var startIdx = from;
        while (startIdx < to)
        {
            var endIdx = startIdx + 1;
            while (endIdx < to && group[endIdx] == group[startIdx])
            {
                endIdx++;
            }

            if (group[startIdx] >= 0)
            {
                built.Add((Measure(vesselId, SegmentKind.Stay, fixes, speeds, moving, startIdx, endIdx, options, version), endIdx - 1));
            }
            else if (endIdx - startIdx >= 2)
            {
                built.Add((Measure(vesselId, SegmentKind.Leg, fixes, speeds, moving, startIdx, endIdx, options, version), endIdx - 1));
            }
            else
            {
                drops.Legs++;
                drops.Fixes += endIdx - startIdx;
            }

            startIdx = endIdx;
        }
    }

    // Speed over ground from the fix when it has one, else from the distance over time to the fix before (the first uses the one after).
    private static double[] SpeedsOf(IReadOnlyList<PositionFix> fixes)
    {
        var speeds = new double[fixes.Count];
        for (var fixIdx = 0; fixIdx < fixes.Count; fixIdx++)
        {
            if (fixes[fixIdx].SogMps is { } sog)
            {
                speeds[fixIdx] = sog;
            }
            else if (fixes.Count > 1)
            {
                var (earlier, later) = fixIdx > 0 ? (fixes[fixIdx - 1], fixes[fixIdx]) : (fixes[0], fixes[1]);
                speeds[fixIdx] = TrackSimplifier.DistanceMetres(earlier, later) / (later.Time - earlier.Time).TotalSeconds;
            }
        }

        return speeds;
    }

    // Hysteresis: a change of state counts only once the new state has lasted MovingMinutes, and then it counts from where it began.
    private static bool[] LabelMotion(IReadOnlyList<PositionFix> fixes, double[] speeds, int from, int to, SegmentOptions options)
    {
        var moving = new bool[fixes.Count];
        var thresholdMps = options.MovingSpeedKn * PositionLogCleaner.MetresPerSecondPerKnot;
        var isMoving = false;
        var candidateIdx = -1;
        for (var fixIdx = from; fixIdx < to; fixIdx++)
        {
            // A gap inside a run means the boat sat in one place with tracking off: the fixes either side are stopped,
            // so the gap is a Stay even when the device only came on as the boat set off.
            if (fixIdx > from && fixes[fixIdx].Time - fixes[fixIdx - 1].Time > options.Gap)
            {
                moving[fixIdx - 1] = false;
                moving[fixIdx] = false;
                isMoving = false;
                candidateIdx = -1;
                continue;
            }

            var fast = speeds[fixIdx] > thresholdMps;
            if (!isMoving)
            {
                if (!fast)
                {
                    candidateIdx = -1;
                    continue;
                }

                candidateIdx = candidateIdx < 0 ? fixIdx : candidateIdx;
                if (fixes[fixIdx].Time - fixes[candidateIdx].Time >= options.MovingSpan)
                {
                    isMoving = true;
                    Array.Fill(moving, true, candidateIdx, fixIdx - candidateIdx + 1);
                    candidateIdx = -1;
                }
            }
            else
            {
                moving[fixIdx] = true;
                if (fast)
                {
                    candidateIdx = -1;
                    continue;
                }

                candidateIdx = candidateIdx < 0 ? fixIdx : candidateIdx;
                if (fixes[fixIdx].Time - fixes[candidateIdx].Time >= options.MovingSpan)
                {
                    isMoving = false;
                    Array.Fill(moving, false, candidateIdx, fixIdx - candidateIdx + 1);
                    candidateIdx = -1;
                }
            }
        }

        return moving;
    }

    // Li et al. stay points inside one stopped stretch [from, to); returns the next free Stay number.
    private static int MarkStays(IReadOnlyList<PositionFix> fixes, int[] group, int from, int to, int stayNumber, SegmentOptions options)
    {
        var anchorIdx = from;
        while (anchorIdx < to)
        {
            var nextIdx = anchorIdx + 1;
            while (nextIdx < to && TrackSimplifier.DistanceMetres(fixes[anchorIdx], fixes[nextIdx]) <= options.StayRadiusM)
            {
                nextIdx++;
            }

            if (fixes[nextIdx - 1].Time - fixes[anchorIdx].Time >= options.StayMin)
            {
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

    private static Segment Measure(
        string vesselId,
        SegmentKind kind,
        IReadOnlyList<PositionFix> fixes,
        double[] speeds,
        bool[] moving,
        int from,
        int to,
        SegmentOptions options,
        string version)
    {
        var first = fixes[from];
        var last = fixes[to - 1];
        double distance = 0, movingSeconds = 0, stoppedSeconds = 0, gapSeconds = 0, maxSog = 0, east = 0, north = 0;
        var gapCount = 0;
        for (var fixIdx = from; fixIdx < to; fixIdx++)
        {
            maxSog = Math.Max(maxSog, speeds[fixIdx]);
            if (fixIdx == from)
            {
                continue;
            }

            var step = TrackSimplifier.DistanceMetres(fixes[fixIdx - 1], fixes[fixIdx]);
            var seconds = (fixes[fixIdx].Time - fixes[fixIdx - 1].Time).TotalSeconds;
            distance += step;
            if (fixes[fixIdx].Time - fixes[fixIdx - 1].Time > options.Gap)
            {
                gapCount++;
                gapSeconds += seconds;
            }
            else if (kind == SegmentKind.Leg && moving[fixIdx])
            {
                movingSeconds += seconds;
            }
            else
            {
                stoppedSeconds += seconds;
            }

            var bearing = BearingRadians(fixes[fixIdx - 1], fixes[fixIdx]);
            east += step * Math.Sin(bearing);
            north += step * Math.Cos(bearing);
        }

        var activeSeconds = movingSeconds + stoppedSeconds;
        double? course = kind == SegmentKind.Leg && Math.Sqrt(east * east + north * north) > 1e-6
            ? (Math.Atan2(east, north) * 180 / Math.PI + 360) % 360
            : null;
        var segment = new Segment(
            vesselId,
            kind,
            first.Time.ToUniversalTime(),
            last.Time.ToUniversalTime(),
            new GeoPoint(first.Latitude, first.Longitude),
            new GeoPoint(last.Latitude, last.Longitude),
            to - from,
            distance,
            TrackSimplifier.DistanceMetres(first, last),
            movingSeconds,
            stoppedSeconds,
            activeSeconds > 0 ? distance / activeSeconds : null,
            maxSog,
            course,
            gapCount,
            gapSeconds,
            false,
            version);
        if (kind == SegmentKind.Leg)
        {
            return segment;
        }

        var centre = CentreOf(fixes, from, to);
        var radius = 0.0;
        for (var fixIdx = from; fixIdx < to; fixIdx++)
        {
            radius = Math.Max(radius, TrackSimplifier.DistanceMetres(centre.Latitude, centre.Longitude, fixes[fixIdx].Latitude, fixes[fixIdx].Longitude));
        }

        return segment with { Centre = centre, RadiusM = radius };
    }

    // The mean of unit vectors, so a stay either side of the antimeridian still has a sensible centre.
    private static GeoPoint CentreOf(IReadOnlyList<PositionFix> fixes, int from, int to)
    {
        double x = 0, y = 0, z = 0;
        for (var fixIdx = from; fixIdx < to; fixIdx++)
        {
            var lat = fixes[fixIdx].Latitude * Math.PI / 180;
            var lon = fixes[fixIdx].Longitude * Math.PI / 180;
            x += Math.Cos(lat) * Math.Cos(lon);
            y += Math.Cos(lat) * Math.Sin(lon);
            z += Math.Sin(lat);
        }

        return Math.Sqrt(x * x + y * y + z * z) < 1e-9
            ? new GeoPoint(fixes[from].Latitude, fixes[from].Longitude)
            : new GeoPoint(Math.Atan2(z, Math.Sqrt(x * x + y * y)) * 180 / Math.PI, Math.Atan2(y, x) * 180 / Math.PI);
    }

    private static double BearingRadians(PositionFix from, PositionFix to)
    {
        var fromLat = from.Latitude * Math.PI / 180;
        var toLat = to.Latitude * Math.PI / 180;
        var deltaLon = (to.Longitude - from.Longitude) * Math.PI / 180;
        return Math.Atan2(
            Math.Sin(deltaLon) * Math.Cos(toLat),
            Math.Cos(fromLat) * Math.Sin(toLat) - Math.Sin(fromLat) * Math.Cos(toLat) * Math.Cos(deltaLon));
    }

    private sealed class Drops
    {
        public int Legs { get; set; }

        public int Fixes { get; set; }
    }
}
