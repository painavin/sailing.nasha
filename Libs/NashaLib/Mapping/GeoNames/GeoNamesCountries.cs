/*
 * Module Name
 *
 *      GeoNamesCountries.cs
 *
 * Abstract
 *
 *      The country of a position (decision #131): the country of the nearest GeoNames place that has one, within NearMetres, else
 *      within FarMetres, else none, read from the zoom 11 tiles of the GeoNames PMTiles file. If the file cannot be read the
 *      answer is null and one warning is logged, and the run goes on.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

using Azure;

using Microsoft.Extensions.Logging;

using NashaLib.Settings;
using NashaLib.Tracking;

namespace NashaLib.Mapping.GeoNames;

public sealed class GeoNamesCountries(PmTilesReader reader, ILogger<GeoNamesCountries> logger) : IPositionCountries
{
    // The country comes from a place on land or a harbour, so an anchorage is a few km from one; the wider step is the territorial sea.
    [FixedLimit(FixedLimitArea.Processing, "How far the nearest GeoNames place with a country may be, first try, for the country of a segment", "m")]
    public const double NearMetres = 3_000;

    [FixedLimit(FixedLimitArea.Processing, "How far the nearest GeoNames place with a country may be, second try (12 nautical miles); farther is open ocean", "m")]
    public const double FarMetres = 22_224;

    // The file holds zoom 11 only; latitudes beyond the Web Mercator limit have no tile.
    public const int Zoom = 11;

    public const string Layer = "places";

    public const double MaxLatitude = 85.0511287798066;

    // A run reads a few tiles near each other, so a small first-in first-out cache is enough (no cache package for 64 entries).
    private const int TileCacheEntries = 64;

    private readonly Dictionary<long, GeoNamesPoint[]> _tiles = [];

    private readonly Queue<long> _order = new();

    private readonly object _tilesLock = new();

    private bool _warned;

    public async Task<string?> CountryAtAsync(double latitude, double longitude, CancellationToken cancellationToken)
    {
        if (!GeoDistance.IsPoint(latitude, longitude) || Math.Abs(latitude) > MaxLatitude)
        {
            return null;
        }

        try
        {
            return await NearestAsync(latitude, longitude, NearMetres, cancellationToken) ?? await NearestAsync(latitude, longitude, FarMetres, cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or RequestFailedException or InvalidDataException)
        {
            if (!_warned)
            {
                _warned = true;
                logger.LogWarning(exception, "The GeoNames places file cannot be read, so segments get no country until a Rebuild with the file in place.");
            }

            return null;
        }
    }

    private async Task<string?> NearestAsync(double latitude, double longitude, double radiusMetres, CancellationToken cancellationToken)
    {
        double latitudeSpan = radiusMetres / GeoDistance.EarthRadiusMetres * 180 / Math.PI;
        double longitudeSpan = Math.Min(180, latitudeSpan / Math.Max(Math.Cos(latitude * Math.PI / 180), 0.01));
        int tiles = 1 << Zoom;
        int westX = (int)Math.Floor(TileX(longitude - longitudeSpan, tiles));
        int eastX = (int)Math.Floor(TileX(longitude + longitudeSpan, tiles));
        int northY = TileY(latitude + latitudeSpan, tiles);
        int southY = TileY(latitude - latitudeSpan, tiles);
        if (eastX - westX + 1 > tiles)
        {
            eastX = westX + tiles - 1;
        }

        HashSet<long> seen = [];
        string? country = null;
        double best = double.MaxValue;
        long bestId = 0;
        for (int unwrappedX = westX; unwrappedX <= eastX; unwrappedX++)
        {
            int tileX = ((unwrappedX % tiles) + tiles) % tiles;
            for (int tileY = northY; tileY <= southY; tileY++)
            {
                foreach (GeoNamesPoint place in await TileAsync(tileX, tileY, cancellationToken))
                {
                    if (!seen.Add(place.Id))
                    {
                        continue;
                    }

                    double metres = GeoDistance.HaversineMetres(latitude, longitude, place.Latitude, place.Longitude);
                    if (metres <= radiusMetres && (metres < best || (metres == best && place.Id < bestId)))
                    {
                        best = metres;
                        bestId = place.Id;
                        country = place.Country;
                    }
                }
            }
        }

        return country;
    }

    private static double TileX(double longitude, int tiles) => (longitude + 180) / 360 * tiles;

    private static int TileY(double latitude, int tiles)
    {
        double clamped = Math.Clamp(latitude, -MaxLatitude, MaxLatitude) * Math.PI / 180;
        double y = (1 - (Math.Asinh(Math.Tan(clamped)) / Math.PI)) / 2 * tiles;
        return Math.Clamp((int)Math.Floor(y), 0, tiles - 1);
    }

    // Only the places that name a country are kept; the others cannot answer the question.
    private async Task<GeoNamesPoint[]> TileAsync(int tileX, int tileY, CancellationToken cancellationToken)
    {
        long key = ((long)tileX << 32) | (uint)tileY;
        lock (_tilesLock)
        {
            if (_tiles.TryGetValue(key, out GeoNamesPoint[]? cached))
            {
                return cached;
            }
        }

        byte[]? bytes = await reader.GetTileAsync(Zoom, tileX, tileY, cancellationToken);
        GeoNamesPoint[] places = bytes is null
            ? []
            : [.. MvtPointReader.Read(bytes, Layer, Zoom, tileX, tileY).FindAll(place => SegmentCountries.IsValid(place.Country))];
        lock (_tilesLock)
        {
            if (_tiles.TryAdd(key, places))
            {
                _order.Enqueue(key);
                while (_order.Count > TileCacheEntries)
                {
                    _tiles.Remove(_order.Dequeue());
                }
            }
        }

        return places;
    }
}
