/*
 * Module Name
 *
 *      ReadingModels.cs
 *
 * Reference
 *
 *      docs/architecture/readings/readings.md section 3
 *
 * Abstract
 *
 *      The records of readings: a series (the definition, with a copy of its
 *      latest value), a reading (one stored value of a series), and the
 *      names-only list of Signal K paths seen.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json.Serialization;
using NashaLib.Common;

namespace NashaLib.Readings;

// Only Counter is built; the others are designed in readings section 3.
[JsonConverter(typeof(JsonStringEnumConverter<SeriesKind>))]
public enum SeriesKind
{
    Counter = 1,
    Gauge = 2,
    Event = 3,
}

// The fixed list the stats card groups its tiles by, in this order. A stored
// value that is missing or unknown reads as Other.
[JsonConverter(typeof(JsonStringEnumConverter<SeriesCategory>))]
public enum SeriesCategory
{
    Engines = 1,
    Power = 2,
    Water = 3,
    Fuel = 4,
    Refrigeration = 5,
    Other = 6,
}

public static class SeriesCategories
{
    public static SeriesCategory Read(string? stored) =>
        Enum.TryParse(stored, ignoreCase: true, out SeriesCategory found)
        && Enum.IsDefined(found)
            ? found
            : SeriesCategory.Other;
}

// Who reads a series: a reader sees it when their level is at or above this.
// The order is Public (anonymous, guest), Crew, Lookout, Editor, Owner, and
// each sees everything the one before sees. The Owner chooses it per series; a
// new one starts as Crew.
[JsonConverter(typeof(JsonStringEnumConverter<SeriesAudience>))]
public enum SeriesAudience
{
    Public = 1,
    Crew = 2,
    Lookout = 3,
    Editor = 4,
    Owner = 5,
}

public static class SeriesAudiences
{
    public static SeriesAudience Read(string? stored) =>
        Enum.TryParse(stored, ignoreCase: true, out SeriesAudience found)
        && Enum.IsDefined(found)
            ? found
            : SeriesAudience.Crew;

    // The highest level any of the caller's roles reaches.
    public static SeriesAudience LevelOf(IReadOnlySet<Role> roles)
    {
        SeriesAudience level = SeriesAudience.Public;
        foreach (Role role in roles)
        {
            SeriesAudience reached = role switch
            {
                Role.Crew => SeriesAudience.Crew,
                Role.Lookout => SeriesAudience.Lookout,
                Role.Editor => SeriesAudience.Editor,
                Role.Owner => SeriesAudience.Owner,
                _ => SeriesAudience.Public,
            };
            if (reached > level)
            {
                level = reached;
            }
        }

        return level;
    }

    public static bool CanRead(
        SeriesAudience audience,
        IReadOnlySet<Role> roles
    ) => LevelOf(roles) >= audience;
}

[JsonConverter(typeof(JsonStringEnumConverter<ReadingSource>))]
public enum ReadingSource
{
    Manual = 1,
    Poll = 2,
    Push = 3,
}

// The boat's Signal K path and the scale and offset that turn its SI value
// into the series' unit.
public sealed record SeriesFeed(string Path, double Scale, double Offset);

public sealed record LatestReading(
    double Value,
    DateTimeOffset At,
    ReadingSource Source,
    string? Key
);

// The last history document the feed wrote, so the next one can be thinned.
// Step is the rise since the one before.
public sealed record HistoryMark(DateTimeOffset At, double Value, double Step);

public sealed record ReadingSeries(
    string VesselId,
    string Id,
    string Name,
    SeriesKind Kind,
    string Unit,
    DateTimeOffset CreatedAt
)
{
    public SeriesCategory Category { get; init; } = SeriesCategory.Other;

    public SeriesAudience Audience { get; init; } = SeriesAudience.Crew;

    public SeriesFeed? Feed { get; init; }

    public LatestReading? Latest { get; init; }

    public HistoryMark? LastHistory { get; init; }
}

public sealed record Reading(
    string VesselId,
    string SeriesId,
    double Value,
    DateTimeOffset At,
    ReadingSource Source,
    string? Key
)
{
    // The series, the time (whole seconds) and the source, so a repeated
    // check-in or a double click writes the same document.
    public string Id =>
        IsPoint
            ? ReadingIds.ForPoint(SeriesId, At)
            : ReadingIds.For(SeriesId, At, Source);

    // A gauge's one-minute point: Value is the average, and the point lives
    // in the series' hour document.
    public bool IsPoint { get; init; }

    public double? Min { get; init; }

    public double? Max { get; init; }
}

public static class ReadingIds
{
    public const string SeriesPrefix = "series:";

    public const string ReadingPrefix = "reading:";

    public static string ForSeries(string seriesId) => SeriesPrefix + seriesId;

    // A gauge point is keyed by its minute alone, so a repeat or a second
    // source for that minute is the same point.
    public static string ForPoint(string seriesId, DateTimeOffset at) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"{ReadingPrefix}{seriesId}:g{at.UtcDateTime:yyyyMMdd'T'HHmm}"
        );

    public static bool TryParsePoint(
        string id,
        out string seriesId,
        out DateTimeOffset at
    )
    {
        seriesId = string.Empty;
        at = default;
        string[] parts = id.Split(':');
        return parts.Length == 3
            && parts[0] == "reading"
            && parts[2].StartsWith('g')
            && DateTimeOffset.TryParseExact(
                parts[2][1..],
                "yyyyMMdd'T'HHmm",
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal
                    | DateTimeStyles.AdjustToUniversal,
                out at
            )
            && (seriesId = parts[1]).Length > 0;
    }

    // The hour document that holds up to 60 of a gauge's points.
    public static string ForHour(string seriesId, DateTimeOffset at) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"{ReadingPrefix}{seriesId}:h{at.UtcDateTime:yyyyMMdd'T'HH}"
        );

    public static string For(
        string seriesId,
        DateTimeOffset at,
        ReadingSource source
    ) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"{ReadingPrefix}{seriesId}:{at.UtcDateTime:yyyyMMdd'T'HHmmss'Z'}:{source.ToString().ToLowerInvariant()}"
        );

    // m- and eight lower-case letters or digits, as the site makes them.
    public static bool IsSeriesId(string? id) =>
        id is { Length: 10 }
        && id.StartsWith("m-", StringComparison.Ordinal)
        && AllLowerAlnum(id.AsSpan(2));

    private static bool AllLowerAlnum(ReadOnlySpan<char> text)
    {
        foreach (char letter in text)
        {
            if (!(letter is >= 'a' and <= 'z' || letter is >= '0' and <= '9'))
            {
                return false;
            }
        }

        return true;
    }
}

public sealed record SeenPath(string Path, DateTimeOffset At);

// The one meta document of a vessel: the version of the recorded-paths list
// the boat fetches, and the paths seen that are in no series.
public sealed record ReadingsMeta(
    string VesselId,
    int RecordedPathsVersion,
    IReadOnlyList<SeenPath> Seen
)
{
    public static ReadingsMeta Empty(string vesselId) => new(vesselId, 1, []);
}
