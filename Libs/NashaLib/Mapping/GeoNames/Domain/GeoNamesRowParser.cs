/*
 * Module Name
 *
 *      GeoNamesRowParser.cs
 *
 * Abstract
 *
 *      Reads one line of GeoNames allCountries.txt into a Place; a malformed
 *      line is reported, never thrown.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Globalization;

namespace NashaLib.Mapping.GeoNames;

public static class GeoNamesRowParser
{
    public const int ColumnCount = 19;

    // Columns: 0 geonameid, 1 name, 4 latitude, 5 longitude, 6 feature class, 7
    // feature code, 8 country code, 14 population.
    public static bool TryParse(ReadOnlySpan<char> line, out Place place)
    {
        place = null!;
        Span<Range> columns = stackalloc Range[ColumnCount + 1];
        if (line.Split(columns, '\t') != ColumnCount)
        {
            return false;
        }

        CultureInfo invariant = CultureInfo.InvariantCulture;
        ReadOnlySpan<char> name = line[columns[1]];
        if (
            name.IsEmpty
            || !long.TryParse(
                line[columns[0]],
                NumberStyles.None,
                invariant,
                out long id
            )
            || !double.TryParse(
                line[columns[4]],
                NumberStyles.Float,
                invariant,
                out double lat
            )
            || !double.TryParse(
                line[columns[5]],
                NumberStyles.Float,
                invariant,
                out double lon
            )
            || !double.IsFinite(lat)
            || !double.IsFinite(lon)
            || lat is < -90 or > 90
            || lon is < -180 or > 180
        )
        {
            return false;
        }

        long population = 0;
        ReadOnlySpan<char> populationText = line[columns[14]];
        if (
            !populationText.IsEmpty
            && !long.TryParse(
                populationText,
                NumberStyles.None,
                invariant,
                out population
            )
        )
        {
            return false;
        }

        string featureClass = new(line[columns[6]]);
        string featureCode = new(line[columns[7]]);
        ReadOnlySpan<char> country = line[columns[8]];
        place = new Place(
            id,
            new string(name),
            lat,
            lon,
            PlaceKinds.Of(featureClass, featureCode),
            featureClass,
            featureCode,
            country.IsEmpty ? null : new string(country),
            population
        );
        return true;
    }
}
