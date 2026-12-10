/*
 * Module Name
 *
 *      FixDocument.cs
 *
 * Abstract
 *
 *      A position fix as it is stored (docs/architecture/position-data.md): the Cosmos item and the Sqlite body. The
 *      time is a JSON integer of epoch milliseconds written here, not through StorageJson's date converter.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Text.Json;
using System.Text.Json.Serialization;

using NashaLib.Domain.Tracking;

namespace NashaLib.Storage;

internal sealed record FixDocument(
    string Id,
    string VesselId,
    string Day,
    string Type,
    string Source,
    FixSourceKind SourceKind,
    string SourceFixId,
    long Time,
    double Lat,
    double Lon,
    double? AltM,
    double? SogMps,
    double? CogDegTrue,
    bool Valid,
    string? RawRef)
{
    public const string FixType = "fix";

    // camelCase with the enum as its name; no date converter, so `time` stays a plain integer.
    public static JsonSerializerOptions JsonOptions { get; } = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    // Stores validate first, so a bad fix here is a bug and throws.
    public static FixDocument From(PositionFix fix)
    {
        ArgumentNullException.ThrowIfNull(fix);

        if (fix.Check() is { } error)
        {
            throw new ArgumentException(error.Message, nameof(fix));
        }

        return new FixDocument(
            fix.Id, fix.VesselId, fix.Day, FixType, fix.Source, fix.SourceKind, fix.SourceFixId,
            fix.Time.ToUnixTimeMilliseconds(), fix.Latitude, fix.Longitude, fix.AltitudeM, fix.SogMps, fix.CogDegTrue, fix.Valid, fix.RawRef);
    }

    public PositionFix ToFix() => new(
        VesselId, Source, SourceKind, SourceFixId, DateTimeOffset.FromUnixTimeMilliseconds(Time), Lat, Lon, Valid)
    {
        AltitudeM = AltM,
        SogMps = SogMps,
        CogDegTrue = CogDegTrue,
        RawRef = RawRef,
    };

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    public static FixDocument FromJson(string json) =>
        JsonSerializer.Deserialize<FixDocument>(json, JsonOptions) ?? throw new JsonException("A stored fix was empty.");
}
