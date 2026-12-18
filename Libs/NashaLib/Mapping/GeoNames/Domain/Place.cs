/*
 * Module Name
 *
 *      Place.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-serving.md section 2
 *
 * Abstract
 *
 *      A GeoNames place, and the great-circle distance between two points.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;

namespace NashaLib.Mapping.GeoNames;

public sealed record Place(
    long Id,
    string Name,
    double Lat,
    double Lon,
    PlaceKind Kind,
    string FeatureClass,
    string FeatureCode,
    string? Country,
    long Population
);

public static class GeoDistance
{
    public const double EarthRadiusMetres = 6_371_008.8;

    public static bool IsPoint(double lat, double lon) =>
        double.IsFinite(lat)
        && double.IsFinite(lon)
        && lat is >= -90 and <= 90
        && lon is >= -180 and <= 180;

    public static double HaversineMetres(
        double lat1,
        double lon1,
        double lat2,
        double lon2
    )
    {
        double phi1 = lat1 * Math.PI / 180;
        double phi2 = lat2 * Math.PI / 180;
        double deltaPhi = phi2 - phi1;
        double deltaLambda = (lon2 - lon1) * Math.PI / 180;
        double a =
            (Math.Sin(deltaPhi / 2) * Math.Sin(deltaPhi / 2))
            + (
                Math.Cos(phi1)
                * Math.Cos(phi2)
                * Math.Sin(deltaLambda / 2)
                * Math.Sin(deltaLambda / 2)
            );
        return 2 * EarthRadiusMetres * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }
}
