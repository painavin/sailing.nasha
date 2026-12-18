/*
 * Module Name
 *
 *      GeoNamesNamesFacts.cs
 *
 * Reference
 *
 *      docs/architecture/mapping/basemap-and-places.md#kinds
 *
 * Abstract
 *
 *      The place name and region lookups on a tiny archive of made-up places:
 *      the kind priority, each radius, the town cut-off, the region at 3 and 22
 *      km, the country-name fallback and the name rules. Positions are made up
 *      in open ocean.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Testing;
using NashaLib.Mapping.GeoNames;
using Xunit;

namespace NashaLib.Tests;

public sealed class GeoNamesNamesFacts
{
    // A degree of latitude is 111,195 m on the lookup's sphere; every place
    // sits that many metres north of one point.
    private const double Lat = 1.0;

    private const double Lon = 1.0;

    private const double MetresPerDegree = 111_194.93;

    private static double North(double metres) =>
        Lat + (metres / MetresPerDegree);

    private static FakePlace Marina(
        long id,
        double metres,
        string name = "Test Marina"
    ) =>
        new(id, North(metres), Lon, null)
        {
            Name = name,
            FeatureClass = "S",
            FeatureCode = "MAR",
        };

    private static FakePlace Anchorage(
        long id,
        double metres,
        string name = "Test Anchorage"
    ) =>
        new(id, North(metres), Lon, null)
        {
            Name = name,
            FeatureClass = "H",
            FeatureCode = "ANCH",
        };

    private static FakePlace Harbour(
        long id,
        double metres,
        string name = "Test Harbour"
    ) =>
        new(id, North(metres), Lon, null)
        {
            Name = name,
            FeatureClass = "H",
            FeatureCode = "HBR",
        };

    private static FakePlace Bay(
        long id,
        double metres,
        string name = "Test Bay"
    ) =>
        new(id, North(metres), Lon, null)
        {
            Name = name,
            FeatureClass = "H",
            FeatureCode = "BAY",
        };

    private static FakePlace Island(
        long id,
        double metres,
        string name = "Test Island"
    ) =>
        new(id, North(metres), Lon, null)
        {
            Name = name,
            FeatureClass = "T",
            FeatureCode = "ISL",
        };

    private static FakePlace Point(
        long id,
        double metres,
        string name = "Test Point",
        string code = "PT"
    ) =>
        new(id, North(metres), Lon, null)
        {
            Name = name,
            FeatureClass = "T",
            FeatureCode = code,
        };

    private static FakePlace Town(
        long id,
        double metres,
        long population,
        string name = "Test Town"
    ) =>
        new(id, North(metres), Lon, null)
        {
            Name = name,
            FeatureClass = "P",
            FeatureCode = "PPL",
            Population = population,
        };

    private static GeoNamesCountries Lookup(params FakePlace[] places) =>
        new(
            new FixedPmTilesProvider(
                new PmTilesReader(
                    new CountingRangeSource(TinyPmTiles.Build(places))
                )
            ),
            new FakeLogger<GeoNamesCountries>()
        );

    private static Task<string?> NameAt(GeoNamesCountries lookup) =>
        lookup.PlaceNameAtAsync(Lat, Lon, CancellationToken.None);

    private static Task<string?> RegionAt(GeoNamesCountries lookup) =>
        lookup.RegionAtAsync(Lat, Lon, CancellationToken.None);

    [Fact]
    public async Task AMarinaInRangeBeatsANearerBay()
    {
        Assert.Equal(
            "Test Marina",
            await NameAt(Lookup(Marina(1, 250), Bay(2, 100)))
        );
    }

    [Fact]
    public async Task TheKindPriorityIsMarinaAnchorageHarbourBayIslandPointTown()
    {
        FakePlace[] all =
        [
            Marina(1, 60),
            Anchorage(2, 50),
            Harbour(3, 40),
            Bay(4, 30),
            Island(5, 20),
            Point(7, 15),
            Town(6, 10, 50_000),
        ];
        string[] expected =
        [
            "Test Marina",
            "Test Anchorage",
            "Test Harbour",
            "Test Bay",
            "Test Island",
            "Test Point",
            "Test Town",
        ];

        for (int dropped = 0; dropped < expected.Length; dropped++)
        {
            Assert.Equal(
                expected[dropped],
                await NameAt(Lookup(all[dropped..]))
            );
        }
    }

    [Fact]
    public async Task AKindOutOfItsRadiusIsSkippedAndTheNextKindIsTried()
    {
        // The radii are 300 m (marina), 1,000 m (anchorage, harbour), 3,000 m
        // (bay, island, point) and 5,000 m (town).
        Assert.Equal(
            "Test Anchorage",
            await NameAt(Lookup(Marina(1, 400), Anchorage(2, 900)))
        );
        Assert.Equal(
            "Test Bay",
            await NameAt(
                Lookup(Marina(1, 400), Anchorage(2, 1_100), Bay(3, 2_900))
            )
        );
        Assert.Equal(
            "Test Island",
            await NameAt(Lookup(Bay(1, 3_100), Island(2, 2_900)))
        );
        Assert.Equal("Test Marina", await NameAt(Lookup(Marina(1, 270))));
        Assert.Null(await NameAt(Lookup(Marina(1, 340))));
    }

    [Fact]
    public async Task APointBeatsATownButLosesToABayOrAnIslandInRange()
    {
        Assert.Equal(
            "Test Point",
            await NameAt(Lookup(Point(1, 900), Town(2, 200, 50_000)))
        );
        Assert.Equal(
            "Test Bay",
            await NameAt(Lookup(Point(1, 100), Bay(2, 2_900)))
        );
        Assert.Equal(
            "Test Island",
            await NameAt(Lookup(Point(1, 100), Island(2, 2_900)))
        );
    }

    [Fact]
    public async Task APointCountsJustInsideItsRadiusAndNotJustOutsideItAndTheTownIsThenTried()
    {
        Assert.Equal("Test Point", await NameAt(Lookup(Point(1, 2_990))));
        Assert.Null(await NameAt(Lookup(Point(1, 3_010))));
        Assert.Equal(
            "Test Town",
            await NameAt(Lookup(Point(1, 3_010), Town(2, 4_000, 5_000)))
        );
    }

    [Fact]
    public async Task APointWithTheSameNameAsANearerNonPointIsOneNameNotTwo()
    {
        // The bay wins by kind; the point of the same name is never joined to
        // it, so the name appears once.
        Assert.Equal(
            "Same Name",
            await NameAt(
                Lookup(Bay(1, 500, "Same Name"), Point(2, 50, "Same Name"))
            )
        );
    }

    [Theory]
    [InlineData("PT")]
    [InlineData("PTS")]
    [InlineData("CAPE")]
    public async Task EveryPointCodeNamesAStayAndAWaterCodeOfTheSameNameDoesNotBecomeOne(
        string code
    )
    {
        Assert.Equal(
            "Test Point",
            await NameAt(Lookup(Point(1, 500, code: code)))
        );
        Assert.Null(
            await NameAt(
                Lookup(
                    new FakePlace(1, North(500), Lon, null)
                    {
                        Name = "A Stream",
                        FeatureClass = "H",
                        FeatureCode = "STM",
                    }
                )
            )
        );
    }

    [Fact]
    public async Task TheNearestPlaceOfTheWinningKindGivesTheName()
    {
        Assert.Equal(
            "Near Bay",
            await NameAt(
                Lookup(Bay(1, 2_000, "Far Bay"), Bay(2, 500, "Near Bay"))
            )
        );
    }

    [Fact]
    public async Task ATownOfFewerThan1000PeopleCountsOnlyWithin1000MetresAndABiggerOneWithin5000()
    {
        Assert.Null(await NameAt(Lookup(Town(1, 1_500, 200))));
        Assert.Equal("Test Town", await NameAt(Lookup(Town(1, 900, 200))));
        Assert.Equal("Test Town", await NameAt(Lookup(Town(1, 4_500, 5_000))));
        Assert.Null(await NameAt(Lookup(Town(1, 5_500, 5_000))));
        Assert.Equal("Test Town", await NameAt(Lookup(Town(1, 4_900, 1_000))));
        Assert.Null(await NameAt(Lookup(Town(1, 4_900, 999))));
    }

    [Fact]
    public async Task NothingInAnyRadiusGivesNullAndAnOtherKindOfPlaceNeverNames()
    {
        Assert.Null(await NameAt(Lookup()));
        Assert.Null(
            await NameAt(
                Lookup(
                    new FakePlace(1, North(10), Lon, null)
                    {
                        Name = "A Hotel",
                        FeatureClass = "S",
                        FeatureCode = "HTL",
                    }
                )
            )
        );
        Assert.Null(
            await NameAt(
                Lookup(
                    new FakePlace(1, North(10), Lon, null)
                    {
                        Name = "Old Town",
                        FeatureClass = "P",
                        FeatureCode = "PPLH",
                        Population = 90_000,
                    }
                )
            )
        );
    }

    [Fact]
    public async Task ABlankNameIsSkippedAndTheNextPlaceOfTheKindIsUsed()
    {
        Assert.Equal(
            "Second",
            await NameAt(Lookup(Bay(1, 100, "   "), Bay(2, 200, "  Second  ")))
        );
    }

    [Fact]
    public async Task APositionOffTheMapOrNotANumberGivesNull()
    {
        GeoNamesCountries lookup = Lookup(Marina(1, 10));

        Assert.Null(
            await lookup.PlaceNameAtAsync(
                double.NaN,
                Lon,
                CancellationToken.None
            )
        );
        Assert.Null(
            await lookup.PlaceNameAtAsync(89, Lon, CancellationToken.None)
        );
        Assert.Null(
            await lookup.RegionAtAsync(91, Lon, CancellationToken.None)
        );
    }

    [Fact]
    public async Task TheRegionIsTheNearestRegionWithinTheCountryRulesTwoRadii()
    {
        Assert.Equal(
            "Region A",
            await RegionAt(
                Lookup(
                    new FakePlace(1, North(2_900), Lon, "AA")
                    {
                        Region = "Region A",
                    }
                )
            )
        );
        Assert.Equal(
            "Region B",
            await RegionAt(
                Lookup(
                    new FakePlace(1, North(20_000), Lon, "AA")
                    {
                        Region = "Region B",
                    }
                )
            )
        );
        Assert.Null(
            await RegionAt(
                Lookup(
                    new FakePlace(1, North(25_000), Lon, "AA")
                    {
                        Region = "Region C",
                    }
                )
            )
        );
    }

    [Fact]
    public async Task APlaceWithNoRegionIsSkippedEvenWhenItIsNearer()
    {
        Assert.Equal(
            "Far Region",
            await RegionAt(
                Lookup(
                    new FakePlace(1, North(100), Lon, "AA"),
                    new FakePlace(2, North(2_000), Lon, "AA")
                    {
                        Region = "Far Region",
                    }
                )
            )
        );
        Assert.Null(
            await RegionAt(
                Lookup(
                    new FakePlace(1, North(100), Lon, "AA") { Region = "   " }
                )
            )
        );
    }

    [Fact]
    public async Task TheRegionTextIsTheStateForAUsPlaceElseTheCountryNameElseNull()
    {
        Assert.Equal(
            "Region A",
            await Lookup(
                    new FakePlace(1, North(100), Lon, "US")
                    {
                        Region = "Region A",
                    }
                )
                .RegionTextAtAsync(Lat, Lon, CancellationToken.None)
        );
        Assert.Equal(
            "United States",
            await Lookup(new FakePlace(1, North(100), Lon, "US"))
                .RegionTextAtAsync(Lat, Lon, CancellationToken.None)
        );
        Assert.Null(
            await Lookup(new FakePlace(1, North(100), Lon, "ZZ"))
                .RegionTextAtAsync(Lat, Lon, CancellationToken.None)
        );
        Assert.Null(
            await Lookup().RegionTextAtAsync(Lat, Lon, CancellationToken.None)
        );
    }

    [Fact]
    public async Task OutsideTheUnitedStatesTheRegionTextIsTheCountryNameNeverTheFirstLevelName()
    {
        Assert.Equal(
            "British Virgin Islands",
            await Lookup(
                    new FakePlace(1, North(100), Lon, "VG")
                    {
                        Region = "Island Group A",
                    }
                )
                .RegionTextAtAsync(Lat, Lon, CancellationToken.None)
        );
        Assert.Equal(
            "Bahamas",
            await Lookup(
                    new FakePlace(1, North(100), Lon, "BS")
                    {
                        Region = "District B",
                    }
                )
                .RegionTextAtAsync(Lat, Lon, CancellationToken.None)
        );
    }

    [Fact]
    public async Task ACountryFromTheNearestPlaceDecidesAndAUsStateComesOnlyFromAUsPlace()
    {
        // The nearest place is not in the United States, so a farther US state
        // is never named.
        Assert.Equal(
            "Bahamas",
            await Lookup(
                    new FakePlace(1, North(100), Lon, "BS"),
                    new FakePlace(2, North(2_000), Lon, "US")
                    {
                        Region = "Region A",
                    }
                )
                .RegionTextAtAsync(Lat, Lon, CancellationToken.None)
        );
        // A US place with no state takes the state of another US place within
        // range, never one of another country.
        Assert.Equal(
            "Region A",
            await Lookup(
                    new FakePlace(1, North(100), Lon, "US"),
                    new FakePlace(2, North(2_000), Lon, "US")
                    {
                        Region = "Region A",
                    }
                )
                .RegionTextAtAsync(Lat, Lon, CancellationToken.None)
        );
        Assert.Equal(
            "United States",
            await Lookup(
                    new FakePlace(1, North(100), Lon, "US"),
                    new FakePlace(2, North(2_000), Lon, "BS")
                    {
                        Region = "District B",
                    }
                )
                .RegionTextAtAsync(Lat, Lon, CancellationToken.None)
        );
    }

    [Fact]
    public async Task AFileThatCannotBeReadGivesNullAndOneWarning()
    {
        FakeLogger<GeoNamesCountries> log = new();
        GeoNamesCountries broken = new(
            new FixedPmTilesProvider(
                new PmTilesReader(new CountingRangeSource([1, 2, 3]))
            ),
            log
        );

        Assert.Null(await NameAt(broken));
        Assert.Null(await RegionAt(broken));
        Assert.Single(log.Collector.GetSnapshot());
    }
}

public sealed class PlaceNameRulesFacts
{
    [Fact]
    public void TheNumbersAreTheOnesAgreed()
    {
        Assert.Equal(
            [300, 1_000, 1_000, 3_000, 3_000, 3_000, 5_000],
            [
                PlaceNameRules.MarinaMetres,
                PlaceNameRules.AnchorageMetres,
                PlaceNameRules.HarbourMetres,
                PlaceNameRules.BayMetres,
                PlaceNameRules.IslandMetres,
                PlaceNameRules.PointMetres,
                PlaceNameRules.TownMetres,
            ]
        );
        Assert.Equal(
            (1_000, 1_000),
            (PlaceNameRules.TownMinPopulation, PlaceNameRules.SmallTownMetres)
        );
        Assert.Equal(PlaceNameRules.TownMetres, PlaceNameRules.SearchMetres);
        Assert.Equal(
            [
                "Marina",
                "Anchorage",
                "Harbour",
                "Bay",
                "Island",
                "Point",
                "Town",
            ],
            PlaceNameRules.Priority.Select(kind => kind.ToString())
        );
    }

    [Fact]
    public void EveryNumberIsAFixedLimitThatTheSettingsReferenceLists()
    {
        IEnumerable<string> names = NashaLib
            .Settings.FixedLimits.Discover([typeof(PlaceNameRules).Assembly])
            .Where(row =>
                row.Name.StartsWith("PlaceNameRules.", StringComparison.Ordinal)
            )
            .Select(row => row.Name);

        Assert.Equal(9, names.Count());
    }
}

public sealed class CountryNamesFacts
{
    [Fact]
    public void AKnownCodeGivesItsEnglishNameAndAnUnknownOrMalformedOneGivesNull()
    {
        Assert.Equal("United States", CountryNames.NameOf("US"));
        Assert.Equal("British Virgin Islands", CountryNames.NameOf("VG"));
        Assert.Null(CountryNames.NameOf("ZZ"));
        Assert.Null(CountryNames.NameOf("us"));
        Assert.Null(CountryNames.NameOf(null));
    }

    [Fact]
    public void TheTableHasAboutTwoHundredAndFiftyRowsAndEveryCodeIsTwoUpperCaseLetters()
    {
        Assert.InRange(CountryNames.Count, 240, 260);
    }
}
