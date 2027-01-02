/*
 * Module Name
 *
 *      SettingDefinition.cs
 *
 * Reference
 *
 *      docs/architecture/settings/settings.md
 *      docs/architecture/common/time-and-dates.md section 1
 *      docs/architecture/tracking/gps-fix-privacy.md section 6
 *      docs/architecture/people/people.md section 2
 *      docs/architecture/common/time-and-dates.md section 3
 *      docs/architecture/mapping/basemap-and-places.md#kinds
 *
 * Abstract
 *
 *      One record per owner-editable setting: the shared contract between the
 *      catalog, the store, the API and the page. The catalog is the only source
 *      of default values.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using NashaLib.Common;

namespace NashaLib.Settings;

public enum SettingType
{
    Bool,

    // Whole numbers, within Min and Max.
    Int,
    Decimal,
    Text,
    Choice,

    // A whole number of Unit (minutes, hours or days).
    Duration,

    // A whole number of minutes, shown and typed as hh:mm and set with a
    // slider.
    ClockDuration,

    // ISO 8601 in UTC on the wire; epoch milliseconds in the stored document.
    Instant,

    // Shaped by ListShape.
    List,
}

public enum ListShape
{
    Strings,

    // Items of {name, on}.
    Toggles,

    // Items of {name, lat, lon, radiusNm}.
    Zones,
}

// Value: stored and editable. Fact, Action and Link are shown but hold nothing,
// so they are never saved.
public enum SettingKind
{
    Value,
    Fact,
    Action,
    Link,
}

public enum SettingCategory
{
    General,
    PublicAndPrivacy,
    MapAndTracking,
    Projects,
    Media,
    PeopleAndAccess,
    AlertsAndDevices,
    Advanced,
    About,
}

// Always: every edit needs confirm (alarm thresholds and recipients).
// OnRemoveOrShrink: only a change that can make positions public (privacy
// zones). OnDecrease: any lowering of the value (the public delay). OnZero:
// setting the value to 0 (the hold-back distance).
public enum SettingConfirmation
{
    None,
    Always,
    OnRemoveOrShrink,
    OnDecrease,
    OnZero,
}

public sealed record SettingDefinition(
    string Key,
    SettingCategory Category,
    string Section,
    string Label,
    string Help,
    SettingType Type
)
{
    public SettingKind Kind { get; init; } = SettingKind.Value;

    // Null for a Fact, Action or Link; a list's default is an empty array.
    public JsonNode? Default { get; init; }

    public decimal? Min { get; init; }

    public decimal? Max { get; init; }

    // The whole message for a value outside Min to Max, when the generic "at
    // least / at most" is not plain enough.
    public string? RangeMessage { get; init; }

    public string? Unit { get; init; }

    public IReadOnlyList<string>? Choices { get; init; }

    // Names an ISettingChoiceSource that lists the choices at run time (for
    // example the dated basemap files).
    public string? ChoiceSource { get; init; }

    // Keys of other settings the page shows inside this row, under its control,
    // instead of as rows of their own (each is still a setting of its own,
    // saved and published as before).
    public IReadOnlyList<string> Companions { get; init; } = [];

    // The short word drawn beside a companion's switch inside its parent's row
    // (the row's own title and help say what it is); null shows the full label.
    public string? CompanionLabel { get; init; }

    public int MaxLength { get; init; } = 500;

    public bool AllowEmpty { get; init; }

    public string? Pattern { get; init; }

    public string? PatternMessage { get; init; }

    public ListShape ListShape { get; init; } = ListShape.Strings;

    public int MaxItems { get; init; } = 100;

    // A list that must not be empty once set (alarm recipients): saves are
    // refused below it, and a read of an unset one throws.
    public int MinItems { get; init; }

    // A list of Strings: the pattern each item must match.
    public string? ItemPattern { get; init; }

    public Role ReadRole { get; init; } = Role.Owner;

    public Role EditRole { get; init; } = Role.Owner;

    // True when something reads the stored value today; false shows "Coming
    // soon" and refuses saves.
    public bool Wired { get; init; }

    // The class that reads a wired setting (docs only); null while it is Coming
    // soon.
    public string? Consumer { get; init; }

    // Never logged and never in telemetry; the audit entry names the setting,
    // not the value.
    public bool Sensitive { get; init; }

    // The default is a guess to be corrected by the owner, not a value from the
    // code or the docs.
    public bool Provisional { get; init; }

    // An edit goes public at once (cruising region, general plans).
    public bool Publishes { get; init; }

    public SettingConfirmation Confirmation { get; init; } =
        SettingConfirmation.None;

    // The design behind the default: an architecture document and section, or
    // an Options class.
    public string Source { get; init; } = string.Empty;

    public string Area => Category.ToSlug();

    public string[] Keywords { get; init; } = [];

    // Shown but never saved from here (roles and sign-up live in Entra, people
    // section 2).
    public bool ReadOnly { get; init; }

    // Stored and read like a value, but written by the system (the boat time
    // zone, time-and-dates section 3); the page shows it as information.
    public bool SystemWritten { get; init; }

    // Why this setting is left out of export and import (its value depends on
    // the new site's own state), shown as "set these by hand"; null carries it.
    public string? SetByHand { get; init; }

    public bool IsSetByHand => SetByHand is not null;

    public bool IsEditable => Wired && Kind == SettingKind.Value && !ReadOnly;
}

public static class SettingCategories
{
    public static string ToSlug(this SettingCategory category) =>
        category switch
        {
            SettingCategory.General => "general",
            SettingCategory.PublicAndPrivacy => "public",
            SettingCategory.MapAndTracking => "map",
            SettingCategory.Projects => "projects",
            SettingCategory.Media => "media",
            SettingCategory.PeopleAndAccess => "people",
            SettingCategory.AlertsAndDevices => "alerts",
            SettingCategory.Advanced => "advanced",
            SettingCategory.About => "about",
            _ => throw new ArgumentOutOfRangeException(
                nameof(category),
                category,
                "Unknown category."
            ),
        };

    public static string Label(this SettingCategory category) =>
        category switch
        {
            SettingCategory.General => "General",
            SettingCategory.PublicAndPrivacy => "Public and privacy",
            SettingCategory.MapAndTracking => "Map and tracking",
            SettingCategory.Projects => "Projects",
            SettingCategory.Media => "Media",
            SettingCategory.PeopleAndAccess => "People and access",
            SettingCategory.AlertsAndDevices => "Alerts and devices",
            SettingCategory.Advanced => "Advanced",
            SettingCategory.About => "About",
            _ => throw new ArgumentOutOfRangeException(
                nameof(category),
                category,
                "Unknown category."
            ),
        };

    public static string Group(this SettingCategory category) =>
        category switch
        {
            SettingCategory.General
            or SettingCategory.PublicAndPrivacy
            or SettingCategory.MapAndTracking => "The boat",
            SettingCategory.Projects or SettingCategory.Media => "The logbook",
            SettingCategory.PeopleAndAccess
            or SettingCategory.AlertsAndDevices => "People and alerts",
            _ => "System",
        };
}

// The keys other code reads; the builder of the public passages and the alarm
// code depend on these exact strings.
public static class SettingKeys
{
    public const string PublicDelayMinutes = "Nasha:Public:DelayMinutes";

    public const string PublicHoldBackNm = "Nasha:Public:HoldBackNm";

    public const string PublicPrivacyZones = "Nasha:Public:PrivacyZones";

    public const string PeopleRoleList = "Nasha:People:RoleList";

    public const string StatsSince = "Nasha:Stats:Since";

    public const string BasemapTilesFile = "Nasha:Basemap:TilesFile";

    public const string PlacesGeoNamesFile = "Nasha:Places:GeoNamesFile";

    public const string BasemapSeamapFile = "Nasha:Basemap:SeamapFile";

    // Display switches for the site's maps: on only when the file is chosen;
    // they hide nothing, the map token already covers the container.
    public const string BasemapGeoNamesPublic = "Nasha:Basemap:GeoNamesPublic";

    public const string BasemapGeoNamesPrivate =
        "Nasha:Basemap:GeoNamesPrivate";

    public const string BasemapSeamapPublic = "Nasha:Basemap:SeamapPublic";

    public const string BasemapSeamapPrivate = "Nasha:Basemap:SeamapPrivate";

    public const string AlertRecipients = "Nasha:Alerts:Recipients";

    public const string AlertPushoverSubscriptionUrl =
        "Nasha:Alerts:PushoverSubscriptionUrl";

    public const string AlertEscalateMinutes = "Nasha:Alerts:EscalateMinutes";

    public const string AlertSilentMinutes = "Nasha:Alerts:SilentMinutes";

    public const string AlertWindKnots = "Nasha:Alerts:WindKnots";

    public const string AlertHeelDegrees = "Nasha:Alerts:HeelDegrees";

    public const string AlertBilgeRunsPerHour = "Nasha:Alerts:BilgeRunsPerHour";

    public const string AlertBatteryLowPercent =
        "Nasha:Alerts:BatteryLowPercent";

    public const string AlertFridgeMaxCelsius = "Nasha:Alerts:FridgeMaxCelsius";

    public const string AlertClearGapMinutes = "Nasha:Alerts:ClearGapMinutes";
}
