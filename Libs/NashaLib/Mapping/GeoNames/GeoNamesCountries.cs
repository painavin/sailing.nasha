/*
 * Module Name
 *
 *      GeoNamesCountries.cs
 *
 * Reference
 *
 *      docs/architecture/mapping/basemap-and-places.md#index-format-and-the-country-lookup
 *
 * Abstract
 *
 *      The country of a position: the country of the nearest GeoNames place
 *      that has one, within NearMetres, else within FarMetres, else none, read
 *      from the zoom 11 tiles of the GeoNames PMTiles file. If the file cannot
 *      be read the answer is null and one warning is logged, and the run goes
 *      on.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Azure;
using Microsoft.Extensions.Logging;
using NashaLib.Settings;
using NashaLib.Tracking;

namespace NashaLib.Mapping.GeoNames;

public sealed class GeoNamesCountries(
    IPmTilesProvider provider,
    ILogger<GeoNamesCountries> logger
) : IPositionCountries, IRegionNames
{
    // The country comes from a place on land or a harbour, so an anchorage is a
    // few km from one; the wider step is the territorial sea.
    [FixedLimit(
        FixedLimitArea.Processing,
        "How far the nearest GeoNames place with a country may be, first try, for the country of a segment",
        "m"
    )]
    public const double NearMetres = 3_000;

    [FixedLimit(
        FixedLimitArea.Processing,
        "How far the nearest GeoNames place with a country may be, second try (12 nautical miles); farther is open ocean",
        "m"
    )]
    public const double FarMetres = 22_224;

    // The file holds zoom 11 only; latitudes beyond the Web Mercator limit have
    // no tile.
    public const int Zoom = 11;

    public const string Layer = "places";

    public const double MaxLatitude = 85.0511287798066;

    // A run reads a few tiles near each other, so a small first-in first-out
    // cache is enough (no cache package for 64 entries).
    private const int TileCacheEntries = 64;

    private readonly Dictionary<long, GeoNamesPoint[]> _tiles = [];

    private readonly Queue<long> _order = new();

    private readonly object _tilesLock = new();

    private bool _warned;

    private PmTilesReader? _reader;

    public async Task<string?> CountryAtAsync(
        double latitude,
        double longitude,
        CancellationToken cancellationToken
    )
    {
        if (
            !GeoDistance.IsPoint(latitude, longitude)
            || Math.Abs(latitude) > MaxLatitude
        )
        {
            return null;
        }

        try
        {
            PmTilesReader reader = await ReaderAsync(cancellationToken);
            return await NearestAsync(
                reader,
                latitude,
                longitude,
                place => SegmentCountries.IsValid(place.Country),
                place => place.Country,
                cancellationToken
            );
        }
        catch (Exception exception) when (IsExpected(exception))
        {
            Warn(exception);
            return null;
        }
    }

    // The first-level area name of the nearest place that has one, with the
    // country rule's two radii; null when none (the caller falls back to the
    // country name).
    public async Task<string?> RegionAtAsync(
        double latitude,
        double longitude,
        CancellationToken cancellationToken
    )
    {
        if (
            !GeoDistance.IsPoint(latitude, longitude)
            || Math.Abs(latitude) > MaxLatitude
        )
        {
            return null;
        }

        try
        {
            PmTilesReader reader = await ReaderAsync(cancellationToken);
            return SegmentPlaces.OrNull(
                await NearestAsync(
                    reader,
                    latitude,
                    longitude,
                    place => SegmentPlaces.OrNull(place.Region) is not null,
                    place => place.Region,
                    cancellationToken
                )
            );
        }
        catch (Exception exception) when (IsExpected(exception))
        {
            Warn(exception);
            return null;
        }
    }

    // The public region text: the state name for a US place, the country name
    // everywhere else (the first-level name is not a region elsewhere: "Saint
    // John Island", "New Providence District").
    public async Task<string?> RegionTextAtAsync(
        double latitude,
        double longitude,
        CancellationToken cancellationToken
    )
    {
        string? country = await CountryAtAsync(
            latitude,
            longitude,
            cancellationToken
        );
        if (country != UnitedStates)
        {
            return CountryNames.NameOf(country);
        }

        return await UsStateAtAsync(latitude, longitude, cancellationToken)
            ?? CountryNames.NameOf(country);
    }

    private const string UnitedStates = "US";

    private async Task<string?> UsStateAtAsync(
        double latitude,
        double longitude,
        CancellationToken cancellationToken
    )
    {
        try
        {
            PmTilesReader reader = await ReaderAsync(cancellationToken);
            return SegmentPlaces.OrNull(
                await NearestAsync(
                    reader,
                    latitude,
                    longitude,
                    place =>
                        place.Country == UnitedStates
                        && SegmentPlaces.OrNull(place.Region) is not null,
                    place => place.Region,
                    cancellationToken
                )
            );
        }
        catch (Exception exception) when (IsExpected(exception))
        {
            Warn(exception);
            return null;
        }
    }

    // The name of the most useful place near a Stay's centre by kind priority
    // and radius (PlaceNameRules); null in open water or when the file cannot
    // be read.
    public async Task<string?> PlaceNameAtAsync(
        double latitude,
        double longitude,
        CancellationToken cancellationToken
    ) => (await PlaceAtAsync(latitude, longitude, cancellationToken))?.Name;

    // The same place with the kind it was chosen as.
    public async Task<PlaceMatch?> PlaceAtAsync(
        double latitude,
        double longitude,
        CancellationToken cancellationToken
    )
    {
        if (
            !GeoDistance.IsPoint(latitude, longitude)
            || Math.Abs(latitude) > MaxLatitude
        )
        {
            return null;
        }

        try
        {
            PmTilesReader reader = await ReaderAsync(cancellationToken);
            return PlaceNameRules.ChoosePlace(
                await PointsWithinAsync(
                    reader,
                    latitude,
                    longitude,
                    PlaceNameRules.SearchMetres,
                    cancellationToken
                )
            );
        }
        catch (Exception exception) when (IsExpected(exception))
        {
            Warn(exception);
            return null;
        }
    }

    // Host start: the header and root directory of the chosen file, so the
    // first run is not cold. Never throws for the expected failures.
    public async Task WarmUpAsync(CancellationToken cancellationToken)
    {
        try
        {
            await (await ReaderAsync(cancellationToken)).PrepareAsync(
                cancellationToken
            );
        }
        catch (Exception exception) when (IsExpected(exception))
        {
            Warn(exception);
        }
    }

    private static bool IsExpected(Exception exception) =>
        exception
            is IOException
                or UnauthorizedAccessException
                or RequestFailedException
                or InvalidDataException;

    private void Warn(Exception exception)
    {
        if (!_warned)
        {
            _warned = true;
            logger.LogWarning(
                exception,
                "The GeoNames places file cannot be read, so segments get no country until one is chosen and a Reprocess runs."
            );
        }
    }

    // A different file chosen since the last lookup drops the decoded tiles of
    // the old one.
    private async Task<PmTilesReader> ReaderAsync(
        CancellationToken cancellationToken
    )
    {
        PmTilesReader reader = await provider.GetAsync(cancellationToken);
        lock (_tilesLock)
        {
            if (!ReferenceEquals(reader, _reader))
            {
                _reader = reader;
                _tiles.Clear();
                _order.Clear();
            }
        }

        return reader;
    }

    private async Task<string?> NearestAsync(
        PmTilesReader reader,
        double latitude,
        double longitude,
        Func<GeoNamesPoint, bool> accept,
        Func<GeoNamesPoint, string?> value,
        CancellationToken cancellationToken
    )
    {
        foreach (double radius in (double[])[NearMetres, FarMetres])
        {
            List<(GeoNamesPoint Place, double Metres)> within =
                await PointsWithinAsync(
                    reader,
                    latitude,
                    longitude,
                    radius,
                    cancellationToken
                );
            foreach (
                (GeoNamesPoint place, double _) in within
                    .Where(item => accept(item.Place))
                    .OrderBy(item => item.Metres)
                    .ThenBy(item => item.Place.Id)
            )
            {
                return value(place);
            }
        }

        return null;
    }

    private async Task<
        List<(GeoNamesPoint Place, double Metres)>
    > PointsWithinAsync(
        PmTilesReader reader,
        double latitude,
        double longitude,
        double radiusMetres,
        CancellationToken cancellationToken
    )
    {
        double latitudeSpan =
            radiusMetres / GeoDistance.EarthRadiusMetres * 180 / Math.PI;
        double longitudeSpan = Math.Min(
            180,
            latitudeSpan / Math.Max(Math.Cos(latitude * Math.PI / 180), 0.01)
        );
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
        List<(GeoNamesPoint Place, double Metres)> found = [];
        for (int unwrappedX = westX; unwrappedX <= eastX; unwrappedX++)
        {
            int tileX = ((unwrappedX % tiles) + tiles) % tiles;
            for (int tileY = northY; tileY <= southY; tileY++)
            {
                foreach (
                    GeoNamesPoint place in await TileAsync(
                        reader,
                        tileX,
                        tileY,
                        cancellationToken
                    )
                )
                {
                    if (!seen.Add(place.Id))
                    {
                        continue;
                    }

                    double metres = GeoDistance.HaversineMetres(
                        latitude,
                        longitude,
                        place.Latitude,
                        place.Longitude
                    );
                    if (metres <= radiusMetres)
                    {
                        found.Add((place, metres));
                    }
                }
            }
        }

        return found;
    }

    private static double TileX(double longitude, int tiles) =>
        (longitude + 180) / 360 * tiles;

    private static int TileY(double latitude, int tiles)
    {
        double clamped =
            Math.Clamp(latitude, -MaxLatitude, MaxLatitude) * Math.PI / 180;
        double y = (1 - (Math.Asinh(Math.Tan(clamped)) / Math.PI)) / 2 * tiles;
        return Math.Clamp((int)Math.Floor(y), 0, tiles - 1);
    }

    // Every place of the tile is kept: the country, the region and the name
    // lookups each pick what they need.
    private async Task<GeoNamesPoint[]> TileAsync(
        PmTilesReader reader,
        int tileX,
        int tileY,
        CancellationToken cancellationToken
    )
    {
        long key = ((long)tileX << 32) | (uint)tileY;
        lock (_tilesLock)
        {
            if (_tiles.TryGetValue(key, out GeoNamesPoint[]? cached))
            {
                return cached;
            }
        }

        byte[]? bytes = await reader.GetTileAsync(
            Zoom,
            tileX,
            tileY,
            cancellationToken
        );
        GeoNamesPoint[] places = bytes is null
            ? []
            : [.. MvtPointReader.Read(bytes, Layer, Zoom, tileX, tileY)];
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
