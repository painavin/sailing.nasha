/*
 * Module Name
 *
 *      StorageJson.cs
 *
 * Abstract
 *
 *      The System.Text.Json settings for what the stores write (Cosmos documents, audit lines): camelCase, the
 *      contract's string enums, and every date as fixed-width UTC (Q3).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NashaLib.Storage;

internal static class StorageJson
{
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
    {
        Converters = { new UtcDateTimeOffsetConverter(), new StoredProjectStatusConverter() },
    };
}

// Fixed width and always UTC, as Cosmos recommends, so ORDER BY on the string is chronological order.
internal sealed class UtcDateTimeOffsetConverter : JsonConverter<DateTimeOffset>
{
    public const string Format = "yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'";

    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.GetDateTimeOffset().ToUniversalTime();

    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(value.ToUniversalTime().ToString(Format, CultureInfo.InvariantCulture));
    }
}
