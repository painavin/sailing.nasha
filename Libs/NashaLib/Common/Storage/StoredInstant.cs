/*
 * Module Name
 *
 *      StoredInstant.cs
 *
 * Reference
 *
 *      docs/architecture/common/time-and-dates.md section 1
 *
 * Abstract
 *
 *      How a stored date is written and read: UTC epoch milliseconds only.
 *      Sub-millisecond ticks are dropped on write. The old fixed-width ISO text
 *      is recognised only to be refused with a message naming the document.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;

namespace NashaLib.Common;

internal static class StoredInstant
{
    // The text the stores wrote before time-and-dates section 1; the migration
    // recognises exactly this and nothing looser.
    public const string IsoFormat = "yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'";

    public static long ToEpochMilliseconds(DateTimeOffset value) =>
        value.ToUnixTimeMilliseconds();

    public static DateTimeOffset FromEpochMilliseconds(long milliseconds) =>
        DateTimeOffset.FromUnixTimeMilliseconds(milliseconds);

    public static string ToIso(DateTimeOffset value) =>
        value
            .ToUniversalTime()
            .ToString(IsoFormat, CultureInfo.InvariantCulture);

    public static bool IsStoredIso(string? text) =>
        text is not null
        && DateTimeOffset.TryParseExact(
            text,
            IsoFormat,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal,
            out _
        );

    // A JSON number is epoch milliseconds; anything else (text included) is not
    // a stored date.
    public static bool TryRead(JsonNode? node, out DateTimeOffset value)
    {
        value = default;
        if (node is not JsonValue json)
        {
            return false;
        }

        if (json.TryGetValue<long>(out long milliseconds))
        {
            return TryFromMilliseconds(milliseconds, out value);
        }

        return json.TryGetValue<int>(out int small)
            && TryFromMilliseconds(small, out value);
    }

    // For SQLite columns, which hold the epoch number as text.
    public static bool TryParseColumn(string? text, out DateTimeOffset value)
    {
        value = default;
        return long.TryParse(
                text,
                NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture,
                out long milliseconds
            ) && TryFromMilliseconds(milliseconds, out value);
    }

    public static DateTimeOffset ParseColumn(string text, string what) =>
        TryParseColumn(text, out DateTimeOffset value)
            ? value
            : throw NotEpoch(what, text, column: true);

    // A date field of a document: absent or null is null; epoch milliseconds
    // read; anything else throws, naming the document and field.
    public static DateTimeOffset? ReadField(
        JsonNode? node,
        string documentId,
        string field
    )
    {
        if (node is null)
        {
            return null;
        }

        return TryRead(node, out DateTimeOffset value)
            ? value
            : throw NotEpoch(
                $"document {documentId}, field {field}",
                node.ToJsonString()
            );
    }

    // Reads the old fixed-width ISO text, for tests and tools that must
    // recognise it.
    public static DateTimeOffset ParseIso(string text) =>
        DateTimeOffset
            .ParseExact(
                text,
                IsoFormat,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal
            )
            .ToUniversalTime();

    public static InvalidDataException NotEpoch(
        string what,
        string value,
        bool column = false
    ) =>
        new(
            !IsStoredIso(value.Trim('"'))
                ? $"A stored date in {what} is not epoch milliseconds ({value})."
            : column
                ? $"A stored date in {what} is old ISO text ({value}), not epoch milliseconds; rewrite it as epoch milliseconds."
            : $"A stored date in {what} is old ISO text ({value}), not epoch milliseconds; rewrite or re-import the document."
        );

    public static bool TryFromMilliseconds(
        long milliseconds,
        out DateTimeOffset value
    )
    {
        value = default;
        if (
            milliseconds < DateTimeOffset.MinValue.ToUnixTimeMilliseconds()
            || milliseconds > DateTimeOffset.MaxValue.ToUnixTimeMilliseconds()
        )
        {
            return false;
        }

        value = FromEpochMilliseconds(milliseconds);
        return true;
    }
}
