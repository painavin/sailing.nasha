/*
 * Module Name
 *
 *      StorageJson.cs
 *
 * Abstract
 *
 *      The System.Text.Json settings for what the stores write (Cosmos documents, audit lines): camelCase, the
 *      contract's string enums, and every date as UTC epoch milliseconds (docs/architecture/common/time-and-dates.md section 1).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NashaLib.Common;

internal static class StorageJson
{
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
    {
        Converters = { new UtcDateTimeOffsetConverter() },

        // Non-ASCII stays UTF-8, not \uXXXX (3 bytes a character, not 6), which the note size budget counts on (docs/architecture/logbook/logbook.md section 9); the data is never put in HTML.
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
}

// docs/architecture/common/time-and-dates.md section 1: every stored date is UTC epoch milliseconds (int64); ticks below a millisecond are dropped. Text is refused
// (the JsonException carries the path; the document mapping adds the document id).
internal sealed class UtcDateTimeOffsetConverter : JsonConverter<DateTimeOffset>
{
    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.Number && reader.TryGetInt64(out long milliseconds) && StoredInstant.TryFromMilliseconds(milliseconds, out DateTimeOffset instant)
            ? instant
            : throw new JsonException(StoredInstant.NotEpoch("a date field", reader.TokenType == JsonTokenType.String ? reader.GetString()! : reader.TokenType.ToString()).Message);

    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteNumberValue(StoredInstant.ToEpochMilliseconds(value));
    }
}
