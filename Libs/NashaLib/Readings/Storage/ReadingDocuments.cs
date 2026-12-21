/*
 * Module Name
 *
 *      ReadingDocuments.cs
 *
 * Reference
 *
 *      docs/architecture/readings/readings.md section 3
 *
 * Abstract
 *
 *      The seam between the readings store and a database (Cosmos container
 *      readings, a SQLite table, memory), and the mapping of series, readings
 *      and the meta document to JSON. Dates are UTC epoch milliseconds.
 *      Only a reading document carries `ttl`.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;

namespace NashaLib.Readings;

internal sealed record StoredReadingDocument(JsonObject Body, string Version);

internal enum ReadingWriteStatus
{
    Ok,
    AlreadyExists,
    NotFound,
    VersionChanged,
}

internal enum ReadingQueryKind
{
    Series,

    // Newest first, with From, To and After.
    Readings,

    // Ids only, for the delete cascade.
    ReadingIds,
}

internal sealed record ReadingDocQuery(string VesselId, ReadingQueryKind Kind)
{
    public string? SeriesId { get; init; }

    public DateTimeOffset? From { get; init; }

    public DateTimeOffset? To { get; init; }

    public DateTimeOffset? AfterAt { get; init; }

    public string? AfterId { get; init; }

    public int Limit { get; init; } = ReadingLimits.MaxHistoryItems;
}

internal interface IReadingDocuments
{
    // The most documents one batch delete takes (a Cosmos transactional
    // batch holds 100).
    const int MaxBatch = 100;

    Task<StoredReadingDocument?> ReadAsync(
        string vesselId,
        string id,
        CancellationToken cancellationToken
    );

    Task<ReadingWriteStatus> CreateAsync(
        string vesselId,
        JsonObject document,
        CancellationToken cancellationToken
    );

    Task<ReadingWriteStatus> ReplaceAsync(
        string vesselId,
        JsonObject document,
        string version,
        CancellationToken cancellationToken
    );

    Task<ReadingWriteStatus> DeleteAsync(
        string vesselId,
        string id,
        CancellationToken cancellationToken
    );

    // Ids that are gone already are fine.
    Task DeleteBatchAsync(
        string vesselId,
        IReadOnlyList<string> ids,
        CancellationToken cancellationToken
    );

    Task<IReadOnlyList<StoredReadingDocument>> QueryAsync(
        ReadingDocQuery query,
        CancellationToken cancellationToken
    );
}

internal static class ReadingDocumentMapping
{
    public const string IdProperty = "id";

    public const string VesselProperty = "vesselId";

    public const string TypeProperty = "type";

    public const string SeriesIdProperty = "seriesId";

    public const string AtProperty = "at";

    public const string TtlProperty = "ttl";

    public const string SeriesType = "series";

    public const string ReadingType = "reading";

    public const string MetaType = "meta";

    public const string MetaId = "meta";

    public static JsonObject ToDocument(ReadingSeries series)
    {
        JsonObject document = new()
        {
            [IdProperty] = ReadingIds.ForSeries(series.Id),
            [VesselProperty] = series.VesselId,
            [TypeProperty] = SeriesType,
            ["name"] = series.Name,
            ["kind"] = series.Kind.ToString().ToLowerInvariant(),
            ["unit"] = series.Unit,
            ["category"] = series.Category.ToString(),
            ["audience"] = series.Audience.ToString(),
            ["createdAt"] = Ms(series.CreatedAt),
        };
        if (series.Feed is { } feed)
        {
            document["feed"] = new JsonObject
            {
                ["path"] = feed.Path,
                ["scale"] = feed.Scale,
                ["offset"] = feed.Offset,
            };
        }

        if (series.Latest is { } latest)
        {
            document["latest"] = new JsonObject
            {
                ["value"] = latest.Value,
                [AtProperty] = Ms(latest.At),
                ["source"] = SourceName(latest.Source),
                ["key"] = latest.Key,
            };
        }

        if (series.LastHistory is { } mark)
        {
            document["lastHistory"] = new JsonObject
            {
                [AtProperty] = Ms(mark.At),
                ["value"] = mark.Value,
                ["step"] = mark.Step,
            };
        }

        return document;
    }

    public static ReadingSeries ToSeries(JsonObject document)
    {
        string id = Text(document, IdProperty);
        if (!id.StartsWith(ReadingIds.SeriesPrefix, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"Readings document {id} is not a series."
            );
        }

        return new ReadingSeries(
            Text(document, VesselProperty),
            id[ReadingIds.SeriesPrefix.Length..],
            Text(document, "name"),
            Enum.Parse<SeriesKind>(Text(document, "kind"), ignoreCase: true),
            Text(document, "unit"),
            Instant(document, "createdAt")
        )
        {
            Category = SeriesCategories.Read(
                document["category"]?.GetValue<string>()
            ),
            Audience = SeriesAudiences.Read(
                document["audience"]?.GetValue<string>()
            ),
            Feed = document["feed"] is JsonObject feed
                ? new SeriesFeed(
                    Text(feed, "path"),
                    feed["scale"]!.GetValue<double>(),
                    feed["offset"]!.GetValue<double>()
                )
                : null,
            Latest = document["latest"] is JsonObject latest
                ? new LatestReading(
                    latest["value"]!.GetValue<double>(),
                    Instant(latest, AtProperty),
                    ParseSource(Text(latest, "source")),
                    latest["key"]?.GetValue<string>()
                )
                : null,
            LastHistory = document["lastHistory"] is JsonObject mark
                ? new HistoryMark(
                    Instant(mark, AtProperty),
                    mark["value"]!.GetValue<double>(),
                    mark["step"]!.GetValue<double>()
                )
                : null,
        };
    }

    // `ttlSeconds` goes on a reading document and on nothing else.
    public static JsonObject ToDocument(Reading reading, int ttlSeconds) =>
        new()
        {
            [IdProperty] = reading.Id,
            [VesselProperty] = reading.VesselId,
            [TypeProperty] = ReadingType,
            [SeriesIdProperty] = reading.SeriesId,
            ["value"] = reading.Value,
            [AtProperty] = Ms(reading.At),
            ["source"] = SourceName(reading.Source),
            ["key"] = reading.Key,
            [TtlProperty] = ttlSeconds,
        };

    public static Reading ToReading(JsonObject document) =>
        new(
            Text(document, VesselProperty),
            Text(document, SeriesIdProperty),
            document["value"]!.GetValue<double>(),
            Instant(document, AtProperty),
            ParseSource(Text(document, "source")),
            document["key"]?.GetValue<string>()
        );

    public const string PointsProperty = "points";

    // A new hour document holding the one point.
    public static JsonObject ToHourDocument(Reading point, int ttlSeconds)
    {
        DateTimeOffset hour = new(
            point.At.UtcDateTime.Date.AddHours(point.At.UtcDateTime.Hour),
            TimeSpan.Zero
        );
        return new JsonObject
        {
            [IdProperty] = ReadingIds.ForHour(point.SeriesId, point.At),
            [VesselProperty] = point.VesselId,
            [TypeProperty] = ReadingType,
            [SeriesIdProperty] = point.SeriesId,
            [AtProperty] = Ms(hour),
            [PointsProperty] = new JsonArray(ToPoint(point)),
            [TtlProperty] = ttlSeconds,
        };
    }

    private static JsonObject ToPoint(Reading point) =>
        new()
        {
            [AtProperty] = Ms(point.At),
            ["min"] = point.Min ?? point.Value,
            ["avg"] = point.Value,
            ["max"] = point.Max ?? point.Value,
            ["source"] = SourceName(point.Source),
            ["key"] = point.Key,
        };

    // The hour document with the point put in (replacing the one of its
    // minute); false when it was there already, exactly as it is.
    public static bool PutPoint(JsonObject hour, Reading point)
    {
        JsonArray points = hour[PointsProperty] as JsonArray ?? [];
        JsonObject wanted = ToPoint(point);
        long at = Ms(point.At);
        for (int pointIdx = 0; pointIdx < points.Count; pointIdx++)
        {
            if (
                points[pointIdx] is JsonObject have
                && have[AtProperty]!.GetValue<long>() == at
            )
            {
                if (have.ToJsonString() == wanted.ToJsonString())
                {
                    return false;
                }

                points[pointIdx] = wanted;
                hour[PointsProperty] = points;
                return true;
            }
        }

        points.Add(wanted);
        hour[PointsProperty] = points;
        return true;
    }

    // The point of that minute takes the value as its average, widened to
    // hold it; false if the hour has no such point.
    public static bool CorrectPoint(
        JsonObject hour,
        DateTimeOffset at,
        double value
    )
    {
        foreach (
            JsonObject point in (
                hour[PointsProperty] as JsonArray ?? []
            ).OfType<JsonObject>()
        )
        {
            if (point[AtProperty]!.GetValue<long>() == Ms(at))
            {
                point["avg"] = value;
                point["min"] = Math.Min(
                    point["min"]!.GetValue<double>(),
                    value
                );
                point["max"] = Math.Max(
                    point["max"]!.GetValue<double>(),
                    value
                );
                return true;
            }
        }

        return false;
    }

    // The hour's points as readings, newest first.
    public static IEnumerable<Reading> PointsOf(JsonObject hour) =>
        (hour[PointsProperty] as JsonArray ?? [])
            .OfType<JsonObject>()
            .Select(point => new Reading(
                Text(hour, VesselProperty),
                Text(hour, SeriesIdProperty),
                point["avg"]!.GetValue<double>(),
                Instant(point, AtProperty),
                ParseSource(Text(point, "source")),
                point["key"]?.GetValue<string>()
            )
            {
                IsPoint = true,
                Min = point["min"]!.GetValue<double>(),
                Max = point["max"]!.GetValue<double>(),
            })
            .OrderByDescending(reading => reading.At);

    public static JsonObject ToDocument(ReadingsMeta meta) =>
        new()
        {
            [IdProperty] = MetaId,
            [VesselProperty] = meta.VesselId,
            [TypeProperty] = MetaType,
            ["recordedPathsVersion"] = meta.RecordedPathsVersion,
            ["seen"] = new JsonArray([
                .. meta.Seen.Select(seen =>
                    (JsonNode)
                        new JsonObject
                        {
                            ["path"] = seen.Path,
                            [AtProperty] = Ms(seen.At),
                        }
                ),
            ]),
        };

    public static ReadingsMeta ToMeta(JsonObject document) =>
        new(
            Text(document, VesselProperty),
            document["recordedPathsVersion"]!.GetValue<int>(),
            [
                .. (document["seen"] as JsonArray ?? [])
                    .OfType<JsonObject>()
                    .Select(seen => new SeenPath(
                        Text(seen, "path"),
                        Instant(seen, AtProperty)
                    )),
            ]
        );

    public static string SourceName(ReadingSource source) =>
        source.ToString().ToLowerInvariant();

    private static ReadingSource ParseSource(string text) =>
        Enum.Parse<ReadingSource>(text, ignoreCase: true);

    private static long Ms(DateTimeOffset value) =>
        StoredInstant.ToEpochMilliseconds(value);

    private static string Text(JsonObject node, string name) =>
        node[name]?.GetValue<string>()
        ?? throw new InvalidDataException(
            $"A readings document has no '{name}'."
        );

    private static DateTimeOffset Instant(JsonObject node, string name) =>
        StoredInstant.TryRead(node[name], out DateTimeOffset value)
            ? value
            : throw new InvalidDataException(
                $"A readings document has no date '{name}'."
            );
}

// Opaque to callers: the last reading's time and id.
public static class ReadingCursor
{
    public static string Encode(DateTimeOffset at, string id) =>
        Convert.ToBase64String(
            Encoding.UTF8.GetBytes(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{at.ToUnixTimeMilliseconds()}|{id}"
                )
            )
        );

    public static bool TryDecode(
        string? cursor,
        out DateTimeOffset at,
        out string id
    )
    {
        at = default;
        id = string.Empty;
        if (string.IsNullOrEmpty(cursor) || cursor.Length > 300)
        {
            return false;
        }

        try
        {
            string text = Encoding.UTF8.GetString(
                Convert.FromBase64String(cursor)
            );
            int bar = text.IndexOf('|', StringComparison.Ordinal);
            if (
                bar <= 0
                || !long.TryParse(
                    text.AsSpan(0, bar),
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out long milliseconds
                )
                || milliseconds
                    > DateTimeOffset.MaxValue.ToUnixTimeMilliseconds()
            )
            {
                return false;
            }

            at = DateTimeOffset.FromUnixTimeMilliseconds(milliseconds);
            id = text[(bar + 1)..];
            return id.StartsWith(
                ReadingIds.ReadingPrefix,
                StringComparison.Ordinal
            );
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
