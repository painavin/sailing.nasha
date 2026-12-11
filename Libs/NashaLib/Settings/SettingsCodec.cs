/*
 * Module Name
 *
 *      SettingsCodec.cs
 *
 *      Wire form to stored form and back: the one difference is an Instant, which the document keeps as epoch
 *      milliseconds (decision #83) and the API and the options binding see as ISO 8601 in UTC. Also the per-setting ETag.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using NashaLib.Common;


namespace NashaLib.Settings;

public static class SettingsCodec
{
    public const string DefaultETag = "\"default\"";

    public static JsonNode? Encode(SettingDefinition definition, JsonNode? wire)
    {
        if (definition.Type != SettingType.Instant || wire is null)
        {
            return wire?.DeepClone();
        }

        DateTimeOffset instant = DateTimeOffset.ParseExact(wire.GetValue<string>(), "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
        return JsonValue.Create(StoredInstant.ToEpochMilliseconds(instant));
    }

    // A stored value of the wrong shape throws: it was written by something other than the validated path.
    public static JsonNode? Decode(SettingDefinition definition, JsonNode? stored)
    {
        if (definition.Type != SettingType.Instant || stored is null)
        {
            return stored?.DeepClone();
        }

        return JsonValue.Create(SettingValidator.FormatInstant(StoredInstant.FromEpochMilliseconds(stored.GetValue<long>())));
    }

    // A short hash of the stored value (not of the whole document), so saving one setting never stales another's ETag.
    public static string ETagOf(JsonNode? wire)
    {
        if (wire is null)
        {
            return DefaultETag;
        }

        byte[] bytes = SHA256.HashData(Encoding.UTF8.GetBytes(wire.ToJsonString()));
        return $"\"{Convert.ToHexString(bytes, 0, 8).ToLowerInvariant()}\"";
    }

    public static bool SameETag(string? sent, string current) =>
        sent is not null && string.Equals(Normalise(sent), Normalise(current), StringComparison.Ordinal);

    public static bool SameValue(JsonNode? left, JsonNode? right) =>
        left is null || right is null ? left is null && right is null : JsonNode.DeepEquals(left, right);

    private static string Normalise(string etag)
    {
        string text = etag.Trim();
        if (text.StartsWith("W/", StringComparison.Ordinal))
        {
            text = text[2..];
        }

        return text.Trim('"');
    }
}
