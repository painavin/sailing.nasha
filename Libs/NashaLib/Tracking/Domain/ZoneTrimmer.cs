/*
 * Module Name
 *
 *      ZoneTrimmer.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-privacy.md section 6
 *
 * Abstract
 *
 *      Trims privacy zones out of a line using only real GPS fixes: a GPS fix
 *      inside a zone's radius plus the safety margin is dropped, and a piece
 *      ends at the last GPS fix outside and the next starts at the first
 *      GPS fix outside. A straight run between two kept GPS fixes that passes
 *      through a zone also splits the piece. No point is ever invented,
 *      interpolated or jittered. Pure.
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

// What a trim did, as counts only.
internal sealed class ZoneTrimCounts
{
    public int Removed { get; set; }

    public int Splits { get; set; }

    public int Dropped { get; set; }
}

internal static class ZoneTrimmer
{
    // Pieces of two or more GPS fixes, in order. A piece of one GPS fix is
    // dropped and counted.
    public static List<List<GpsFix>> Trim(
        IReadOnlyList<GpsFix> line,
        IReadOnlyList<PrivacyZoneArea> zones,
        ZoneTrimCounts counts
    )
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(zones);
        ArgumentNullException.ThrowIfNull(counts);

        List<List<GpsFix>> pieces = new();
        List<GpsFix> current = new();
        void Close()
        {
            if (current.Count >= 2)
            {
                pieces.Add(current);
            }
            else if (current.Count == 1)
            {
                counts.Dropped++;
            }

            current = [];
        }

        foreach (GpsFix gpsFix in line)
        {
            if (
                zones.Any(zone =>
                    Within(zone, gpsFix.Latitude, gpsFix.Longitude)
                )
            )
            {
                counts.Removed++;
                Close();
                continue;
            }

            if (current.Count > 0 && RunHitsAZone(current[^1], gpsFix, zones))
            {
                counts.Splits++;
                Close();
            }

            current.Add(gpsFix);
        }

        Close();
        return pieces;
    }

    // A Stay is a circle, not a point: it is inside when its circle touches the
    // zone plus margin (the edge counts).
    public static bool TouchesCircle(
        PrivacyZoneArea zone,
        double latitude,
        double longitude,
        double radiusM
    ) =>
        TrackSimplifier.DistanceMetres(
            latitude,
            longitude,
            zone.Latitude,
            zone.Longitude
        )
        <= LimitM(zone) + radiusM;

    // At the edge counts as inside.
    private static bool Within(
        PrivacyZoneArea zone,
        double latitude,
        double longitude
    ) =>
        TrackSimplifier.DistanceMetres(
            latitude,
            longitude,
            zone.Latitude,
            zone.Longitude
        ) <= LimitM(zone);

    private static bool RunHitsAZone(
        GpsFix from,
        GpsFix to,
        IReadOnlyList<PrivacyZoneArea> zones
    ) =>
        zones.Any(zone =>
            ArcDistance.ToPointMetres(
                from.Latitude,
                from.Longitude,
                to.Latitude,
                to.Longitude,
                zone.Latitude,
                zone.Longitude
            ) <= LimitM(zone)
        );

    private static double LimitM(PrivacyZoneArea zone) =>
        (zone.RadiusNm + PublicPassagesBuilder.ZoneSegmentMarginNm)
        * LifetimeStatsCalculator.MetresPerNauticalMile;
}
