/*
 * Module Name
 *
 *      SettingValidator.cs
 *
 *      Checks a proposed value against its catalog definition (type, range,
 *      choices, pattern, list shape) and returns the normalised value to store.
 *      The existing *Options validators run after this (SettingsService).
 *
 * Reference
 *
 *      docs/architecture/settings/settings.md section 4
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using NashaLib.Common;

namespace NashaLib.Settings;

public static class SettingValidator
{
    private const string InstantFormat = "yyyy-MM-dd'T'HH:mm:ss'Z'";

    [FixedLimit(
        FixedLimitArea.Retries,
        "Longest time one setting text pattern may take to match"
    )]
    private static readonly TimeSpan _patternTimeout =
        TimeSpan.FromMilliseconds(200);

    // dynamicChoices: the run-time list for a ChoiceSource setting, null when
    // the definition has none.
    public static Result<JsonNode?> Validate(
        SettingDefinition definition,
        JsonNode? value,
        IReadOnlyCollection<string>? dynamicChoices = null
    )
    {
        ArgumentNullException.ThrowIfNull(definition);

        if (definition.Kind != SettingKind.Value)
        {
            return Error.Validation(
                $"\"{definition.Label}\" is shown for information and can't be changed."
            );
        }

        if (value is null)
        {
            return Error.Validation("A value is required.");
        }

        return definition.Type switch
        {
            SettingType.Bool => Bool(definition, value),
            SettingType.Int
            or SettingType.Duration
            or SettingType.ClockDuration => Whole(definition, value),
            SettingType.Decimal => Decimal(definition, value),
            SettingType.Text => Text(definition, value),
            SettingType.Choice => Choice(definition, value, dynamicChoices),
            SettingType.Instant => Instant(definition, value),
            SettingType.List => List(definition, value),
            _ => throw new ArgumentOutOfRangeException(
                nameof(definition),
                definition.Type,
                "Unknown setting type."
            ),
        };
    }

    public static string FormatInstant(DateTimeOffset instant) =>
        instant
            .ToUniversalTime()
            .ToString(InstantFormat, CultureInfo.InvariantCulture);

    private static Result<JsonNode?> Bool(
        SettingDefinition definition,
        JsonNode value
    ) =>
        Element(value)
            is { ValueKind: JsonValueKind.True or JsonValueKind.False } element
            ? Result.Success<JsonNode?>(JsonValue.Create(element.GetBoolean()))
            : Error.Validation($"\"{definition.Label}\" must be on or off.");

    private static Result<JsonNode?> Whole(
        SettingDefinition definition,
        JsonNode value
    )
    {
        JsonElement element = Element(value);
        if (
            element.ValueKind != JsonValueKind.Number
            || !element.TryGetInt64(out long number)
        )
        {
            return Error.Validation(
                $"\"{definition.Label}\" must be a whole number{UnitSuffix(definition)}."
            );
        }

        return InRange(definition, number)
            ?? Result.Success<JsonNode?>(
                number is >= int.MinValue and <= int.MaxValue
                    ? JsonValue.Create((int)number)
                    : JsonValue.Create(number)
            );
    }

    private static Result<JsonNode?> Decimal(
        SettingDefinition definition,
        JsonNode value
    )
    {
        JsonElement element = Element(value);
        if (
            element.ValueKind != JsonValueKind.Number
            || !element.TryGetDecimal(out decimal number)
        )
        {
            return Error.Validation(
                $"\"{definition.Label}\" must be a number{UnitSuffix(definition)}."
            );
        }

        return InRange(definition, number)
            ?? Result.Success<JsonNode?>(JsonValue.Create(number));
    }

    private static Result<JsonNode?> Text(
        SettingDefinition definition,
        JsonNode value
    )
    {
        if (Element(value) is not { ValueKind: JsonValueKind.String } element)
        {
            return Error.Validation($"\"{definition.Label}\" must be text.");
        }

        string text = element.GetString()!.Trim();
        if (text.Length == 0 && !definition.AllowEmpty)
        {
            return Error.Validation($"\"{definition.Label}\" can't be empty.");
        }

        if (text.Length > definition.MaxLength)
        {
            return Error.Validation(
                $"\"{definition.Label}\" can be at most {definition.MaxLength} characters."
            );
        }

        if (HasControlCharacters(text))
        {
            return Error.Validation(
                $"\"{definition.Label}\" can't contain control characters."
            );
        }

        if (
            text.Length > 0
            && definition.Pattern is { } pattern
            && !Regex.IsMatch(
                text,
                pattern,
                RegexOptions.CultureInvariant,
                _patternTimeout
            )
        )
        {
            return Error.Validation(
                definition.PatternMessage
                    ?? $"\"{definition.Label}\" isn't in the expected form."
            );
        }

        return Result.Success<JsonNode?>(JsonValue.Create(text));
    }

    private static Result<JsonNode?> Choice(
        SettingDefinition definition,
        JsonNode value,
        IReadOnlyCollection<string>? dynamicChoices
    )
    {
        if (Element(value) is not { ValueKind: JsonValueKind.String } element)
        {
            return Error.Validation(
                $"\"{definition.Label}\" must be one of the choices."
            );
        }

        string choice = element.GetString()!;
        if (
            choice.Length > 0
            && definition.Pattern is { } pattern
            && !Regex.IsMatch(
                choice,
                pattern,
                RegexOptions.CultureInvariant,
                _patternTimeout
            )
        )
        {
            return Error.Validation(
                definition.PatternMessage
                    ?? $"\"{definition.Label}\" isn't in the expected form."
            );
        }

        IReadOnlyList<string> allowed = dynamicChoices is null
            ? definition.Choices ?? []
            : [.. (definition.Choices ?? []), .. dynamicChoices];
        return allowed.Contains(choice, StringComparer.Ordinal)
            ? Result.Success<JsonNode?>(JsonValue.Create(choice))
            : Error.Validation(
                $"\"{definition.Label}\" must be one of: {string.Join(", ", allowed.Select(allowedChoice => allowedChoice.Length == 0 ? "(none)" : allowedChoice))}."
            );
    }

    private static Result<JsonNode?> Instant(
        SettingDefinition definition,
        JsonNode value
    )
    {
        if (
            Element(value) is not { ValueKind: JsonValueKind.String } element
            || !DateTimeOffset.TryParseExact(
                element.GetString(),
                InstantFormat,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal
                    | DateTimeStyles.AdjustToUniversal,
                out DateTimeOffset instant
            )
            || instant < DateTimeOffset.UnixEpoch
        )
        {
            return Error.Validation(
                $"\"{definition.Label}\" must be a UTC time like 2025-01-01T00:00:00Z, from 1970 on."
            );
        }

        return Result.Success<JsonNode?>(
            JsonValue.Create(FormatInstant(instant))
        );
    }

    private static Result<JsonNode?> List(
        SettingDefinition definition,
        JsonNode value
    )
    {
        if (value is not JsonArray array)
        {
            return Error.Validation($"\"{definition.Label}\" must be a list.");
        }

        if (array.Count > definition.MaxItems)
        {
            return Error.Validation(
                $"\"{definition.Label}\" can have at most {definition.MaxItems} entries."
            );
        }

        if (array.Count < definition.MinItems)
        {
            return Error.Validation(
                $"\"{definition.Label}\" needs at least {definition.MinItems} {(definition.MinItems == 1 ? "entry" : "entries")}."
            );
        }

        switch (definition.ListShape)
        {
            case ListShape.Zones:
                Result<IReadOnlyList<PrivacyZone>> zones = PrivacyZones.Parse(
                    array
                );
                return zones.IsFailure
                    ? zones.Error
                    : Result.Success<JsonNode?>(
                        PrivacyZones.ToNode(zones.Value)
                    );
            case ListShape.Toggles:
                return Toggles(definition, array);
            default:
                return Strings(definition, array);
        }
    }

    private static Result<JsonNode?> Strings(
        SettingDefinition definition,
        JsonArray array
    )
    {
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        List<JsonNode?> items = new(array.Count);
        for (int entryIdx = 0; entryIdx < array.Count; entryIdx++)
        {
            // Messages name the position, never the text: a recipient address
            // must not reach a log (Sensitive, settings section 4).
            JsonNode? item = array[entryIdx];
            if (
                item is null
                || Element(item)
                    is not { ValueKind: JsonValueKind.String } element
                || element.GetString()!.Trim()
                    is not { Length: > 0 and <= 100 } text
                || HasControlCharacters(text)
            )
            {
                return Error.Validation(
                    $"Entry {entryIdx + 1} in \"{definition.Label}\" must be text of 1 to 100 characters."
                );
            }

            if (
                definition.ItemPattern is { } pattern
                && !Regex.IsMatch(
                    text,
                    pattern,
                    RegexOptions.CultureInvariant,
                    _patternTimeout
                )
            )
            {
                return Error.Validation(
                    $"Entry {entryIdx + 1} in \"{definition.Label}\" isn't in the expected form."
                );
            }

            if (!seen.Add(text))
            {
                return Error.Validation(
                    $"Entry {entryIdx + 1} in \"{definition.Label}\" repeats an earlier one."
                );
            }

            items.Add(JsonValue.Create(text));
        }

        return Result.Success<JsonNode?>(new JsonArray([.. items]));
    }

    private static Result<JsonNode?> Toggles(
        SettingDefinition definition,
        JsonArray array
    )
    {
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        List<JsonNode?> items = new(array.Count);
        for (int entryIdx = 0; entryIdx < array.Count; entryIdx++)
        {
            JsonNode? item = array[entryIdx];
            JsonNode? nameNode = (item as JsonObject)?["name"];
            JsonNode? onNode = (item as JsonObject)?["on"];
            if (
                nameNode is null
                || Element(nameNode)
                    is not { ValueKind: JsonValueKind.String } name
                || name.GetString()!.Trim()
                    is not { Length: > 0 and <= 100 } text
                || onNode is null
                || Element(onNode)
                    is not {
                        ValueKind: JsonValueKind.True or JsonValueKind.False
                    } on
            )
            {
                return Error.Validation(
                    $"Entry {entryIdx + 1} in \"{definition.Label}\" needs a name and an on or off value."
                );
            }

            if (!seen.Add(text))
            {
                return Error.Validation(
                    $"Entry {entryIdx + 1} in \"{definition.Label}\" repeats an earlier one."
                );
            }

            items.Add(
                new JsonObject { ["name"] = text, ["on"] = on.GetBoolean() }
            );
        }

        return Result.Success<JsonNode?>(new JsonArray([.. items]));
    }

    private static Result<JsonNode?>? InRange(
        SettingDefinition definition,
        decimal number
    )
    {
        if (
            definition.RangeMessage is { } message
            && (number < definition.Min || number > definition.Max)
        )
        {
            return Error.Validation(message);
        }

        if (definition.Min is { } min && number < min)
        {
            return Error.Validation(
                $"\"{definition.Label}\" must be at least {min.ToString("0.##", CultureInfo.InvariantCulture)}{UnitSuffix(definition)}."
            );
        }

        if (definition.Max is { } max && number > max)
        {
            return Error.Validation(
                $"\"{definition.Label}\" must be at most {max.ToString("0.##", CultureInfo.InvariantCulture)}{UnitSuffix(definition)}."
            );
        }

        return null;
    }

    private static string UnitSuffix(SettingDefinition definition) =>
        definition.Unit is { Length: > 0 } unit ? $" {unit}" : string.Empty;

    private static bool HasControlCharacters(string text) =>
        text.Any(char.IsControl);

    private static JsonElement Element(JsonNode node) =>
        JsonSerializer.SerializeToElement(node);
}
