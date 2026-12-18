/*
 * Module Name
 *
 *      GpsFixDocument.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/position-data.md
 *
 * Abstract
 *
 *      A GPS fix as it is stored: the Cosmos item and the Sqlite body. The
 *      time is a JSON integer of epoch milliseconds written here, not through
 *      StorageJson's date converter.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NashaLib.Tracking;

internal sealed record GpsFixDocument(
    string Id,
    string VesselId,
    string Day,
    string Type,
    string Source,
    GpsFixSourceKind SourceKind,
    string SourceGpsFixId,
    long Time,
    double Lat,
    double Lon,
    double? AltM,
    double? SogMps,
    double? CogDegTrue,
    bool Valid,
    string? RawRef
)
{
    public const string GpsFixType = "gpsFix";

    // camelCase with the enum as its name; no date converter, so `time` stays a
    // plain integer.
    public static JsonSerializerOptions JsonOptions { get; } =
        new(JsonSerializerDefaults.Web)
        {
            Converters =
            {
                new JsonStringEnumConverter(JsonNamingPolicy.CamelCase),
            },
        };

    // Stores validate first, so a bad GPS fix here is a bug and throws.
    public static GpsFixDocument From(GpsFix gpsFix)
    {
        ArgumentNullException.ThrowIfNull(gpsFix);

        if (gpsFix.Check() is { } error)
        {
            throw new ArgumentException(error.Message, nameof(gpsFix));
        }

        return new GpsFixDocument(
            gpsFix.Id,
            gpsFix.VesselId,
            gpsFix.Day,
            GpsFixType,
            gpsFix.Source,
            gpsFix.SourceKind,
            gpsFix.SourceGpsFixId,
            gpsFix.Time.ToUnixTimeMilliseconds(),
            gpsFix.Latitude,
            gpsFix.Longitude,
            gpsFix.AltitudeM,
            gpsFix.SogMps,
            gpsFix.CogDegTrue,
            gpsFix.Valid,
            gpsFix.RawRef
        );
    }

    public GpsFix ToGpsFix() =>
        new(
            VesselId,
            Source,
            SourceKind,
            SourceGpsFixId,
            DateTimeOffset.FromUnixTimeMilliseconds(Time),
            Lat,
            Lon,
            Valid
        )
        {
            AltitudeM = AltM,
            SogMps = SogMps,
            CogDegTrue = CogDegTrue,
            RawRef = RawRef,
        };

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    public static GpsFixDocument FromJson(string json) =>
        JsonSerializer.Deserialize<GpsFixDocument>(json, JsonOptions)
        ?? throw new JsonException("A stored GPS fix was empty.");
}
