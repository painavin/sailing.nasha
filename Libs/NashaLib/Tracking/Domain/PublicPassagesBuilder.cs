/*
 * Module Name
 *
 *      PublicPassagesBuilder.cs
 *
 * Abstract
 *
 *      Picks the legs the public may see (S3, S4, S9), safety-critical for privacy. A leg is public only if it ended by the
 *      cutoff, is not the latest leg, and no point of it is within the hold-back distance of the latest leg, of any fix
 *      newer than the cutoff, or of the newest fix (the feed may be stale, so the clock is no reference; fixes dated in the
 *      future are ignored). Privacy zones are trimmed out of the raw fixes, and neither a drawn segment nor a simplified
 *      chord may cross one. Each public leg is capped in points. Nothing about any other fix leaves this class. Pure: no
 *      I/O, no clock. Rules and limits: docs/guides/public-passages.md.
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

// Fixes are oldest first (IFixStore's order) and must include those after the cutoff: a leg that is still going on has to
// be seen whole to be withheld, never cut at the cutoff and published.
public sealed class PublicPassagesRequest(IReadOnlyList<PositionFix> fixes, DateTimeOffset since, DateTimeOffset cutoff)
{
    public IReadOnlyList<PositionFix> Fixes { get; } = fixes ?? throw new ArgumentNullException(nameof(fixes));

    public DateTimeOffset Since { get; } = since;

    // Now minus the public delay. A leg is public only if it ended at or before this.
    public DateTimeOffset Cutoff { get; } = cutoff;

    // The clock. A fix dated more than PublicPassagesBuilder.FutureTolerance after it is a device glitch and is ignored.
    // Null means there is no clock to check against (tests, a replay).
    public DateTimeOffset? Now { get; init; }

    public double HoldBackNm { get; init; } = PublicTrackingOptions.DefaultHoldBackNm;

    public LegSplitter LegSplitter { get; init; } = LifetimeStatsCalculator.PlaceholderSplit;

    // S4: every fix inside any of these is dropped before anything else is done with the leg. Empty means no zones.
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
    // A drawn segment or a simplified chord that would have crossed a zone, so the piece was cut there.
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

    // A fix dated further ahead of the clock than this is ignored: a real device clock is a little off, a glitch is not.
    public static readonly TimeSpan FutureTolerance = TimeSpan.FromMinutes(15);

    // The zone check on a drawn line is on the great-circle arc, the map draws a straight lon/lat line, and positions go out
    // rounded to about 11 m: this much extra radius covers the difference (about 0.16 nm at 60 N over 50 nm) with room.
    public const double ZoneSegmentMarginNm = 0.2;

    // Faster between two fixes than any boat goes: a glitch. Only guards the geometry (no line is drawn through a jump);
    // it is not a speed filter on the data and is not used for anything else.
    public const double MaxPlausibleSpeedKnots = 40;

    public static PublicPassagesResult Build(PublicPassagesRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var valid = request.Fixes.Where(fix => fix.Valid && fix.Time >= request.Since).OrderBy(fix => fix.Time).ToList();
        var inRange = request.Now is { } now ? valid.Where(fix => fix.Time <= now + FutureTolerance).ToList() : valid;
        var ignoredFuture = valid.Count - inRange.Count;
        // Their time is not trusted (no leg, no newest), but where they say the boat is still holds legs back.
        var futurePositions = request.Now is { } clock ? valid.Where(fix => fix.Time > clock + FutureTolerance).ToList() : [];
        if (inRange.Count == 0)
        {
            return Empty with { IgnoredFutureFixes = ignoredFuture };
        }


        var legs = request.LegSplitter(inRange);
        var real = legs.Where(leg => leg.Count >= 2).ToList();
        var droppedShort = legs.Count - real.Count;

        // The leg that ends last among the real ones is the one the boat is on or has just finished.
        var latest = real.Count == 0 ? null : real.MaxBy(leg => leg[^1].Time);
        var holdBackM = request.HoldBackNm * LifetimeStatsCalculator.MetresPerNauticalMile;

        // Where the boat is or may be: the latest leg, every fix newer than the cutoff, and the newest fix whatever it is
        // (a lone ping, or a glitch, can be the newest). A leg is held back if any point of it is near any of these.
        var references = new List<PositionFix>(latest ?? []);
        references.AddRange(inRange.Where(fix => fix.Time > request.Cutoff));
        references.Add(inRange[^1]);
        references.AddRange(futurePositions);

        var candidates = new List<IReadOnlyList<PositionFix>>();
        int tooRecent = 0, latestLeg = 0, nearLatest = 0;
        foreach (var leg in real)
        {
            if (ReferenceEquals(leg, latest))
            {
                latestLeg++;
            }
            else if (leg[^1].Time > request.Cutoff)
            {
                tooRecent++;
            }
            else if (NearAny(leg, references, holdBackM))
            {
                nearLatest++;
            }
            else
            {
                candidates.Add(leg);
            }
        }

        // S4: trim the zones out of the raw fixes first, so a simplified vertex can never land inside one.
        var passages = new List<PublicPassage>();
        int zoneRemoved = 0, zoneDropped = 0, zoneSplits = 0;
        int jumpSplits = 0;
        foreach (var candidate in candidates)
        {
            foreach (var leg in SplitImplausible(candidate, ref jumpSplits))
            {
                foreach (var piece in TrimZones(leg, request.Zones, ref zoneRemoved, ref zoneDropped, ref zoneSplits))
                {
                    passages.AddRange(ToPassages(piece, request.Zones, ref zoneSplits, ref zoneDropped));
                }
            }
        }

        var droppedOldest = Math.Max(0, passages.Count - MaxPassages);
        return new PublicPassagesResult(
            [.. passages.Skip(droppedOldest)], legs.Count, tooRecent, latestLeg, nearLatest, droppedShort, droppedOldest, zoneRemoved, zoneDropped)
        {
            ZoneSegmentSplits = zoneSplits,
            ImplausibleSplits = jumpSplits,
            IgnoredFutureFixes = ignoredFuture,
        };
    }

    private static PublicPassagesResult Empty { get; } = new([], 0, 0, 0, 0, 0, 0, 0, 0);

    // True if any point of the leg, or any straight run between two of its fixes, is within the distance of any reference: a
    // long run can pass a boat that is far from both of its ends.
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
            ? metres > LifetimeStatsCalculator.MinStepMetres
            : metres / LifetimeStatsCalculator.MetresPerNauticalMile / hours > MaxPlausibleSpeedKnots;
    }

    // Drops each fix inside a zone and cuts the leg there; also cuts between two fixes whose straight line passes through a
    // zone with none of them inside. The pieces are never joined: a straight line would draw the boat through the zone. A
    // piece of fewer than two points is not a track.
    private static List<IReadOnlyList<PositionFix>> TrimZones(
        IReadOnlyList<PositionFix> leg, IReadOnlyList<PrivacyZoneArea> zones, ref int removed, ref int droppedPieces, ref int segmentSplits)
    {
        if (zones.Count == 0)
        {
            return [leg];
        }

        var pieces = new List<IReadOnlyList<PositionFix>>();
        var current = new List<PositionFix>();
        var dropped = 0;
        void Close()
        {
            if (current.Count >= 2)
            {
                pieces.Add([.. current]);
            }
            else if (current.Count == 1)
            {
                dropped++;
            }

            current.Clear();
        }

        var removedHere = 0;
        var splitsHere = 0;
        foreach (var fix in leg)
        {
            if (InsideAny(fix, zones))
            {
                removedHere++;
                Close();
                continue;
            }

            if (current.Count > 0 && Crosses(current[^1], fix, zones))
            {
                splitsHere++;
                Close();
            }

            current.Add(fix);
        }

        Close();
        removed += removedHere;
        droppedPieces += dropped;
        segmentSplits += splitsHere;
        return pieces;
    }

    private static bool InsideAny(PositionFix fix, IReadOnlyList<PrivacyZoneArea> zones) =>
        zones.Any(zone => TrackSimplifier.DistanceMetres(fix.Latitude, fix.Longitude, zone.Latitude, zone.Longitude)
            <= zone.RadiusNm * LifetimeStatsCalculator.MetresPerNauticalMile);

    // True when the straight run from one fix to the next touches any zone, with the margin for how the map draws it.
    private static bool Crosses(PositionFix from, PositionFix to, IReadOnlyList<PrivacyZoneArea> zones) =>
        zones.Any(zone => ArcDistance.ToPointMetres(from.Latitude, from.Longitude, to.Latitude, to.Longitude, zone.Latitude, zone.Longitude)
            <= (zone.RadiusNm + ZoneSegmentMarginNm) * LifetimeStatsCalculator.MetresPerNauticalMile);

    // Simplifies a piece to the cap, then puts back the fixes under any chord that would cross a zone (or cuts there); cuts it wherever a simplified chord would cross a zone (Douglas-Peucker can draw a
    // chord across the edge of a track that hugs it). A cut piece's length is the sum of its chords.
    private static List<PositionFix> RestoreCrossedChords(IReadOnlyList<PositionFix> piece, IReadOnlyList<PositionFix> kept, IReadOnlyList<PrivacyZoneArea> zones)
    {
        var result = new List<PositionFix>(kept.Count);
        var pieceIdx = 0;
        for (var keptIdx = 0; keptIdx < kept.Count; keptIdx++)
        {
            while (pieceIdx < piece.Count && !ReferenceEquals(piece[pieceIdx], kept[keptIdx]))
            {
                pieceIdx++;
            }

            if (keptIdx > 0 && Crosses(kept[keptIdx - 1], kept[keptIdx], zones))
            {
                // Everything strictly between the two kept fixes in the original piece.
                var previousIdx = pieceIdx - 1;
                while (previousIdx >= 0 && !ReferenceEquals(piece[previousIdx], kept[keptIdx - 1]))
                {
                    previousIdx--;
                }

                for (var betweenIdx = previousIdx + 1; betweenIdx < pieceIdx; betweenIdx++)
                {
                    result.Add(piece[betweenIdx]);
                }
            }

            result.Add(kept[keptIdx]);
        }

        return result;
    }

    private static List<PublicPassage> ToPassages(IReadOnlyList<PositionFix> piece, IReadOnlyList<PrivacyZoneArea> zones, ref int segmentSplits, ref int droppedPieces)
    {
        var kept = piece;
        for (var toleranceM = StartToleranceM; ; toleranceM *= 2)
        {
            kept = TrackSimplifier.Simplify(piece, toleranceM);
            if (kept.Count <= MaxPointsPerPassage || toleranceM > 1_000_000)
            {
                break;
            }
        }

        // A chord that would cross a zone gets its original fixes back (none of the original steps crosses one, TrimZones saw to
        // that); if that would exceed the point cap, the piece is cut at the chord instead.
        if (zones.Count > 0)
        {
            var restored = RestoreCrossedChords(piece, kept, zones);
            if (restored.Count <= MaxPointsPerPassage)
            {
                kept = restored;
            }
        }

        var parts = new List<IReadOnlyList<PositionFix>>();
        var current = new List<PositionFix>();
        var splits = 0;
        var dropped = 0;
        void Close()
        {
            if (current.Count >= 2)
            {
                parts.Add([.. current]);
            }
            else if (current.Count == 1)
            {
                dropped++;
            }

            current.Clear();
        }

        foreach (var fix in kept)
        {
            if (current.Count > 0 && zones.Count > 0 && Crosses(current[^1], fix, zones))
            {
                splits++;
                Close();
            }

            current.Add(fix);
        }

        Close();
        segmentSplits += splits;
        droppedPieces += dropped;

        // Only a time and a position leave: no fix id, source or altitude.
        return [.. parts.Select(part => new PublicPassage(
            part[0].Time.ToUniversalTime(),
            part[^1].Time.ToUniversalTime(),
            Math.Round(TrackSimplifier.LengthMetres(splits == 0 ? piece : part)),
            [.. part.Select(fix => new PublicPoint(fix.Time.ToUniversalTime(), fix.Latitude, fix.Longitude))]))];
    }
}
