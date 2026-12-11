/*
 * Module Name
 *
 *      PublicPassagesBuilder.cs
 *
 * Abstract
 *
 *      Picks the legs the public may see (S3, S9), safety-critical for privacy: a leg is public only if it ended by the
 *      cutoff, is not the latest leg, and did not end within the hold-back distance of the NEWEST FIX (the feed may be
 *      stale, so the clock is no reference). Each public leg is simplified to a capped number of points. Nothing about any
 *      other fix leaves this class. Pure: no I/O, no clock. Rules and limits: docs/guides/public-passages.md.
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
    int ZonePiecesDropped);

public static class PublicPassagesBuilder
{
    // Per passage; the simplify tolerance doubles from 20 m until a leg fits.
    public const int MaxPointsPerPassage = 100;

    // The newest passages are kept; with 100 points each the stored document stays well under 1 MB.
    public const int MaxPassages = 100;

    public const double StartToleranceM = 20;

    public static PublicPassagesResult Build(PublicPassagesRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var inRange = request.Fixes.Where(fix => fix.Valid && fix.Time >= request.Since).OrderBy(fix => fix.Time).ToList();
        var newest = inRange.Count == 0 ? null : inRange[^1];
        if (newest is null)
        {
            return Empty;
        }

        var legs = request.LegSplitter(inRange);
        var real = legs.Where(leg => leg.Count >= 2).ToList();
        var droppedShort = legs.Count - real.Count;

        // The leg that ends last among the real ones is the one the boat is on or has just finished.
        var latest = real.Count == 0 ? null : real.MaxBy(leg => leg[^1].Time);
        var holdBackM = request.HoldBackNm * LifetimeStatsCalculator.MetresPerNauticalMile;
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
            else if (NearNewest(leg[^1], newest, holdBackM))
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
        int zoneRemoved = 0, zoneDropped = 0;
        foreach (var leg in candidates)
        {
            foreach (var piece in TrimZones(leg, request.Zones, ref zoneRemoved, ref zoneDropped))
            {
                // A piece that now ends where the leg entered a zone can be close to the newest fix even if the leg's end was not.
                if (NearNewest(piece[^1], newest, holdBackM))
                {
                    nearLatest++;
                }
                else
                {
                    passages.Add(ToPassage(piece));
                }
            }
        }

        var droppedOldest = Math.Max(0, passages.Count - MaxPassages);
        return new PublicPassagesResult(
            [.. passages.Skip(droppedOldest)], legs.Count, tooRecent, latestLeg, nearLatest, droppedShort, droppedOldest, zoneRemoved, zoneDropped);
    }

    private static bool NearNewest(PositionFix end, PositionFix newest, double holdBackM) =>
        TrackSimplifier.DistanceMetres(end, newest) <= holdBackM;

    // Drops each fix inside a zone and splits the leg where fixes were dropped: the pieces are never joined across a zone,
    // because a straight line would draw the boat through it. A piece of fewer than two points is not a track.
    private static List<IReadOnlyList<PositionFix>> TrimZones(
        IReadOnlyList<PositionFix> leg, IReadOnlyList<PrivacyZoneArea> zones, ref int removed, ref int droppedPieces)
    {
        if (zones.Count == 0)
        {
            return [leg];
        }

        var pieces = new List<IReadOnlyList<PositionFix>>();
        var current = new List<PositionFix>();
        void Close(ref int dropped)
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

        foreach (var fix in leg)
        {
            if (InsideAny(fix, zones))
            {
                removed++;
                Close(ref droppedPieces);
            }
            else
            {
                current.Add(fix);
            }
        }

        Close(ref droppedPieces);
        return pieces;
    }

    private static bool InsideAny(PositionFix fix, IReadOnlyList<PrivacyZoneArea> zones) =>
        zones.Any(zone => TrackSimplifier.DistanceMetres(fix.Latitude, fix.Longitude, zone.Latitude, zone.Longitude)
            <= zone.RadiusNm * LifetimeStatsCalculator.MetresPerNauticalMile);

    private static PublicPassagesResult Empty { get; } = new([], 0, 0, 0, 0, 0, 0, 0, 0);

    private static PublicPassage ToPassage(IReadOnlyList<PositionFix> leg)
    {
        var kept = leg;
        for (var toleranceM = StartToleranceM; ; toleranceM *= 2)
        {
            kept = TrackSimplifier.Simplify(leg, toleranceM);
            if (kept.Count <= MaxPointsPerPassage || toleranceM > 1_000_000)
            {
                break;
            }
        }

        // Only a time and a position leave: no fix id, source or altitude.
        return new PublicPassage(
            leg[0].Time.ToUniversalTime(),
            leg[^1].Time.ToUniversalTime(),
            Math.Round(TrackSimplifier.LengthMetres(leg)),
            [.. kept.Select(fix => new PublicPoint(fix.Time.ToUniversalTime(), fix.Latitude, fix.Longitude))]);
    }
}
