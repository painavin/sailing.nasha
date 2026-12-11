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
    public const string RulesVersion = "2";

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
        for (var fixIdx = 1; fixIdx < accepted.Count; fixIdx++)
        {
            if (accepted[fixIdx].Time - accepted[fixIdx - 1].Time > options.Gap)
            {
                gaps++;
            }
        }

        var zone = TimeZoneInfo.FindSystemTimeZoneById(options.BoatTimeZone);
        SplitRun(vesselId, accepted, speeds, 0, accepted.Count, options, zone, version, built, drops);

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
        TimeZoneInfo zone,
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

            stayNumber = MarkStays(fixes, group, stopIdx, stopEnd, stayNumber, options, zone);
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
            else if (endIdx - startIdx >= options.MinLegFixes)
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
            // Tracking was silent. Slower across the gap than MovingSpeedKn means the boat sat still (the fixes either side are
            // stopped, wherever it drifted); otherwise it was underway untracked, so both sides are moving. Neither ends a segment.
            if (fixIdx > from && fixes[fixIdx].Time - fixes[fixIdx - 1].Time > options.Gap)
            {
                var gapSpeedMps = TrackSimplifier.DistanceMetres(fixes[fixIdx - 1], fixes[fixIdx]) / (fixes[fixIdx].Time - fixes[fixIdx - 1].Time).TotalSeconds;
                isMoving = gapSpeedMps > thresholdMps;
                moving[fixIdx - 1] = isMoving;
                moving[fixIdx] = isMoving;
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

    // The diameter is the largest distance between any two fixes of the stay (an anchored boat swings round both ways).
    // It is measured within each stretch of unbroken tracking: across a gap the boat is only known to have been slow.
    private static bool FitsDiameter(IReadOnlyList<PositionFix> fixes, SegmentOptions options, int firstIdx, int newIdx)
    {
        for (var fixIdx = newIdx - 1; fixIdx >= firstIdx; fixIdx--)
        {
            if (fixes[fixIdx + 1].Time - fixes[fixIdx].Time > options.Gap)
            {
                break;
            }

            if (TrackSimplifier.DistanceMetres(fixes[fixIdx], fixes[newIdx]) > options.StayDiameterM)
            {
                return false;
            }
        }

        return true;
    }

    // A local 00:00 at or between the two times; closed at both ends, so a stop that ends exactly at midnight spent it.
    internal static bool SpansLocalMidnight(DateTimeOffset start, DateTimeOffset end, TimeZoneInfo zone)
    {
        var firstDay = TimeZoneInfo.ConvertTime(start, zone).Date;
        for (var dayOffset = 0; dayOffset <= 1; dayOffset++)
        {
            var midnight = LocalMidnightUtc(firstDay.AddDays(dayOffset), zone);
            if (midnight >= start)
            {
                return midnight <= end;
            }
        }

        return false;
    }

    // A zone that skips its midnight (some do, on a clock change) starts its day at the first valid time.
    private static DateTimeOffset LocalMidnightUtc(DateTime localDate, TimeZoneInfo zone)
    {
        var local = DateTime.SpecifyKind(localDate, DateTimeKind.Unspecified);
        while (zone.IsInvalidTime(local))
        {
            local = local.AddMinutes(30);
        }

        return new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
    }

    // Li et al. stay points (with a diameter, not a radius from the first fix) inside one stopped stretch [from, to); returns the next free Stay number.
    private static int MarkStays(IReadOnlyList<PositionFix> fixes, int[] group, int from, int to, int stayNumber, SegmentOptions options, TimeZoneInfo zone)
    {
        var anchorIdx = from;
        while (anchorIdx < to)
        {
            var nextIdx = anchorIdx + 1;
            while (nextIdx < to && FitsDiameter(fixes, options, anchorIdx, nextIdx))
            {
                nextIdx++;
            }

            if (fixes[nextIdx - 1].Time - fixes[anchorIdx].Time >= options.StayMin && SpansLocalMidnight(fixes[anchorIdx].Time, fixes[nextIdx - 1].Time, zone))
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
            if (fixes[fixIdx].Time - fixes[fixIdx - 1].Time > options.Gap)
            {
                // No position is invented: the straight line across a gap is neither distance nor course.
                gapCount++;
                gapSeconds += seconds;
                continue;
            }

            distance += step;
            if (kind == SegmentKind.Leg && moving[fixIdx])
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
