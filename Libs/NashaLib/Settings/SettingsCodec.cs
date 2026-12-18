/*
 * Module Name
 *
 *      SettingsCodec.cs
 *
 *      Wire form to stored form and back: the one difference is an Instant,
 *      which the document keeps as epoch milliseconds and the API and the
 *      options binding see as ISO 8601 in UTC. Also the per-setting ETag.
 *
 * Reference
 *
 *      docs/architecture/common/time-and-dates.md section 1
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

        DateTimeOffset instant = DateTimeOffset.ParseExact(
            wire.GetValue<string>(),
            "yyyy-MM-dd'T'HH:mm:ss'Z'",
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal
        );
        return JsonValue.Create(StoredInstant.ToEpochMilliseconds(instant));
    }

    // A stored value of the wrong shape throws: it was written by something
    // other than the validated path.
    public static JsonNode? Decode(
        SettingDefinition definition,
        JsonNode? stored
    )
    {
        if (definition.Type != SettingType.Instant || stored is null)
        {
            return stored?.DeepClone();
        }

        return JsonValue.Create(
            SettingValidator.FormatInstant(
                StoredInstant.FromEpochMilliseconds(stored.GetValue<long>())
            )
        );
    }

    // The one form of a stored value that is shown, hashed and compared:
    // decoded and normalised by the validator. Null when it is absent or
    // invalid, so the default applies and its ETag is "default" everywhere (the
    // reader, the page and the save check).
    public static JsonNode? Accept(
        SettingDefinition definition,
        JsonNode? stored
    )
    {
        if (stored is null)
        {
            return null;
        }

        try
        {
            JsonNode? wire = Decode(definition, stored);

            // A run-time choice list can't be known here; the API checks it on
            // save and its readers check the shape.
            Result<JsonNode?> checkedValue = definition.ChoiceSource is null
                ? SettingValidator.Validate(definition, wire)
                : Result.Success(wire);
            if (
                checkedValue.IsSuccess
                && (
                    definition.MinItems == 0
                    || checkedValue.Value is JsonArray { Count: > 0 }
                )
            )
            {
                return checkedValue.Value;
            }
        }
        catch (Exception problem)
            when (problem
                    is InvalidOperationException
                        or FormatException
                        or JsonException
                        or InvalidCastException
            )
        {
            // Falls through to the invalid result below.
        }

        return null;
    }

    // A short hash of the stored value (not of the whole document), so saving
    // one setting never stales another's ETag.
    public static string ETagOf(JsonNode? wire)
    {
        if (wire is null)
        {
            return DefaultETag;
        }

        byte[] bytes = SHA256.HashData(
            Encoding.UTF8.GetBytes(wire.ToJsonString())
        );
        return $"\"{Convert.ToHexString(bytes, 0, 8).ToLowerInvariant()}\"";
    }

    public static bool SameETag(string? sent, string current) =>
        sent is not null
        && string.Equals(
            Normalise(sent),
            Normalise(current),
            StringComparison.Ordinal
        );

    public static bool SameValue(JsonNode? left, JsonNode? right) =>
        left is null || right is null
            ? left is null && right is null
            : JsonNode.DeepEquals(left, right);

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
