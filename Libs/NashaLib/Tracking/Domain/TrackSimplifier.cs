/*
 * Module Name
 *
 *      TrackSimplifier.cs
 *
 * Abstract
 *
 *      Douglas-Peucker over GPS fixes, keeping each kept GPS fix whole (so its
 *      time survives), and great-circle length. Our own because
 *      NetTopologySuite simplifies bare geometry and would drop the per-vertex
 *      times. Pure.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;

namespace NashaLib.Tracking;

public static class TrackSimplifier
{
    private const double EarthRadiusM = 6_371_008.8;

    private const double MetresPerDegree = EarthRadiusM * Math.PI / 180;

    // The first and last GPS fix always stay. Tolerance is the greatest
    // distance in metres a dropped GPS fix may lie off the line.
    public static IReadOnlyList<GpsFix> Simplify(
        IReadOnlyList<GpsFix> gpsFixes,
        double toleranceM
    )
    {
        ArgumentNullException.ThrowIfNull(gpsFixes);
        if (!double.IsFinite(toleranceM) || toleranceM < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(toleranceM),
                toleranceM,
                "The tolerance must be zero or more."
            );
        }

        if (gpsFixes.Count <= 2)
        {
            return [.. gpsFixes];
        }

        bool[] keep = new bool[gpsFixes.Count];
        keep[0] = keep[^1] = true;
        Stack<(int First, int Last)> pending = new();
        pending.Push((0, gpsFixes.Count - 1));
        while (pending.Count > 0)
        {
            (int first, int last) = pending.Pop();
            double worstDistance = -1.0;
            int worstIdx = -1;
            for (int gpsFixIdx = first + 1; gpsFixIdx < last; gpsFixIdx++)
            {
                double distance = OffLineMetres(
                    gpsFixes[gpsFixIdx],
                    gpsFixes[first],
                    gpsFixes[last]
                );
                if (distance > worstDistance)
                {
                    worstDistance = distance;
                    worstIdx = gpsFixIdx;
                }
            }

            if (worstIdx >= 0 && worstDistance > toleranceM)
            {
                keep[worstIdx] = true;
                pending.Push((first, worstIdx));
                pending.Push((worstIdx, last));
            }
        }

        List<GpsFix> kept = new();
        for (int gpsFixIdx = 0; gpsFixIdx < gpsFixes.Count; gpsFixIdx++)
        {
            if (keep[gpsFixIdx])
            {
                kept.Add(gpsFixes[gpsFixIdx]);
            }
        }

        return kept;
    }

    public static double LengthMetres(IReadOnlyList<GpsFix> gpsFixes)
    {
        ArgumentNullException.ThrowIfNull(gpsFixes);

        double total = 0.0;
        for (int gpsFixIdx = 1; gpsFixIdx < gpsFixes.Count; gpsFixIdx++)
        {
            total += DistanceMetres(
                gpsFixes[gpsFixIdx - 1],
                gpsFixes[gpsFixIdx]
            );
        }

        return total;
    }

    // Haversine: within about 0.5% of the ellipsoid, plenty for a map popup.
    public static double DistanceMetres(GpsFix from, GpsFix to)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);

        return DistanceMetres(
            from.Latitude,
            from.Longitude,
            to.Latitude,
            to.Longitude
        );
    }

    public static double DistanceMetres(
        double fromLatitude,
        double fromLongitude,
        double toLatitude,
        double toLongitude
    )
    {
        double fromLat = ToRadians(fromLatitude);
        double toLat = ToRadians(toLatitude);
        double halfLat = Math.Sin((toLat - fromLat) / 2);
        double halfLon = Math.Sin(ToRadians(toLongitude - fromLongitude) / 2);
        double half =
            halfLat * halfLat
            + Math.Cos(fromLat) * Math.Cos(toLat) * halfLon * halfLon;
        return 2 * EarthRadiusM * Math.Asin(Math.Min(1, Math.Sqrt(half)));
    }

    // A flat projection around the chord's start, with longitude wrapped so a
    // track over the antimeridian still works.
    private static double OffLineMetres(GpsFix point, GpsFix start, GpsFix end)
    {
        double scaleX = Math.Cos(ToRadians(start.Latitude)) * MetresPerDegree;
        double endX = Wrap(end.Longitude - start.Longitude) * scaleX;
        double endY = (end.Latitude - start.Latitude) * MetresPerDegree;
        double pointX = Wrap(point.Longitude - start.Longitude) * scaleX;
        double pointY = (point.Latitude - start.Latitude) * MetresPerDegree;
        double lengthSquared = endX * endX + endY * endY;
        if (lengthSquared == 0)
        {
            return Math.Sqrt(pointX * pointX + pointY * pointY);
        }

        double along = Math.Clamp(
            (pointX * endX + pointY * endY) / lengthSquared,
            0,
            1
        );
        double offX = pointX - along * endX;
        double offY = pointY - along * endY;
        return Math.Sqrt(offX * offX + offY * offY);
    }

    private static double Wrap(double degrees) =>
        degrees > 180 ? degrees - 360
        : degrees < -180 ? degrees + 360
        : degrees;

    private static double ToRadians(double degrees) => degrees * Math.PI / 180;
}
