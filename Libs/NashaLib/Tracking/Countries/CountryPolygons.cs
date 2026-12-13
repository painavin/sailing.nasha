/*
 * Module Name
 *
 *      CountryPolygons.cs
 *
 * Abstract
 *
 *      The Natural Earth country polygons and the lookup over them (decision #120): the polygon that contains a point, else the nearest
 *      one within NearestKm (anchorages are in the sea), else none. Pure: parses a stream, reads nothing else.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.IO;
using System.Text.Json;

using NetTopologySuite.Features;
using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Prepared;
using NetTopologySuite.Index.Strtree;
using NetTopologySuite.IO.Converters;
using NetTopologySuite.Operation.Distance;

namespace NashaLib.Tracking;

public sealed class CountryPolygons
{
    // 12 nautical miles, the territorial sea: a point in the sea this close to land belongs to that land's country.
    public const double NearestKm = 22.2;

    private const double EarthRadiusKm = 6371.0088;

    private readonly STRtree<(IPreparedGeometry Prepared, Geometry Geometry, string Iso)> _tree = new();

    private CountryPolygons()
    {
    }

    public int Count { get; private set; }

    public static CountryPolygons Parse(Stream geoJson)
    {
        ArgumentNullException.ThrowIfNull(geoJson);

        JsonSerializerOptions options = new() { Converters = { new GeoJsonConverterFactory() } };
        FeatureCollection collection = JsonSerializer.Deserialize<FeatureCollection>(geoJson, options) ?? throw new InvalidDataException("The countries file is not a GeoJSON feature collection.");
        CountryPolygons polygons = new();
        foreach (IFeature feature in collection)
        {
            // Natural Earth keeps -99 in ISO_A2_EH for a few territories; ISO_A2 is then the code to use.
            string? code = Attribute(feature, "ISO_A2_EH");
            if (code is null or "-99")
            {
                code = Attribute(feature, "ISO_A2");
            }

            if (!SegmentCountries.IsValid(code) || feature.Geometry is null)
            {
                continue;
            }

            polygons._tree.Insert(feature.Geometry.EnvelopeInternal, (PreparedGeometryFactory.Prepare(feature.Geometry), feature.Geometry, code!));
            polygons.Count++;
        }

        polygons._tree.Build();
        return polygons;
    }

    public string? CountryAt(double latitude, double longitude)
    {
        if (double.IsNaN(latitude) || double.IsNaN(longitude) || Math.Abs(latitude) > 90 || Math.Abs(longitude) > 180)
        {
            return null;
        }

        Point point = new(longitude, latitude);
        foreach ((IPreparedGeometry prepared, _, string iso) in _tree.Query(new Envelope(point.Coordinate)))
        {
            if (prepared.Intersects(point))
            {
                return iso;
            }
        }

        // A degree of longitude shrinks with latitude, so the search box widens; near a pole it covers every longitude.
        double latitudeSpan = NearestKm / 111.0 + 0.05;
        double longitudeSpan = Math.Min(180.0, latitudeSpan / Math.Max(Math.Cos(latitude * Math.PI / 180), 0.01));
        double best = NearestKm;
        string? bestIso = null;
        foreach ((_, Geometry geometry, string iso) in _tree.Query(new Envelope(longitude - longitudeSpan, longitude + longitudeSpan, latitude - latitudeSpan, latitude + latitudeSpan)))
        {
            Coordinate[] pair = DistanceOp.NearestPoints(geometry, point);
            double km = HaversineKm(latitude, longitude, pair[0].Y, pair[0].X);
            if (km <= best)
            {
                best = km;
                bestIso = iso;
            }
        }

        return bestIso;
    }

    private static string? Attribute(IFeature feature, string name) => feature.Attributes is { } attributes && attributes.Exists(name) ? attributes[name]?.ToString() : null;

    private static double HaversineKm(double latitude1, double longitude1, double latitude2, double longitude2)
    {
        double deltaLat = (latitude2 - latitude1) * Math.PI / 180;
        double deltaLon = (longitude2 - longitude1) * Math.PI / 180;
        double a = Math.Sin(deltaLat / 2) * Math.Sin(deltaLat / 2)
            + Math.Cos(latitude1 * Math.PI / 180) * Math.Cos(latitude2 * Math.PI / 180) * Math.Sin(deltaLon / 2) * Math.Sin(deltaLon / 2);
        return 2 * EarthRadiusKm * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }
}
