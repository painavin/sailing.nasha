/*
 * Module Name
 *
 *      PlaceDomainFacts.cs
 *
 * Abstract
 *
 *      The pure rules of the GeoNames places: kinds, haversine, row parsing.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using NashaLib.Mapping.GeoNames;
using Xunit;

namespace NashaLib.Tests;

public sealed class PlaceDomainFacts
{
    [Theory]
    [InlineData("S", "MAR", PlaceKind.Marina)]
    [InlineData("H", "ANCH", PlaceKind.Anchorage)]
    [InlineData("H", "RDST", PlaceKind.Anchorage)]
    [InlineData("H", "HBR", PlaceKind.Harbour)]
    [InlineData("H", "BAY", PlaceKind.Bay)]
    [InlineData("H", "COVE", PlaceKind.Bay)]
    [InlineData("T", "ISLET", PlaceKind.Island)]
    [InlineData("T", "RK", PlaceKind.Island)]
    [InlineData("H", "RF", PlaceKind.Island)]
    [InlineData("T", "PT", PlaceKind.Point)]
    [InlineData("T", "PTS", PlaceKind.Point)]
    [InlineData("T", "CAPE", PlaceKind.Point)]
    [InlineData("H", "PT", PlaceKind.Other)]
    [InlineData("S", "CAPE", PlaceKind.Other)]
    [InlineData("P", "PPL", PlaceKind.Town)]
    [InlineData("P", "PPLA2", PlaceKind.Town)]
    [InlineData("P", "PPLH", PlaceKind.Other)]
    [InlineData("A", "ADM1", PlaceKind.Region)]
    [InlineData("A", "ADM2", PlaceKind.Other)]
    [InlineData("T", "HLL", PlaceKind.Other)]
    [InlineData("", "", PlaceKind.Other)]
    public void EachCodeMapsToItsKindAndTheRestAreOther(
        string featureClass,
        string featureCode,
        PlaceKind expected
    ) => Assert.Equal(expected, PlaceKinds.Of(featureClass, featureCode));

    [Fact]
    public void HaversineIsAboutOneDegreeOfLatitudeAndZeroForTheSamePoint()
    {
        Assert.Equal(111_195, GeoDistance.HaversineMetres(10, 20, 11, 20), 0);
        Assert.Equal(0, GeoDistance.HaversineMetres(10, 20, 10, 20), 6);
        Assert.True(GeoDistance.IsPoint(90, 180));
        Assert.False(GeoDistance.IsPoint(90.1, 0));
        Assert.False(GeoDistance.IsPoint(0, double.NaN));
    }

    [Fact]
    public void AWellFormedRowParsesAndEachMalformedOneIsRefused()
    {
        Assert.True(
            GeoNamesRowParser.TryParse(
                GeoNamesRowFixtures.Row(
                    5,
                    "Town Six",
                    "18.7",
                    "-64.3",
                    "P",
                    "PPL",
                    "VG",
                    "1200"
                ),
                out Place place
            )
        );
        Assert.Equal(
            (5L, "Town Six", PlaceKind.Town, "VG", 1200L),
            (place.Id, place.Name, place.Kind, place.Country, place.Population)
        );

        foreach (string bad in GeoNamesRowFixtures.BadRows)
        {
            Assert.False(GeoNamesRowParser.TryParse(bad, out _), bad);
        }

        Assert.False(
            GeoNamesRowParser.TryParse(
                GeoNamesRowFixtures.Row(
                    5,
                    "X",
                    "1",
                    "1",
                    "T",
                    "ISL",
                    "VG",
                    "12x"
                ),
                out _
            )
        );
        Assert.False(
            GeoNamesRowParser.TryParse(
                GeoNamesRowFixtures.Row(5, string.Empty, "1", "1", "T", "ISL"),
                out _
            )
        );
    }

    [Fact]
    public void AQuoteABackslashAndNonAsciiLettersInANameAreKeptAndEveryGoodFixtureRowParses()
    {
        foreach (string row in GeoNamesRowFixtures.GoodRows)
        {
            Assert.True(GeoNamesRowParser.TryParse(row, out _), row);
        }

        GeoNamesRowParser.TryParse(
            GeoNamesRowFixtures.GoodRows[15],
            out Place quoted
        );
        GeoNamesRowParser.TryParse(
            GeoNamesRowFixtures.GoodRows[16],
            out Place accented
        );
        GeoNamesRowParser.TryParse(
            GeoNamesRowFixtures.GoodRows[12],
            out Place pole
        );
        Assert.Equal("Quote \"Name\" \\ back", quoted.Name);
        Assert.Equal("Café Ünï", accented.Name);
        Assert.Null(pole.Country);
    }
}
