/*
 * Module Name
 *
 *      PrivacyZones.cs
 *
 *      Privacy zones: parsing, validation and the diff that decides whether a
 *      change needs confirmation. Pure rules; the values are made-up in every
 *      test and never logged.
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-privacy.md section 6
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
using NashaLib.Common;

namespace NashaLib.Settings;

public sealed record PrivacyZone(
    string Name,
    double Lat,
    double Lon,
    decimal RadiusNm
);

// Names only: a change set never carries a coordinate, so it is safe to audit
// and log.
public sealed record ZoneChanges(
    IReadOnlyList<string> Added,
    IReadOnlyList<string> Removed,
    IReadOnlyList<string> Changed,
    IReadOnlyList<string> Shrunk
)
{
    // Removing a zone or shrinking its radius can make positions public.
    public bool NeedsConfirmation => Removed.Count > 0 || Shrunk.Count > 0;

    public bool Any => Added.Count + Removed.Count + Changed.Count > 0;
}

public static class PrivacyZones
{
    [FixedLimit(
        FixedLimitArea.Privacy,
        "Most privacy zones the settings list holds; must equal PublicTrackingOptions.MaxPrivacyZones",
        "zones"
    )]
    public const int MaxZones = 50;

    public const decimal DefaultRadiusNm = 25m;

    public const decimal MinRadiusNm = 0.1m;

    public const decimal MaxRadiusNm = 500m;

    public const int MaxNameLength = 60;

    public static Result<IReadOnlyList<PrivacyZone>> Parse(JsonNode? list)
    {
        if (list is not JsonArray array)
        {
            return Error.Validation("Privacy zones must be a list.");
        }

        if (array.Count > MaxZones)
        {
            return Error.Validation(
                $"There can be at most {MaxZones} privacy zones."
            );
        }

        List<PrivacyZone> zones = new(array.Count);
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        for (int zoneIdx = 0; zoneIdx < array.Count; zoneIdx++)
        {
            if (array[zoneIdx] is not JsonObject item)
            {
                return Error.Validation(
                    $"Zone {zoneIdx + 1} must be an object with a name, a latitude and a longitude."
                );
            }

            Result<PrivacyZone> parsed = ParseOne(item, zoneIdx + 1);
            if (parsed.IsFailure)
            {
                return parsed.Error;
            }

            if (!names.Add(parsed.Value.Name))
            {
                return Error.Validation(
                    $"Zone {zoneIdx + 1} repeats the name of an earlier zone; names must be unique."
                );
            }

            zones.Add(parsed.Value);
        }

        return Result.Success<IReadOnlyList<PrivacyZone>>(zones);
    }

    // The normalised list: trimmed names and a radius on every zone, so the
    // stored form is always complete.
    public static JsonArray ToNode(IEnumerable<PrivacyZone> zones) =>
        new(
            zones
                .Select(zone =>
                    (JsonNode?)
                        new JsonObject
                        {
                            ["name"] = zone.Name,
                            ["lat"] = zone.Lat,
                            ["lon"] = zone.Lon,
                            ["radiusNm"] = zone.RadiusNm,
                        }
                )
                .ToArray()
        );

    public static ZoneChanges Diff(
        IReadOnlyList<PrivacyZone> before,
        IReadOnlyList<PrivacyZone> after
    )
    {
        Dictionary<string, PrivacyZone> old = before.ToDictionary(
            zone => zone.Name,
            StringComparer.OrdinalIgnoreCase
        );
        List<string> added = new();
        List<string> changed = new();
        List<string> shrunk = new();
        foreach (PrivacyZone zone in after)
        {
            if (!old.Remove(zone.Name, out PrivacyZone? previous))
            {
                added.Add(zone.Name);
                continue;
            }

            if (previous != zone)
            {
                changed.Add(zone.Name);
            }

            // Moving a zone can uncover its old place, so a move counts the
            // same as a smaller radius.
            if (
                zone.RadiusNm < previous.RadiusNm
                || zone.Lat != previous.Lat
                || zone.Lon != previous.Lon
            )
            {
                shrunk.Add(zone.Name);
            }
        }

        return new ZoneChanges(
            added,
            old.Values.Select(zone => zone.Name).ToList(),
            changed,
            shrunk
        );
    }

    private static Result<PrivacyZone> ParseOne(JsonObject item, int position)
    {
        string? name = Text(item["name"])?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > MaxNameLength)
        {
            return Error.Validation(
                $"Zone {position} needs a name of 1 to {MaxNameLength} characters."
            );
        }

        if (Number(item["lat"]) is not { } lat || lat is < -90 or > 90)
        {
            return Error.Validation(
                $"Zone {position}: latitude must be a number from -90 to 90."
            );
        }

        if (Number(item["lon"]) is not { } lon || lon is < -180 or > 180)
        {
            return Error.Validation(
                $"Zone {position}: longitude must be a number from -180 to 180."
            );
        }

        decimal radius = DefaultRadiusNm;
        if (item["radiusNm"] is { } radiusNode)
        {
            if (Number(radiusNode) is not { } parsed)
            {
                return Error.Validation(
                    $"Zone {position}: the radius must be a number of nautical miles."
                );
            }

            radius = (decimal)parsed;
        }

        return radius is < MinRadiusNm or > MaxRadiusNm
            ? Error.Validation(
                $"Zone {position}: the radius must be from {MinRadiusNm.ToString(CultureInfo.InvariantCulture)} to {MaxRadiusNm.ToString(CultureInfo.InvariantCulture)} nautical miles."
            )
            : new PrivacyZone(name, lat, lon, radius);
    }

    private static string? Text(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out string? text)
            ? text
            : null;

    private static double? Number(JsonNode? node)
    {
        if (node is not JsonValue)
        {
            return null;
        }

        JsonElement element = JsonSerializer.SerializeToElement(node);
        return
            element.ValueKind == JsonValueKind.Number
            && element.TryGetDouble(out double number)
            && double.IsFinite(number)
            ? number
            : null;
    }
}
