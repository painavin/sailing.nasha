/*
 * Module Name
 *
 *      StoredInstant.cs
 *
 * Abstract
 *
 *      How a stored date is written and read (decision #81): UTC epoch milliseconds, with the earlier fixed-width ISO text
 *      still accepted on every read. Sub-millisecond ticks are dropped on write.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Globalization;
using System.Text.Json.Nodes;

namespace NashaLib.Storage;

internal static class StoredInstant
{
    // The text the stores wrote before decision #81; the migration recognises exactly this and nothing looser.
    public const string IsoFormat = "yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'";

    public static long ToEpochMilliseconds(DateTimeOffset value) => value.ToUnixTimeMilliseconds();

    public static DateTimeOffset FromEpochMilliseconds(long milliseconds) => DateTimeOffset.FromUnixTimeMilliseconds(milliseconds);

    public static string ToIso(DateTimeOffset value) => value.ToUniversalTime().ToString(IsoFormat, CultureInfo.InvariantCulture);

    public static bool IsStoredIso(string? text) =>
        text is not null && DateTimeOffset.TryParseExact(text, IsoFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out _);

    // A JSON number is epoch milliseconds; a string is any ISO text (read as UTC when it names no offset).
    public static bool TryRead(JsonNode? node, out DateTimeOffset value)
    {
        value = default;
        if (node is not JsonValue json)
        {
            return false;
        }

        if (json.TryGetValue<long>(out var milliseconds))
        {
            return TryFromMilliseconds(milliseconds, out value);
        }

        if (json.TryGetValue<int>(out var small))
        {
            return TryFromMilliseconds(small, out value);
        }

        return json.TryGetValue<string>(out var text) && TryParseIso(text, out value);
    }

    // For SQLite columns, which hold either form as text.
    public static bool TryParseColumn(string? text, out DateTimeOffset value)
    {
        value = default;
        if (text is null)
        {
            return false;
        }

        return long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var milliseconds)
            ? TryFromMilliseconds(milliseconds, out value)
            : TryParseIso(text, out value);
    }

    public static DateTimeOffset ParseColumn(string text) =>
        TryParseColumn(text, out var value) ? value : throw new FormatException("A stored date is neither epoch milliseconds nor ISO text.");

    private static bool TryParseIso(string? text, out DateTimeOffset value)
    {
        value = default;
        if (!DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed))
        {
            return false;
        }

        value = parsed.ToUniversalTime();
        return true;
    }

    private static bool TryFromMilliseconds(long milliseconds, out DateTimeOffset value)
    {
        value = default;
        if (milliseconds < DateTimeOffset.MinValue.ToUnixTimeMilliseconds() || milliseconds > DateTimeOffset.MaxValue.ToUnixTimeMilliseconds())
        {
            return false;
        }

        value = FromEpochMilliseconds(milliseconds);
        return true;
    }
}
