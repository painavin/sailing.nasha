/*
 * Module Name
 *
 *      ArcDistance.cs
 *
 * Abstract
 *
 *      Shortest distance from a point to the great-circle arc between two
 *      GPS fixes, on the same sphere as the rest of the tracking maths. Vector
 *      form, so it holds across the antimeridian and at the poles. Pure.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;

namespace NashaLib.Tracking;

public static class ArcDistance
{
    internal const double EarthRadiusM = 6_371_008.8;

    private const double Tiny = 1e-12;

    // Metres from the point to the nearest place on the arc from `from` to `to`
    // (the shorter arc).
    public static double ToPointMetres(
        double fromLat,
        double fromLon,
        double toLat,
        double toLon,
        double pointLat,
        double pointLon
    )
    {
        (double X, double Y, double Z) a = Unit(fromLat, fromLon);
        (double X, double Y, double Z) b = Unit(toLat, toLon);
        (double X, double Y, double Z) c = Unit(pointLat, pointLon);
        double nearestEnd = Math.Min(Angle(a, c), Angle(b, c));
        (double X, double Y, double Z) normal = Cross(a, b);
        double length = Length(normal);
        if (length < Tiny)
        {
            return nearestEnd * EarthRadiusM;
        }

        normal = Scale(normal, 1 / length);
        double along = Dot(c, normal);
        (double X, double Y, double Z) foot = Sub(c, Scale(normal, along));
        double footLength = Length(foot);
        if (footLength < Tiny)
        {
            // The point is the pole of the arc's circle: every place on the arc
            // is the same distance away.
            return Math.PI / 2 * EarthRadiusM;
        }

        foot = Scale(foot, 1 / footLength);
        bool onArc =
            Dot(Cross(a, foot), normal) >= 0
            && Dot(Cross(foot, b), normal) >= 0;
        return (onArc ? Math.Asin(Math.Min(1, Math.Abs(along))) : nearestEnd)
            * EarthRadiusM;
    }

    internal static (double X, double Y, double Z) Unit(double lat, double lon)
    {
        double latRad = lat * Math.PI / 180;
        double lonRad = lon * Math.PI / 180;
        return (
            Math.Cos(latRad) * Math.Cos(lonRad),
            Math.Cos(latRad) * Math.Sin(lonRad),
            Math.Sin(latRad)
        );
    }

    internal static double Angle(
        (double X, double Y, double Z) one,
        (double X, double Y, double Z) two
    ) => Math.Atan2(Length(Cross(one, two)), Dot(one, two));

    internal static (double X, double Y, double Z) Cross(
        (double X, double Y, double Z) one,
        (double X, double Y, double Z) two
    ) =>
        (
            one.Y * two.Z - one.Z * two.Y,
            one.Z * two.X - one.X * two.Z,
            one.X * two.Y - one.Y * two.X
        );

    internal static double Dot(
        (double X, double Y, double Z) one,
        (double X, double Y, double Z) two
    ) => one.X * two.X + one.Y * two.Y + one.Z * two.Z;

    internal static double Length((double X, double Y, double Z) vector) =>
        Math.Sqrt(Dot(vector, vector));

    internal static (double X, double Y, double Z) Scale(
        (double X, double Y, double Z) vector,
        double factor
    ) => (vector.X * factor, vector.Y * factor, vector.Z * factor);

    internal static (double X, double Y, double Z) Sub(
        (double X, double Y, double Z) one,
        (double X, double Y, double Z) two
    ) => (one.X - two.X, one.Y - two.Y, one.Z - two.Z);

    internal static (double Latitude, double Longitude) ToLatLon(
        (double X, double Y, double Z) vector
    )
    {
        double length = Length(vector);
        return (
            Math.Asin(Math.Clamp(vector.Z / length, -1, 1)) * 180 / Math.PI,
            Math.Atan2(vector.Y, vector.X) * 180 / Math.PI
        );
    }
}
