/*
 * Module Name
 *
 *      StorageJson.cs
 *
 * Abstract
 *
 *      The System.Text.Json settings for what the stores write (Cosmos documents, audit lines): camelCase, the
 *      contract's string enums, and every date as UTC epoch milliseconds (Q3, decision #81).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NashaLib.Storage;

internal static class StorageJson
{
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
    {
        Converters = { new UtcDateTimeOffsetConverter() },

        // Non-ASCII stays UTF-8, not \uXXXX (3 bytes a character, not 6), which the note size budget counts on (architecture §8); the data is never put in HTML.
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
}

// Q3, decision #81: every stored date is UTC epoch milliseconds (int64); ticks below a millisecond are dropped. Reads also accept
// the earlier fixed-width ISO text, which old documents and the write-once audit blobs still hold.
internal sealed class UtcDateTimeOffsetConverter : JsonConverter<DateTimeOffset>
{
    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.Number
            ? StoredInstant.FromEpochMilliseconds(reader.GetInt64())
            : reader.GetDateTimeOffset().ToUniversalTime();

    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteNumberValue(StoredInstant.ToEpochMilliseconds(value));
    }
}
