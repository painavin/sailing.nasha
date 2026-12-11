/*
 * Module Name
 *
 *      PublicPassagesBuilder.cs
 *
 * Abstract
 *
 *      Picks the legs the public may see (S3, S4, S9), safety-critical for privacy. The legs are the stored Leg segments of the
 *      passage log, each with its cleaned line. A leg is public only if it is closed, ended by the cutoff, is not the latest leg,
 *      and no point or straight run of it is within the hold-back distance of the latest leg, of any fix newer than the cutoff
 *      or of the newest fix (the segments may be stale, so the newest fix, not the clock, is the reference). Privacy zones are
 *      cut out of the line by geometry (ZoneClipper) and checked again after simplification and rounding. Each public passage is
 *      capped in points. Nothing about any other fix leaves this class. Pure: no I/O, no clock. Rules and limits:
 *      docs/guides/public-passages.md.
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

// A stored Leg segment and its line: the cleaned fixes from Start to End, oldest first. Open means the segment is still
// growing; it is never public.
public sealed record PublicLeg(DateTimeOffset Start, DateTimeOffset End, bool Open, IReadOnlyList<PositionFix> Line);

public sealed class PublicPassagesRequest(IReadOnlyList<PublicLeg> legs, IReadOnlyList<PositionFix> referenceFixes, DateTimeOffset since, DateTimeOffset cutoff)
{
    public IReadOnlyList<PublicLeg> Legs { get; } = legs ?? throw new ArgumentNullException(nameof(legs));

    // The newest fix of the store and every fix newer than the cutoff, read separately from the segments (fixes dated ahead of
    // the clock included: their position still holds legs back). Older fixes in it are ignored.
    public IReadOnlyList<PositionFix> ReferenceFixes { get; } = referenceFixes ?? throw new ArgumentNullException(nameof(referenceFixes));

    public DateTimeOffset Since { get; } = since;

    // Now minus the public delay. A leg is public only if it ended at or before this.
    public DateTimeOffset Cutoff { get; } = cutoff;

    // The clock. A fix or leg dated more than PublicPassagesBuilder.FutureTolerance after it has no trusted time and only its
    // position counts. Null means there is no clock to check against (tests, a replay).
    public DateTimeOffset? Now { get; init; }

    public double HoldBackNm { get; init; } = PublicTrackingOptions.DefaultHoldBackNm;

    // S4: everything inside any of these (plus the safety margin) is cut out. Empty means no zones.
    public IReadOnlyList<PrivacyZoneArea> Zones { get; init; } = [];
}

// A circle, great-circle radius in nautical miles; a fix exactly on the edge counts as inside.
public sealed record PrivacyZoneArea(double Latitude, double Longitude, double RadiusNm);

// Counts only, so a run can say why legs were held back without saying where anything is.
public sealed record PublicPassagesResult(
    IReadOnlyList<PublicPassage> Passages,
    int LegsFound,
    int WithheldTooRecent,
    int WithheldLatest,
    int WithheldNearLatestFix,
    int DroppedTooShort,
    int DroppedOldest,
    int ZoneFixesRemoved,
    int ZonePiecesDropped)
{
    // Runs cut at a zone's edge (each cut is one new vertex on the edge).
    public int ZoneSegmentSplits { get; init; }

    public int IgnoredFutureFixes { get; init; }

    // Legs cut at an impossible speed or at the antimeridian.
    public int ImplausibleSplits { get; init; }
}

public static class PublicPassagesBuilder
{
    // Per passage; the simplify tolerance doubles from 20 m until a leg fits.
    public const int MaxPointsPerPassage = 100;

    // The newest passages are kept; with 100 points each the stored document stays well under 1 MB.
    public const int MaxPassages = 100;

    public const double StartToleranceM = 20;

    // A fix dated further ahead of the clock than this has no trusted time: a real device clock is a little off, a glitch is not.
    public static readonly TimeSpan FutureTolerance = TimeSpan.FromMinutes(15);

    // The zone is cut at its radius plus this: the check on a drawn line is on the great-circle arc, the map draws a straight
    // lon/lat line, and positions go out rounded to about 11 m (about 0.16 nm at 60 N over 50 nm, with room).
    public const double ZoneSegmentMarginNm = 0.2;

    // Faster between two fixes than any boat goes: a glitch. Only guards the geometry (no line is drawn through a jump);
    // it is not a speed filter on the data and is not used for anything else.
    public const double MaxPlausibleSpeedKnots = 40;

    // Fixes this close at the same time are not an impossible speed.
    private const double MinStepMetres = 25;

    private const int OutputDecimals = 4;

    public static PublicPassagesResult Build(PublicPassagesRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var holdBackM = request.HoldBackNm * LifetimeStatsCalculator.MetresPerNauticalMile;
        var trusted = request.Now is { } clock ? clock + FutureTolerance : DateTimeOffset.MaxValue;

        // The reference fixes: where the boat may be. A fix dated ahead has an untrusted time but its position still counts.
        var recent = request.ReferenceFixes.Where(fix => fix.Valid).OrderBy(fix => fix.Time).ToList();
        var ignoredFuture = recent.Count(fix => fix.Time > trusted);
        var references = new List<PositionFix>(recent.Where(fix => fix.Time > request.Cutoff));
        if (recent.LastOrDefault(fix => fix.Time <= trusted) is { } newest)
        {
            references.Add(newest);
        }

        var legs = request.Legs
            .Select(leg => new LegLine(leg, [.. leg.Line.Where(fix => fix.Valid && fix.Time >= request.Since).OrderBy(fix => fix.Time)]))
            .ToList();
        var real = legs.Where(item => item.Line.Count >= 2).ToList();
        var droppedShort = legs.Count - real.Count;

        // The leg that ends last (with a trusted time) is the one the boat is on or has just finished.
        var latest = real.Where(item => item.End <= trusted).MaxBy(item => item.End);
        foreach (var item in real)
        {
            // The leg the boat is on, a leg that is still growing and a leg with an untrusted time all say where it may be.
            if (ReferenceEquals(item, latest) || item.Leg.Open || item.End > trusted)
            {
                references.AddRange(item.Line);
            }
        }

        var candidates = new List<List<PositionFix>>();
        int tooRecent = 0, latestLeg = 0, nearLatest = 0;
        foreach (var item in real)
        {
            if (ReferenceEquals(item, latest) || item.Leg.Open)
            {
                latestLeg++;
            }
            else if (item.End > request.Cutoff)
            {
                tooRecent++;
            }
            else if (NearAny(item.Line, references, holdBackM))
            {
                nearLatest++;
            }
            else
            {
                candidates.Add(item.Line);
            }
        }

        var passages = new List<PublicPassage>();
        var counts = new ZoneClipCounts();
        int jumpSplits = 0;
        foreach (var candidate in candidates)
        {
            foreach (var leg in SplitImplausible(candidate, ref jumpSplits))
            {
                foreach (var piece in ZoneClipper.Clip(leg, request.Zones, counts))
                {
                    passages.AddRange(ToPassages(piece, request.Zones, counts));
                }
            }
        }

        var droppedOldest = Math.Max(0, passages.Count - MaxPassages);
        return new PublicPassagesResult(
            [.. passages.Skip(droppedOldest)], legs.Count, tooRecent, latestLeg, nearLatest, droppedShort, droppedOldest, counts.Removed, counts.Dropped)
        {
            ZoneSegmentSplits = counts.Cuts,
            ImplausibleSplits = jumpSplits,
            IgnoredFutureFixes = ignoredFuture,
        };
    }

    // The segment's end, or its last fix if that is later: never trust the end to be the earlier of the two.
    private sealed record LegLine(PublicLeg Leg, List<PositionFix> Line)
    {
        public DateTimeOffset End => Leg.End > Line[^1].Time ? Leg.End : Line[^1].Time;
    }

    // True if any point of the leg, or any straight run between two of its fixes, is within the distance of any reference: a
    // long run (a silent gap) can pass a boat that is far from both of its ends.
    private static bool NearAny(IReadOnlyList<PositionFix> leg, List<PositionFix> references, double holdBackM)
    {
        for (var pointIdx = 0; pointIdx < leg.Count; pointIdx++)
        {
            foreach (var reference in references)
            {
                if (TrackSimplifier.DistanceMetres(leg[pointIdx], reference) <= holdBackM)
                {
                    return true;
                }

                if (pointIdx > 0
                    && ArcDistance.ToPointMetres(leg[pointIdx - 1].Latitude, leg[pointIdx - 1].Longitude, leg[pointIdx].Latitude, leg[pointIdx].Longitude, reference.Latitude, reference.Longitude) <= holdBackM)
                {
                    return true;
                }
            }
        }

        return false;
    }

    // Cuts a leg where two fixes imply an impossible speed or sit either side of the antimeridian (a line between them
    // would be drawn across the whole map). Pieces of fewer than two points are dropped.
    private static List<IReadOnlyList<PositionFix>> SplitImplausible(IReadOnlyList<PositionFix> leg, ref int splits)
    {
        var pieces = new List<IReadOnlyList<PositionFix>>();
        var current = new List<PositionFix>();
        foreach (var fix in leg)
        {
            if (current.Count > 0 && Implausible(current[^1], fix))
            {
                splits++;
                if (current.Count >= 2)
                {
                    pieces.Add([.. current]);
                }

                current.Clear();
            }

            current.Add(fix);
        }

        if (current.Count >= 2)
        {
            pieces.Add([.. current]);
        }

        return pieces;
    }

    private static bool Implausible(PositionFix from, PositionFix to)
    {
        if (Math.Abs(to.Longitude - from.Longitude) > 180)
        {
            return true;
        }

        var metres = TrackSimplifier.DistanceMetres(from, to);
        var hours = (to.Time - from.Time).TotalHours;
        return hours <= 0
            ? metres > MinStepMetres
            : metres / LifetimeStatsCalculator.MetresPerNauticalMile / hours > MaxPlausibleSpeedKnots;
    }

    // Simplifies a piece to the cap, then clips the simplified line again: a chord can cut across the edge of a track that hugs
    // it. The parts are rounded and checked a last time; a part that fails is dropped, never published.
    private static List<PublicPassage> ToPassages(IReadOnlyList<PositionFix> piece, IReadOnlyList<PrivacyZoneArea> zones, ZoneClipCounts counts)
    {
        List<List<PositionFix>> parts;
        var again = new ZoneClipCounts();
        for (var toleranceM = StartToleranceM; ; toleranceM *= 2)
        {
            again = new ZoneClipCounts();
            var kept = TrackSimplifier.Simplify(piece, toleranceM);
            parts = ZoneClipper.Clip(kept, zones, again);
            if (parts.All(part => part.Count <= MaxPointsPerPassage) || toleranceM > 1_000_000)
            {
                break;
            }
        }

        counts.Removed += again.Removed;
        counts.Cuts += again.Cuts;
        counts.Dropped += again.Dropped;

        // The length of the whole piece when nothing was cut again; otherwise of the part.
        var whole = parts.Count == 1 && !again.Touched;
        var passages = new List<PublicPassage>();
        foreach (var part in parts)
        {
            // Only a time and a position leave: no fix id, source or altitude. Whole seconds and 4 decimals, no jitter.
            var points = part.Select(fix => new PublicPoint(ToSeconds(fix.Time), Math.Round(fix.Latitude, OutputDecimals), Math.Round(fix.Longitude, OutputDecimals))).ToList();
            if (!ZoneClipper.StaysClear([.. points.Select(point => (point.Latitude, point.Longitude))], zones))
            {
                counts.Dropped++;
                continue;
            }

            passages.Add(new PublicPassage(points[0].Time, points[^1].Time, Math.Round(TrackSimplifier.LengthMetres(whole ? piece : part)), points));
        }

        return passages;
    }

    private static DateTimeOffset ToSeconds(DateTimeOffset time)
    {
        var utc = time.ToUniversalTime();
        return new DateTimeOffset(utc.Year, utc.Month, utc.Day, utc.Hour, utc.Minute, utc.Second, TimeSpan.Zero);
    }
}
