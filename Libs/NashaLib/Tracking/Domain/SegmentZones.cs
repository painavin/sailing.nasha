/*
 * Module Name
 *
 *      SegmentZones.cs
 *
 * Reference
 *
 *      docs/architecture/mapping/basemap-and-places.md#index-format-and-the-country-lookup
 *
 * Abstract
 *
 *      The time zone of a position (GeoTimeZone, an offline lookup) and what a
 *      Leg or Stay stores of it. The splitter sets a segment's zones once; an
 *      ordinary run keeps them; a reader derives a missing one from the stored
 *      position. A zone id is coarse location, so it is never part of a public
 *      answer.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Mapping.GeoNames;

namespace NashaLib.Tracking;

public interface IPositionZones
{
    // The IANA id of the zone at the position, or null when the lookup cannot
    // say or the id is not one this machine knows.
    string? ZoneIdAt(double latitude, double longitude);
}

public sealed class GeoPositionZones : IPositionZones
{
    public static GeoPositionZones Instance { get; } = new();

    public string? ZoneIdAt(double latitude, double longitude)
    {
        if (
            double.IsNaN(latitude)
            || double.IsNaN(longitude)
            || Math.Abs(latitude) > 90
            || Math.Abs(longitude) > 180
        )
        {
            return null;
        }

        string id = GeoTimeZone
            .TimeZoneLookup.GetTimeZone(latitude, longitude)
            .Result;
        return SegmentZones.Find(id) is null ? null : id;
    }
}

public interface IPositionCountries
{
    // The ISO 3166-1 alpha-2 code of the country of the nearest GeoNames place,
    // or null when the lookup cannot say.
    Task<string?> CountryAtAsync(
        double latitude,
        double longitude,
        CancellationToken cancellationToken
    );

    // The name of the most useful GeoNames place near a Stay's centre (a
    // marina, an anchorage, a bay, a town), or null; trimmed and capped by the
    // caller.
    Task<string?> PlaceNameAtAsync(
        double latitude,
        double longitude,
        CancellationToken cancellationToken
    ) => Task.FromResult<string?>(null);

    // The place with its kind; a lookup that knows only the name gives no
    // kind.
    async Task<PlaceMatch?> PlaceAtAsync(
        double latitude,
        double longitude,
        CancellationToken cancellationToken
    ) =>
        await PlaceNameAtAsync(latitude, longitude, cancellationToken)
            is { } name
            ? new PlaceMatch(name, null)
            : null;
}

public interface IRegionNames
{
    // The first-level area name (admin1) of the nearest GeoNames place that has
    // one, or null; the caller falls back to the country name.
    Task<string?> RegionAtAsync(
        double latitude,
        double longitude,
        CancellationToken cancellationToken
    );

    // The public region text: the state name for a US place, the country's
    // English name for everywhere else, else null.
    Task<string?> RegionTextAtAsync(
        double latitude,
        double longitude,
        CancellationToken cancellationToken
    );
}

public sealed class NoPositionCountries : IPositionCountries
{
    public static NoPositionCountries Instance { get; } = new();

    public Task<string?> CountryAtAsync(
        double latitude,
        double longitude,
        CancellationToken cancellationToken
    ) => Task.FromResult<string?>(null);
}

public static class SegmentPlaces
{
    // A place name shown on a Stay; longer ones are cut so a bad file cannot
    // fill a document.
    public const int MaxLength = 120;

    // Trimmed, at most MaxLength characters; an empty string reads as absent.
    public static string? OrNull(string? name)
    {
        string? trimmed = name?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null
            : trimmed.Length <= MaxLength ? trimmed
            : trimmed[..MaxLength].TrimEnd();
    }
}

public static class SegmentCountries
{
    // Exactly two upper-case ASCII letters; anything else reads as absent.
    public static bool IsValid(string? code) =>
        code is { Length: 2 }
        && code.All(letter => letter is >= 'A' and <= 'Z');

    public static string? OrNull(string? code) => IsValid(code) ? code : null;
}

public static class SegmentZones
{
    public const string Utc = "Etc/UTC";

    // An id this machine does not know counts as absent: a reader never fails
    // on a stored zone.
    public static TimeZoneInfo? Find(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (TimeZoneNotFoundException)
        {
            return null;
        }
        catch (InvalidTimeZoneException)
        {
            return null;
        }
    }

    // A reader: the stored zone, else the lookup at the stored position (a
    // Stay: its centre), else UTC.
    public static TimeZoneInfo StartZone(Segment segment, IPositionZones lookup)
    {
        ArgumentNullException.ThrowIfNull(segment);

        return Find(segment.StartTimeZone)
            ?? At(segment.Centre ?? segment.StartPosition, lookup);
    }

    public static TimeZoneInfo EndZone(Segment segment, IPositionZones lookup)
    {
        ArgumentNullException.ThrowIfNull(segment);

        return Find(segment.EndTimeZone)
            ?? At(segment.Centre ?? segment.EndPosition, lookup);
    }

    private static TimeZoneInfo At(GeoPoint point, IPositionZones lookup)
    {
        ArgumentNullException.ThrowIfNull(lookup);

        return Find(lookup.ZoneIdAt(point.Latitude, point.Longitude))
            ?? TimeZoneInfo.Utc;
    }
}
