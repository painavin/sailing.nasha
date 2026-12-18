/*
 * Module Name
 *
 *      GeoNamesRowFixtures.cs
 *
 * Abstract
 *
 *      Fabricated GeoNames rows for the row-parsing tests.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;

namespace NashaLib.Tests;

internal static class GeoNamesRowFixtures
{
    // The 19 GeoNames columns; only the ones the index reads are filled.
    public static string Row(
        long id,
        string name,
        string lat,
        string lon,
        string featureClass,
        string featureCode,
        string country = "VG",
        string population = "0"
    ) =>
        string.Join(
            '\t',
            id,
            name,
            name,
            string.Empty,
            lat,
            lon,
            featureClass,
            featureCode,
            country,
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty,
            population,
            string.Empty,
            string.Empty,
            "America/Tortola",
            "2020-01-01"
        );

    public static readonly string[] GoodRows =
    [
        Row(1, "Cay One", "18.5", "-64.5", "T", "ISLET"),
        Row(2, "Bay Two", "18.5", "-64.4", "H", "BAY"),
        Row(3, "Marina Three", "18.4", "-64.6", "S", "MAR"),
        Row(4, "Anchor Four", "18.45", "-64.55", "H", "ANCH"),
        Row(5, "Harbour Five", "18.46", "-64.52", "H", "HBR"),
        Row(6, "Town Six", "18.7", "-64.3", "P", "PPL", "VG", "1200"),
        Row(7, "Region Seven", "18.0", "-64.0", "A", "ADM1"),
        Row(8, "Hamlet Eight", "18.2", "-64.2", "P", "PPLH"),
        Row(9, "Hill Nine", "18.3", "-64.45", "T", "HLL"),
        Row(10, "Edge West", "18.5", "-64.00001", "T", "ISL"),
        Row(11, "Edge East", "18.5", "-63.99999", "T", "ISL"),
        Row(12, "South Point", "-33.9", "151.2", "T", "CAPE", "AU"),
        Row(13, "Pole", "90", "0", "T", "MT", string.Empty),
        Row(14, "Dateline East", "0", "180", "T", "ISL", "ZZ"),
        Row(15, "Dateline West", "0", "-180", "T", "ISL", "ZZ"),
        Row(16, "Quote \"Name\" \\ back", "10.5", "20.5", "S", "HTL", "ZZ"),
        Row(17, "Café Ünï", "10.6", "20.6", "S", "HTL", "ZZ"),
        Row(18, "Near Origin", "-0.5", "-0.5", "H", "COVE", "ZZ"),
    ];

    // Short row, bad latitude, latitude out of range, longitude out of range, a
    // tab inside the name (an extra column).
    public static readonly string[] BadRows =
    [
        "19\tShort\tShort",
        Row(20, "Bad Number", "abc", "1", "T", "ISL"),
        Row(21, "Too North", "95", "1", "T", "ISL"),
        Row(22, "Too East", "1", "181", "T", "ISL"),
        Row(23, "Tab\tInside", "1", "1", "T", "ISL"),
    ];
}
