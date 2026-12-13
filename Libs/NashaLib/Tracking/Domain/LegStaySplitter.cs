/*
 * Module Name
 *
 *      LegStaySplitter.cs
 *
 * Abstract
 *
 *      D1: cuts a vessel's GPS fixes into Legs and Stays. Clean (PositionLogCleaner), cut at gaps, label moving or stopped
 *      with hysteresis, then find Stays in the stopped stretches with the stay-point method of Li et al. (2008): a run
 *      of GPS fixes within a radius of its first GPS fix for a minimum time. Everything between Stays is a Leg. Pure: no I/O,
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

// Counts are what the processor reports; GPS fixes read = Invalid + Duplicates + Outliers + Accepted. Accepted GPS fixes are in
// exactly one segment except DroppedLegGpsFixes (a Leg of fewer than 2 GPS fixes is not a segment).
public sealed record LegStaySplit(
    IReadOnlyList<Segment> Segments,
    int GpsFixesRead,
    int Invalid,
    int Duplicates,
    int Outliers,
    int Accepted,
    int Gaps,
    int DroppedLegs,
    int DroppedLegGpsFixes)
{
    // The checkpoint asked to resume from does not match the GPS fixes (or the rules): nothing was split, the caller starts the Leg again from its start.
    public bool ResumeRejected { get; init; }

    public int Legs => Segments.Count(segment => segment.Kind == SegmentKind.Leg);

    public int Stays => Segments.Count(segment => segment.Kind == SegmentKind.Stay);
}

// RestartAt: GPS fixes before it are context only (the cleaner and the speed of its first GPS fix look one back); only segments starting at or after it are built.
public sealed class SplitRequest(string vesselId, IReadOnlyList<GpsFix> gpsFixes, SplitRules rules)
{
    public string VesselId { get; } = vesselId ?? throw new ArgumentNullException(nameof(vesselId));

    public IReadOnlyList<GpsFix> GpsFixes { get; } = gpsFixes ?? throw new ArgumentNullException(nameof(gpsFixes));

    public SplitRules Rules { get; } = rules ?? throw new ArgumentNullException(nameof(rules));

    public DateTimeOffset? RestartAt { get; init; }

    // The stored open Leg to carry on, with its checkpoint: GpsFixes then start with the checkpoint's own GPS fix and only the ones after it are new.
    public Segment? Resume { get; init; }
}

public interface ILegStaySplitter
{
    LegStaySplit Split(SplitRequest request);

    LegStaySplit Split(string vesselId, IReadOnlyList<GpsFix> gpsFixes, SplitRules rules) => Split(new SplitRequest(vesselId, gpsFixes, rules));
}

public sealed class LegStaySplitter(IPositionZones zones, IPositionCountries? countries = null) : ILegStaySplitter
{
    // Bumped whenever the rules change; SplitRules.SplitterVersion adds the threshold values and the Stay kind guess. 3: a Stay has no speeds (open item #75). 4: zones from the position (#87). 5: countries from the position (#88).
    public const string RulesVersion = "5";

    public LegStaySplitter()
        : this(GeoPositionZones.Instance)
    {
    }

    public LegStaySplit Split(string vesselId, IReadOnlyList<GpsFix> gpsFixes, SplitRules rules) => Split(new SplitRequest(vesselId, gpsFixes, rules));

    public LegStaySplit Split(SplitRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        string vesselId = request.VesselId;
        IReadOnlyList<GpsFix> gpsFixes = request.GpsFixes;
        SplitRules rules = request.Rules;
        SegmentOptions options = rules.Segments;

        CleanedGpsFixes cleaned = PositionLogCleaner.Clean(gpsFixes, options);
        IReadOnlyList<GpsFix> accepted = cleaned.Accepted;
        double[] speeds = SpeedsOf(accepted);
        string version = rules.SplitterVersion;
        List<(Segment Segment, int EndIdx)> built = new();
        Drops drops = new();
        int gaps = 0;
        int firstIdx = 0;
        ResumeInfo? resume = null;
        if (request.Resume is { Checkpoint: { } checkpoint } resumeLeg)
        {
            // The checkpoint's own GPS fix must be the first accepted one, under the same rules; otherwise it is not trusted.
            if (accepted.Count == 0 || checkpoint.Rules != version || accepted[0].Time != checkpoint.Time || accepted[0].Latitude != checkpoint.Latitude || accepted[0].Longitude != checkpoint.Longitude)
            {
                return new LegStaySplit([], gpsFixes.Count, 0, 0, 0, 0, 0, 0, 0) { ResumeRejected = true };
            }

            resume = new ResumeInfo(resumeLeg, checkpoint);
            firstIdx = 1;
        }
        else
        {
            while (request.RestartAt is { } restartAt && firstIdx < accepted.Count && accepted[firstIdx].Time < restartAt)
            {
                firstIdx++;
            }
        }

        for (int gpsFixIdx = Math.Max(1, firstIdx); gpsFixIdx < accepted.Count; gpsFixIdx++)
        {
            if (accepted[gpsFixIdx].Time - accepted[gpsFixIdx - 1].Time > options.Gap)
            {
                gaps++;
            }
        }

        ZoneSource zoneSource = new(zones, countries ?? NoPositionCountries.Instance, rules.BoatTimeZone);
        RunContext context = new(options, zoneSource, version, resume, built, drops);
        SplitRun(vesselId, accepted, speeds, firstIdx, accepted.Count, context);

        // The resumed Leg ends at its checkpoint when the next GPS fixes start a Stay, or when there are none: it is then built from the checkpoint alone.
        if (resume is not null && (built.Count == 0 || built[0].Segment.Start != resume.Leg.Start))
        {
            if (resume.Checkpoint.GpsFixes >= options.MinLegGpsFixes)
            {
                Segment closed = Measure(vesselId, SegmentKind.Leg, accepted, speeds, new bool[accepted.Count], 1, 1, options, zoneSource, version, new MeasureExtras { Resume = resume });
                built.Insert(0, (closed, 0));
            }
            else
            {
                // A Leg too short to be one is dropped here as well, so a Rebuild and a run agree.
                drops.Legs++;
                drops.GpsFixes += resume.Checkpoint.GpsFixes;
            }
        }

        List<Segment> segments = built.Select(item => item.Segment).ToList();
        if (built.Count > 0 && built[^1].EndIdx == accepted.Count - 1)
        {
            segments[^1] = segments[^1] with { Open = true };
        }

        return new LegStaySplit(
            segments, gpsFixes.Count, cleaned.Invalid, cleaned.Duplicates, cleaned.Outliers, accepted.Count, gaps, drops.Legs, drops.GpsFixes);
    }

    private static void SplitRun(string vesselId, IReadOnlyList<GpsFix> gpsFixes, double[] speeds, int from, int to, RunContext context)
    {
        SegmentOptions options = context.Options;
        ZoneSource zones = context.Zones;
        string version = context.Version;
        List<(Segment Segment, int EndIdx)> built = context.Built;
        Drops drops = context.Drops;
        bool[] moving = LabelMotion(gpsFixes, speeds, from, to, options, context.Resume is not null);

        // -1 is "leg" (moving, or stopped for too short a time to be a Stay); 0 and up are Stay numbers.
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

            stayNumber = MarkStays(gpsFixes, group, stopIdx, stopEnd, stayNumber, options, zones);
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
                built.Add((Measure(vesselId, SegmentKind.Stay, gpsFixes, speeds, moving, startIdx, endIdx, options, zones, version), endIdx - 1));
            }
            else if (endIdx - startIdx >= options.MinLegGpsFixes || (context.Resume is not null && startIdx == from))
            {
                // A Leg that runs to the end of the data keeps a checkpoint at a moving GPS fix at least MovingSpan behind the last one (an optimisation, not an exactness guarantee).
                MeasureExtras extras = new()
                {
                    Resume = startIdx == from ? context.Resume : null,
                    SnapshotAt = endIdx == to ? SettledIndex(gpsFixes, moving, startIdx, endIdx, options) : -1,
                };
                Segment leg = Measure(vesselId, SegmentKind.Leg, gpsFixes, speeds, moving, startIdx, endIdx, options, zones, version, extras);
                SegmentCheckpoint? checkpoint = extras.Snapshot ?? (endIdx == to ? extras.Resume?.Checkpoint : null);
                built.Add((checkpoint is null ? leg : leg with { Checkpoint = checkpoint }, endIdx - 1));
            }
            else
            {
                drops.Legs++;
                drops.GpsFixes += endIdx - startIdx;
            }

            startIdx = endIdx;
        }
    }

    // The latest moving GPS fix of the Leg run [from, to) that is older than the last by MovingSpan; -1 if none.
    private static int SettledIndex(IReadOnlyList<GpsFix> gpsFixes, bool[] moving, int from, int to, SegmentOptions options)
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

    // Speed over ground from the GPS fix when it has one, else from the distance over time to the GPS fix before (the first uses the one after).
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
                (GpsFix? earlier, GpsFix? later) = gpsFixIdx > 0 ? (gpsFixes[gpsFixIdx - 1], gpsFixes[gpsFixIdx]) : (gpsFixes[0], gpsFixes[1]);
                speeds[gpsFixIdx] = TrackSimplifier.DistanceMetres(earlier, later) / (later.Time - earlier.Time).TotalSeconds;
            }
        }

        return speeds;
    }

    // Hysteresis: a change of state counts only once the new state has lasted MovingMinutes, and then it counts from where it began.
    // Continuing: the GPS fix before `from` is the settled one of a checkpoint, so the state starts moving with no candidate and a gap is judged against it.
    private static bool[] LabelMotion(IReadOnlyList<GpsFix> gpsFixes, double[] speeds, int from, int to, SegmentOptions options, bool continuing)
    {
        bool[] moving = new bool[gpsFixes.Count];
        double thresholdMps = options.MovingSpeedKn * PositionLogCleaner.MetresPerSecondPerKnot;
        bool isMoving = continuing;
        int candidateIdx = -1;
        for (int gpsFixIdx = from; gpsFixIdx < to; gpsFixIdx++)
        {
            // Tracking was silent. Slower across the gap than MovingSpeedKn means the boat sat still (the GPS fixes either side are
            // stopped, wherever it drifted); otherwise it was underway untracked, so both sides are moving. Neither ends a segment.
            if ((gpsFixIdx > from || continuing) && gpsFixes[gpsFixIdx].Time - gpsFixes[gpsFixIdx - 1].Time > options.Gap)
            {
                double gapSpeedMps = TrackSimplifier.DistanceMetres(gpsFixes[gpsFixIdx - 1], gpsFixes[gpsFixIdx]) / (gpsFixes[gpsFixIdx].Time - gpsFixes[gpsFixIdx - 1].Time).TotalSeconds;
                isMoving = gapSpeedMps > thresholdMps;
                moving[gpsFixIdx - 1] = isMoving;
                moving[gpsFixIdx] = isMoving;
                candidateIdx = -1;
                continue;
            }

            bool fast = speeds[gpsFixIdx] > thresholdMps;
            if (!isMoving)
            {
                if (!fast)
                {
                    candidateIdx = -1;
                    continue;
                }

                candidateIdx = candidateIdx < 0 ? gpsFixIdx : candidateIdx;
                if (gpsFixes[gpsFixIdx].Time - gpsFixes[candidateIdx].Time >= options.MovingSpan)
                {
                    isMoving = true;
                    Array.Fill(moving, true, candidateIdx, gpsFixIdx - candidateIdx + 1);
                    candidateIdx = -1;
                }
            }
            else
            {
                moving[gpsFixIdx] = true;
                if (fast)
                {
                    candidateIdx = -1;
                    continue;
                }

                candidateIdx = candidateIdx < 0 ? gpsFixIdx : candidateIdx;
                if (gpsFixes[gpsFixIdx].Time - gpsFixes[candidateIdx].Time >= options.MovingSpan)
                {
                    isMoving = false;
                    Array.Fill(moving, false, candidateIdx, gpsFixIdx - candidateIdx + 1);
                    candidateIdx = -1;
                }
            }
        }

        return moving;
    }

    // The diameter is the largest distance between any two GPS fixes of the stay (an anchored boat swings round both ways).
    // It is measured within each stretch of unbroken tracking: across a gap the boat is only known to have been slow.
    private static bool FitsDiameter(IReadOnlyList<GpsFix> gpsFixes, SegmentOptions options, int firstIdx, int newIdx)
    {
        for (int gpsFixIdx = newIdx - 1; gpsFixIdx >= firstIdx; gpsFixIdx--)
        {
            if (gpsFixes[gpsFixIdx + 1].Time - gpsFixes[gpsFixIdx].Time > options.Gap)
            {
                break;
            }

            if (TrackSimplifier.DistanceMetres(gpsFixes[gpsFixIdx], gpsFixes[newIdx]) > options.StayDiameterM)
            {
                return false;
            }
        }

        return true;
    }

    // A local 00:00 at or between the two times; closed at both ends, so a stop that ends exactly at midnight spent it.
    internal static bool SpansLocalMidnight(DateTimeOffset start, DateTimeOffset end, TimeZoneInfo zone)
    {
        DateTime firstDay = TimeZoneInfo.ConvertTime(start, zone).Date;
        for (int dayOffset = 0; dayOffset <= 1; dayOffset++)
        {
            DateTimeOffset midnight = LocalMidnightUtc(firstDay.AddDays(dayOffset), zone);
            if (midnight >= start)
            {
                return midnight <= end;
            }
        }

        return false;
    }

    // How many local 00:00s fall at or between the two times (closed at both ends); more than 0 exactly when SpansLocalMidnight is true. S3: one night each.
    internal static int LocalMidnightsBetween(DateTimeOffset start, DateTimeOffset end, TimeZoneInfo zone)
    {
        if (end < start)
        {
            return 0;
        }

        int nights = 0;
        DateTime firstDay = TimeZoneInfo.ConvertTime(start, zone).Date;
        DateTime lastDay = TimeZoneInfo.ConvertTime(end, zone).Date;
        for (DateTime day = firstDay; day <= lastDay.AddDays(1); day = day.AddDays(1))
        {
            DateTimeOffset midnight = LocalMidnightUtc(day, zone);
            if (midnight >= start && midnight <= end)
            {
                nights++;
            }
        }

        return nights;
    }

    // A zone that skips its midnight (some do, on a clock change) starts its day at the first valid time.
    private static DateTimeOffset LocalMidnightUtc(DateTime localDate, TimeZoneInfo zone)
    {
        DateTime local = DateTime.SpecifyKind(localDate, DateTimeKind.Unspecified);
        while (zone.IsInvalidTime(local))
        {
            local = local.AddMinutes(30);
        }

        return new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
    }

    // Li et al. stay points (with a diameter, not a radius from the first GPS fix) inside one stopped stretch [from, to); returns the next free Stay number.
    private static int MarkStays(IReadOnlyList<GpsFix> gpsFixes, int[] group, int from, int to, int stayNumber, SegmentOptions options, ZoneSource zones)
    {
        int anchorIdx = from;
        while (anchorIdx < to)
        {
            int nextIdx = anchorIdx + 1;
            while (nextIdx < to && FitsDiameter(gpsFixes, options, anchorIdx, nextIdx))
            {
                nextIdx++;
            }

            // D1: the midnight is tested in the zone at the candidate's own centre, not in one zone for the whole log.
            if (gpsFixes[nextIdx - 1].Time - gpsFixes[anchorIdx].Time >= options.StayMin
                && SpansLocalMidnight(gpsFixes[anchorIdx].Time, gpsFixes[nextIdx - 1].Time, zones.InfoAt(CentreOf(gpsFixes, anchorIdx, nextIdx))))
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
        IReadOnlyList<GpsFix> gpsFixes,
        double[] speeds,
        bool[] moving,
        int from,
        int to,
        SegmentOptions options,
        ZoneSource zones,
        string version,
        MeasureExtras? extras = null)
    {
        // A resumed Leg carries on from its checkpoint: the sums start there, in the same order a Rebuild adds them, and its start is the stored one.
        SegmentCheckpoint? seed = extras?.Resume?.Checkpoint;
        Segment? origin = extras?.Resume?.Leg;
        GpsFix last = gpsFixes[to - 1];
        GeoPoint startPosition = origin?.StartPosition ?? new GeoPoint(gpsFixes[from].Latitude, gpsFixes[from].Longitude);
        DateTimeOffset startTime = origin?.Start ?? gpsFixes[from].Time.ToUniversalTime();
        double distance = seed?.DistanceM ?? 0, movingSeconds = seed?.MovingSeconds ?? 0, stoppedSeconds = seed?.StoppedSeconds ?? 0;
        double gapSeconds = seed?.GapSeconds ?? 0, maxSog = seed?.MaxSogMps ?? 0, east = seed?.East ?? 0, north = seed?.North ?? 0;
        int gapCount = seed?.GapCount ?? 0;
        int snapshotAt = extras?.SnapshotAt ?? -1;
        for (int gpsFixIdx = from; gpsFixIdx < to; gpsFixIdx++)
        {
            if (gpsFixIdx - 1 == snapshotAt && snapshotAt >= from)
            {
                extras!.Snapshot = Snapshot(gpsFixes[snapshotAt], version, (seed?.GpsFixes ?? 0) + snapshotAt - from + 1, distance, movingSeconds, stoppedSeconds, gapCount, gapSeconds, maxSog, east, north);
            }

            maxSog = Math.Max(maxSog, speeds[gpsFixIdx]);
            if (gpsFixIdx == from && seed is null)
            {
                continue;
            }

            double step = TrackSimplifier.DistanceMetres(gpsFixes[gpsFixIdx - 1], gpsFixes[gpsFixIdx]);
            double seconds = (gpsFixes[gpsFixIdx].Time - gpsFixes[gpsFixIdx - 1].Time).TotalSeconds;
            if (gpsFixes[gpsFixIdx].Time - gpsFixes[gpsFixIdx - 1].Time > options.Gap)
            {
                // No position is invented: the straight line across a gap is neither distance nor course.
                gapCount++;
                gapSeconds += seconds;
                continue;
            }

            distance += step;
            if (kind == SegmentKind.Leg && moving[gpsFixIdx])
            {
                movingSeconds += seconds;
            }
            else
            {
                stoppedSeconds += seconds;
            }

            double bearing = BearingRadians(gpsFixes[gpsFixIdx - 1], gpsFixes[gpsFixIdx]);
            east += step * Math.Sin(bearing);
            north += step * Math.Cos(bearing);
        }

        double activeSeconds = movingSeconds + stoppedSeconds;
        double? course = kind == SegmentKind.Leg && Math.Sqrt(east * east + north * north) > 1e-6
            ? (Math.Atan2(east, north) * 180 / Math.PI + 360) % 360
            : null;
        Segment segment = new(
            vesselId,
            kind,
            startTime,
            last.Time.ToUniversalTime(),
            startPosition,
            new GeoPoint(last.Latitude, last.Longitude),
            (seed?.GpsFixes ?? 0) + to - from,
            distance,
            TrackSimplifier.DistanceMetres(startPosition.Latitude, startPosition.Longitude, last.Latitude, last.Longitude),
            movingSeconds,
            stoppedSeconds,
            kind == SegmentKind.Leg && activeSeconds > 0 ? distance / activeSeconds : null,
            kind == SegmentKind.Leg ? maxSog : null,
            course,
            gapCount,
            gapSeconds,
            false,
            version);
        if (kind == SegmentKind.Leg)
        {
            return segment with
            {
                StartTimeZone = zones.IdAt(segment.StartPosition),
                EndTimeZone = zones.IdAt(segment.EndPosition),
                StartCountry = zones.CountryAt(segment.StartPosition),
                EndCountry = zones.CountryAt(segment.EndPosition),
            };
        }

        GeoPoint centre = CentreOf(gpsFixes, from, to);
        string? stayZone = zones.IdAt(centre);
        double radius = 0.0;
        for (int gpsFixIdx = from; gpsFixIdx < to; gpsFixIdx++)
        {
            radius = Math.Max(radius, TrackSimplifier.DistanceMetres(centre.Latitude, centre.Longitude, gpsFixes[gpsFixIdx].Latitude, gpsFixes[gpsFixIdx].Longitude));
        }

        string? stayCountry = zones.CountryAt(centre);
        Segment stay = segment with { Centre = centre, RadiusM = radius, StartTimeZone = stayZone, EndTimeZone = stayZone, StartCountry = stayCountry, EndCountry = stayCountry };
        (StayKind guessedKind, StayKindSource guessedSource) = StayKindDetector.Guess(stay);
        return stay with { StayKind = guessedKind, StayKindSource = guessedSource };
    }

    private static SegmentCheckpoint Snapshot(
        GpsFix gpsFix, string rules, int count, double distance, double movingSeconds, double stoppedSeconds, int gapCount, double gapSeconds, double maxSog, double east, double north) =>
        new(rules, gpsFix.Time.ToUniversalTime(), gpsFix.Latitude, gpsFix.Longitude, count, distance, movingSeconds, stoppedSeconds, gapCount, gapSeconds, maxSog, east, north);

    // The mean of unit vectors, so a stay either side of the antimeridian still has a sensible centre.
    private static GeoPoint CentreOf(IReadOnlyList<GpsFix> gpsFixes, int from, int to)
    {
        double x = 0, y = 0, z = 0;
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
            : new GeoPoint(Math.Atan2(z, Math.Sqrt(x * x + y * y)) * 180 / Math.PI, Math.Atan2(y, x) * 180 / Math.PI);
    }

    private static double BearingRadians(GpsFix from, GpsFix to)
    {
        double fromLat = from.Latitude * Math.PI / 180;
        double toLat = to.Latitude * Math.PI / 180;
        double deltaLon = (to.Longitude - from.Longitude) * Math.PI / 180;
        return Math.Atan2(
            Math.Sin(deltaLon) * Math.Cos(toLat),
            Math.Cos(fromLat) * Math.Sin(toLat) - Math.Sin(fromLat) * Math.Cos(toLat) * Math.Cos(deltaLon));
    }

    // The zone the lookup finds at a position, stored on the segment; null when it cannot say. The fallback is used for the midnight test only, never stored as if it had been found.
    private sealed class ZoneSource(IPositionZones lookup, IPositionCountries countries, string fallbackId)
    {
        // S2: a country is coarse location, stored on the segment and never in a public answer.
        public string? CountryAt(GeoPoint point) => SegmentCountries.OrNull(countries.CountryAt(point.Latitude, point.Longitude));

        public string? IdAt(GeoPoint point) => lookup.ZoneIdAt(point.Latitude, point.Longitude) is { } id && SegmentZones.Find(id) is not null ? id : null;

        public TimeZoneInfo InfoAt(GeoPoint point) => SegmentZones.Find(IdAt(point)) ?? SegmentZones.Find(fallbackId) ?? TimeZoneInfo.Utc;
    }

    private sealed record ResumeInfo(Segment Leg, SegmentCheckpoint Checkpoint);

    private sealed class RunContext(SegmentOptions options, ZoneSource zones, string version, ResumeInfo? resume, List<(Segment Segment, int EndIdx)> built, Drops drops)
    {
        public SegmentOptions Options { get; } = options;

        public ZoneSource Zones { get; } = zones;

        public string Version { get; } = version;

        public ResumeInfo? Resume { get; } = resume;

        public List<(Segment Segment, int EndIdx)> Built { get; } = built;

        public Drops Drops { get; } = drops;
    }

    private sealed class MeasureExtras
    {
        public ResumeInfo? Resume { get; init; }

        public int SnapshotAt { get; init; } = -1;

        public SegmentCheckpoint? Snapshot { get; set; }
    }

    private sealed class Drops
    {
        public int Legs { get; set; }

        public int GpsFixes { get; set; }
    }
}
