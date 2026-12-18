/*
 * Module Name
 *
 *      GeoNamesCountriesFacts.cs
 *
 * Reference
 *
 *      docs/architecture/mapping/basemap-and-places.md#index-format-and-the-country-lookup
 *
 * Abstract
 *
 *      The GeoNames PMTiles reader and the country lookup, on a tiny archive
 *      built in the test from made-up places.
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
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using NashaLib.Mapping.GeoNames;
using Xunit;

namespace NashaLib.Tests;

public sealed class GeoNamesCountriesFacts
{
    // A degree of latitude is 111,195 m on the lookup's sphere; the made-up
    // places sit north of one point.
    private const double Lat = 1.0;

    private const double Lon = 1.0;

    private static GeoNamesCountries Lookup(
        IRangeSource source,
        FakeLogger<GeoNamesCountries>? log = null
    ) =>
        new(
            new FixedPmTilesProvider(new PmTilesReader(source)),
            log ?? new FakeLogger<GeoNamesCountries>()
        );

    private static GeoNamesCountries Lookup(
        IEnumerable<FakePlace> places,
        bool leaves = false
    ) => Lookup(new CountingRangeSource(TinyPmTiles.Build(places, leaves)));

    private static Task<string?> At(
        GeoNamesCountries lookup,
        double latitude = Lat,
        double longitude = Lon
    ) => lookup.CountryAtAsync(latitude, longitude, CancellationToken.None);

    [Fact]
    public async Task TheNearestPlaceWithACountryWins()
    {
        GeoNamesCountries lookup = Lookup([
            new(1, Lat + 0.005, Lon, "AA"),
            new(2, Lat + 0.02, Lon, "AB"),
        ]);

        Assert.Equal("AA", await At(lookup));
    }

    [Fact]
    public async Task APlaceWithNoCountryIsSkipped()
    {
        GeoNamesCountries lookup = Lookup([
            new(1, Lat + 0.001, Lon, null),
            new(2, Lat + 0.02, Lon, "AB"),
        ]);

        Assert.Equal("AB", await At(lookup));
    }

    [Fact]
    public async Task TwoCountriesNearEachOtherGiveTheNearer()
    {
        GeoNamesCountries lookup = Lookup([
            new(1, Lat + 0.022, Lon, "AA"),
            new(2, Lat - 0.013, Lon, "AB"),
        ]);

        Assert.Equal("AB", await At(lookup));
    }

    [Fact]
    public async Task NothingWithin3kmButOneWithin12MilesGivesThatCountry()
    {
        GeoNamesCountries lookup = Lookup([new(1, Lat + 0.1, Lon, "AB")]);

        Assert.Equal("AB", await At(lookup));
    }

    [Fact]
    public async Task TheLimitsAre3000MetresAnd12NauticalMilesAndNothingBeyondGivesNull()
    {
        Assert.Equal(3_000, GeoNamesCountries.NearMetres);
        Assert.Equal(12 * 1852, GeoNamesCountries.FarMetres);
        Assert.Equal("AB", await At(Lookup([new(1, Lat + 0.1997, Lon, "AB")])));
        Assert.Null(await At(Lookup([new(1, Lat + 0.2, Lon, "AB")])));
        Assert.Null(await At(Lookup([new(1, Lat + 0.3, Lon, "AB")])));
    }

    [Fact]
    public async Task APlaceJustOverATileEdgeIsFoundInTheNeighbourTile()
    {
        // Tile 1030 starts at 1.0547 degrees east; the query is in tile 1029.
        Assert.NotEqual(
            TinyPmTiles.TileOf(Lat, 1.05),
            TinyPmTiles.TileOf(Lat, 1.06)
        );
        GeoNamesCountries lookup = Lookup([new(1, Lat, 1.06, "AB")]);

        Assert.Equal("AB", await At(lookup, Lat, 1.05));
    }

    [Fact]
    public async Task ABorderBufferCopyOfAPlaceIsTheSamePlace()
    {
        GeoNamesCountries lookup = Lookup([
            new(1, Lat, 1.06, "AB") { Buffered = true },
            new(2, Lat + 0.02, 1.05, "AA"),
        ]);

        Assert.Equal("AB", await At(lookup, Lat, 1.05));
        Assert.Equal("AB", await At(lookup, Lat, 1.06));
        Assert.Equal("AA", await At(lookup, Lat + 0.02, 1.05));
    }

    [Fact]
    public async Task ThePlaceIdMayBeATextProperty()
    {
        GeoNamesCountries lookup = Lookup([
            new(5, Lat, Lon, "AA") { IdAsText = true },
        ]);

        Assert.Equal("AA", await At(lookup));
    }

    [Theory]
    [InlineData(179.995, -179.995)]
    [InlineData(-179.995, 179.995)]
    public async Task ThePlaceAcrossTheAntimeridianIsFound(
        double queryLongitude,
        double placeLongitude
    )
    {
        GeoNamesCountries lookup = Lookup([new(1, Lat, placeLongitude, "AA")]);

        Assert.Equal("AA", await At(lookup, Lat, queryLongitude));
    }

    [Theory]
    [InlineData(86.0)]
    [InlineData(-86.0)]
    [InlineData(90.0)]
    [InlineData(double.NaN)]
    public async Task ALatitudeBeyondTheWebMercatorLimitHasNoTile(
        double latitude
    )
    {
        CountingRangeSource source = new(
            TinyPmTiles.Build([new FakePlace(1, Lat, Lon, "AA")])
        );

        Assert.Null(await At(Lookup(source), latitude, Lon));
        Assert.Empty(source.Reads);
    }

    [Fact]
    public async Task TheHeaderAndTheDirectoriesAreReadOnceAndEachTileOnce()
    {
        CountingRangeSource source = new(
            TinyPmTiles.Build([new FakePlace(1, Lat + 0.005, Lon, "AA")])
        );
        GeoNamesCountries lookup = Lookup(source);

        for (int lookupIdx = 0; lookupIdx < 5; lookupIdx++)
        {
            Assert.Equal(
                "AA",
                await At(lookup, Lat, Lon + (lookupIdx * 0.001))
            );
        }

        Assert.Equal(2, source.Reads.Count);
        Assert.Equal((0, PmTilesReader.FirstReadLength), source.Reads[0]);
    }

    [Fact]
    public async Task ALeafDirectoryIsReadOnceAndItsTileFound()
    {
        CountingRangeSource source = new(
            TinyPmTiles.Build([new FakePlace(1, Lat, Lon, "AA")], leaves: true)
        );
        GeoNamesCountries lookup = Lookup(source);

        Assert.Equal("AA", await At(lookup));
        int readsAfterFirst = source.Reads.Count;
        Assert.Equal("AA", await At(lookup));

        Assert.Equal(3, readsAfterFirst);
        Assert.Equal(readsAfterFirst, source.Reads.Count);
    }

    [Fact]
    public async Task TilesWithNoCompressionAreRead()
    {
        GeoNamesCountries lookup = Lookup(
            new CountingRangeSource(
                TinyPmTiles.Build(
                    [new FakePlace(1, Lat, Lon, "AA")],
                    tileCompression: 1
                )
            )
        );

        Assert.Equal("AA", await At(lookup));
    }

    [Fact]
    public async Task ALocalFileIsReadByRange()
    {
        string path = Path.Combine(
            Path.GetTempPath(),
            $"places-{Guid.NewGuid():N}.pmtiles"
        );
        await File.WriteAllBytesAsync(
            path,
            TinyPmTiles.Build([new FakePlace(1, Lat, Lon, "AA")])
        );
        try
        {
            Assert.Equal("AA", await At(Lookup(new LocalRangeSource(path))));
            Assert.Empty(
                await new LocalRangeSource(path).ReadAsync(
                    1L << 40,
                    10,
                    CancellationToken.None
                )
            );
            Assert.Equal(
                7,
                (
                    await new LocalRangeSource(path).ReadAsync(
                        0,
                        7,
                        CancellationToken.None
                    )
                ).Length
            );
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("garbage")]
    public async Task AFileThatCannotBeReadGivesNullForEveryPointAndOneWarning(
        string problem
    )
    {
        string path = Path.Combine(
            Path.GetTempPath(),
            $"places-{Guid.NewGuid():N}.pmtiles"
        );
        if (problem == "garbage")
        {
            await File.WriteAllBytesAsync(path, new byte[300]);
        }

        FakeLogger<GeoNamesCountries> log = new();
        try
        {
            GeoNamesCountries lookup = Lookup(new LocalRangeSource(path), log);

            Assert.Null(await At(lookup));
            Assert.Null(await At(lookup, 2.0, 2.0));
            Assert.Equal(
                LogLevel.Warning,
                Assert.Single(log.Collector.GetSnapshot()).Level
            );
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task ACancelledLookupIsNotSwallowed()
    {
        using CancellationTokenSource cancelled = new();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Lookup([new FakePlace(1, Lat, Lon, "AA")])
                .CountryAtAsync(Lat, Lon, cancelled.Token)
        );
    }

    [Fact]
    public void TheHilbertTileIdsMatchTheSpecification()
    {
        Assert.Equal(0UL, PmTilesReader.TileId(0, 0, 0));
        Assert.Equal(
            [1UL, 2UL, 3UL, 4UL],
            [
                PmTilesReader.TileId(1, 0, 0),
                PmTilesReader.TileId(1, 0, 1),
                PmTilesReader.TileId(1, 1, 1),
                PmTilesReader.TileId(1, 1, 0),
            ]
        );
        Assert.Equal(5UL, PmTilesReader.TileId(2, 0, 0));
    }

    [Fact]
    public void AnArchiveThatIsNotPmTilesVersion3IsRefused()
    {
        byte[] archive = TinyPmTiles.Build([new FakePlace(1, Lat, Lon, "AA")]);
        archive[7] = 2;

        Assert.Throws<InvalidDataException>(() =>
            PmTilesReader.ParseHeader(archive)
        );
        Assert.Throws<InvalidDataException>(() =>
            PmTilesReader.ParseHeader(new byte[10])
        );
    }

    [Fact]
    public void TheVectorTileReaderReadsPointsOfTheNamedLayerOnly()
    {
        (int tileX, int tileY) = TinyPmTiles.TileOf(Lat, Lon);
        byte[] tile = TinyPmTiles.EncodeTile(
            tileX,
            tileY,
            [new FakePlace(7, Lat, Lon, "AA"), new FakePlace(8, Lat, Lon, null)]
        );

        List<GeoNamesPoint> points = MvtPointReader.Read(
            tile,
            "places",
            TinyPmTiles.Zoom,
            tileX,
            tileY
        );

        Assert.Equal(
            [(7L, "AA"), (8L, "")],
            points.Select(point => (point.Id, point.Country))
        );
        Assert.All(points, point =>
            Assert.True(
                Math.Abs(point.Latitude - Lat) < 0.0001
                    && Math.Abs(point.Longitude - Lon) < 0.0001
            )
        );
        Assert.Empty(
            MvtPointReader.Read(tile, "water", TinyPmTiles.Zoom, tileX, tileY)
        );
        Assert.Throws<InvalidDataException>(() =>
            MvtPointReader.Read(
                tile[..(tile.Length - 5)],
                "places",
                TinyPmTiles.Zoom,
                tileX,
                tileY
            )
        );
    }

    [Fact]
    public void TheOptionsRefuseAnEmptyFileAndABadContainerNameAndDefaultToTheDataFolder()
    {
        PlacesOptionsValidator validator = new();

        Assert.True(validator.Validate(null, new PlacesOptions()).Succeeded);
        Assert.True(
            validator.Validate(null, new PlacesOptions { File = " " }).Failed
        );
        Assert.True(
            validator
                .Validate(
                    null,
                    new PlacesOptions { ContainerName = "Bad_Name" }
                )
                .Failed
        );
        Assert.EndsWith(
            Path.Combine(".nasha-data", "geonames", "allCountries.pmtiles"),
            new PlacesOptions().ResolvedFile,
            StringComparison.Ordinal
        );
    }
}
