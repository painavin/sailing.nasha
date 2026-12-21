/*
 * Module Name
 *
 *      ReadingsContracts.cs
 *
 * Reference
 *
 *      docs/architecture/readings/readings.md section 5
 *
 * Abstract
 *
 *      The readings API's routes, requests and responses. NashaWeb publishes
 *      them as OpenAPI, and the site's TypeScript types are generated from
 *      that document (never hand-written). The public answer leaves out the
 *      fields only signed-in roles may see (they are not written at all).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using NashaLib.Readings;

namespace NashaApi.Apis;

public static class ReadingsRoutes
{
    // GET /api/readings: no vessel in it, as the public stats route has none.
    public const string Readings = "readings";

    public const string Series =
        "vessels/{vesselId}/readings/series/{seriesId}";

    public const string SeriesReadings = Series + "/readings";

    public const string SeriesLatest = Series + "/latest";

    // The query-string names of GET Readings.
    public const string SeriesParameter = "series";

    public const string FromParameter = "from";

    public const string ToParameter = "to";

    public const string CursorParameter = "cursor";

    public const string LimitParameter = "limit";
}

public sealed record FeedResponse(string Path, double Scale, double Offset);

// The latest value of a series. Audience, Feed and Key are written only in
// the answer for Crew, Editor and Owner.
public sealed record SeriesResponse(
    string Id,
    string Name,
    SeriesKind Kind,
    string Unit,
    SeriesCategory Category,
    double? Value,
    DateTimeOffset? At,
    ReadingSource? Source
)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SeriesAudience? Audience { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FeedResponse? Feed { get; init; }

    // Events only: how many runs started in the last 24 hours.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? RunsLast24Hours { get; init; }

    // The path the latest value came from, null for a manual reading.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Key { get; init; }
}

// A counter's or event's reading, or a gauge's one-minute point (Value is the
// average). For an event Value is the length of the run in seconds and At is
// when it started.
public sealed record ReadingResponse(
    double Value,
    DateTimeOffset At,
    ReadingSource Source,
    string? Key
)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Min { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Max { get; init; }
}

public sealed record ReadingHistoryResponse(
    string SeriesId,
    IReadOnlyList<ReadingResponse> Items,
    string? NextCursor
);

public sealed record ReadingsResponse(IReadOnlyList<SeriesResponse> Series)
{
    // Only with ?series=, and only for Crew, Editor and Owner.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ReadingHistoryResponse? History { get; init; }

    // The Signal K paths the boat sent that are in no series, for the
    // Owner's choice of a feed. Owner only.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? SeenPaths { get; init; }
}

public sealed record FeedRequest(string Path, double Scale, double Offset);

// Kind is for a new series only (counter; absent means counter) and a change
// is a 400.
public sealed record SeriesRequest(string Name, string Unit, FeedRequest? Feed)
{
    public SeriesKind? Kind { get; init; }

    // Absent keeps the series' own (a new one starts as Other).
    public SeriesCategory? Category { get; init; }

    // Absent keeps the series' own (a new one starts as Crew).
    public SeriesAudience? Audience { get; init; }
}

// For a counter or gauge, Value is the reading; for an event it is the length
// of the run in seconds and At is when it started.
public sealed record AddReadingRequest(
    double Value,
    DateTimeOffset At,
    bool AcceptLower = false
);

public sealed record CorrectLatestRequest(double Value);
