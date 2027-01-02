/*
 * Module Name
 *
 *      SettingsReference.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-privacy.md section 6
 *
 * Abstract
 *
 *      Renders the catalog as docs/guides/settings-reference.md: every setting,
 *      its default and its rules. Pure and deterministic (no clock, no I/O), so
 *      a test can compare the committed file byte for byte.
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
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using NashaLib.Common;

namespace NashaLib.Settings;

public static partial class SettingsReference
{
    public const string RelativePath = "docs/guides/settings-reference.md";

    // Change this only when the layout of the file changes; the file carries no
    // generation time.
    private const string LastUpdated = "2026-12-19";

    private const string NoneYet = "none yet";

    public static string Anchor(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return NonAlphanumeric().Replace(key.ToLowerInvariant(), "-");
    }

    public static string Render(
        IReadOnlyList<SettingDefinition> catalog,
        IReadOnlyList<FixedLimitRow>? fixedLimits = null
    )
    {
        ArgumentNullException.ThrowIfNull(catalog);

        IGrouping<string, SettingDefinition>? anchors = catalog
            .GroupBy(setting => Anchor(setting.Key), StringComparer.Ordinal)
            .FirstOrDefault(group => group.Count() > 1);
        if (anchors is not null)
        {
            throw new InvalidOperationException(
                $"Two settings share the anchor \"{anchors.Key}\"."
            );
        }

        List<IGrouping<SettingCategory, SettingDefinition>> areas = catalog
            .GroupBy(setting => setting.Category)
            .OrderBy(group => group.Key)
            .ToList();
        StringBuilder text = new();

        text.Append("# Settings reference\n\n");
        text.Append(
            $"> Last updated: {LastUpdated}. Source: the catalog, [`SettingsCatalog.cs`](../../Libs/NashaLib/Settings/Domain/SettingsCatalog.cs). How settings work: [settings](../architecture/settings/settings.md).\n\n"
        );
        text.Append(
            "> **GENERATED: do not edit by hand.** After changing a catalog entry, run `NashaApp settings docs` and commit the file. A unit test fails if the two differ.\n\n"
        );
        text.Append(
            "Every setting of the site and its default value. The catalog is the only source of defaults; link here (for example `settings-reference.md#nasha-public-holdbacknm`) instead of restating one.\n"
        );
        text.Append(
            "An anchor is the key in lower case with every character that is not a letter or a digit replaced by `-`.\n\n"
        );

        int wired = catalog.Count(setting => setting.Wired);
        int shown = catalog.Count(setting => IsShownOnly(setting));
        text.Append(
            $"**{catalog.Count} settings:** {wired} wired, {catalog.Count - wired - shown} coming soon, {shown} shown only (facts and links).\n\n"
        );

        text.Append("## Contents\n\n");
        text.Append("| Area | Settings | Wired |\n|---|---|---|\n");
        foreach (IGrouping<SettingCategory, SettingDefinition> area in areas)
        {
            text.Append(
                $"| [{area.Key.Label()}](#area-{area.Key.ToSlug()}) | {area.Count()} | {area.Count(setting => setting.Wired)} |\n"
            );
        }

        if (fixedLimits is { Count: > 0 })
        {
            text.Append(
                $"\nFixed constants that are not settings: [{fixedLimits.Count} listed below](#constants-not-settings).\n"
            );
        }

        text.Append("\n## Kinds\n\n");
        text.Append("| Kind | Meaning |\n|---|---|\n");
        text.Append(
            "| Value | Stored and editable on the settings page once wired. A stored value replaces the default. |\n"
        );
        text.Append(
            "| Fact | Shown, holds nothing, never saved. The Default column is what the page shows. |\n"
        );
        text.Append(
            "| Action | A button on the page. The Default column is its label; it works only when Wired. |\n"
        );
        text.Append("| Link | A link on the page, shown only. |\n\n");
        text.Append(
            "Status: **Wired** means something reads the stored value today (the Used by column names it). **Coming soon** means the row is shown but a save is refused. **Shown only** is a fact or a link.\n"
        );

        foreach (IGrouping<SettingCategory, SettingDefinition> area in areas)
        {
            text.Append(
                $"\n<a id=\"area-{area.Key.ToSlug()}\"></a>\n\n## {area.Key.Label()}\n"
            );
            foreach (
                IGrouping<string, SettingDefinition> section in area.GroupBy(
                    setting => setting.Section
                )
            )
            {
                text.Append($"\n### {Cell(section.Key)}\n\n");
                text.Append(
                    "| Setting | Key | Kind | Default | Range or choices | Unit | Status | Who may edit | What it does | Used by | Notes | Design |\n"
                );
                text.Append(
                    "|---|---|---|---|---|---|---|---|---|---|---|---|\n"
                );
                foreach (SettingDefinition? setting in section)
                {
                    text.Append(Row(setting));
                }
            }
        }

        if (fixedLimits is { Count: > 0 })
        {
            AppendFixedLimits(text, fixedLimits);
        }

        return text.ToString().ReplaceLineEndings("\n");
    }

    private static void AppendFixedLimits(
        StringBuilder text,
        IReadOnlyList<FixedLimitRow> limits
    )
    {
        text.Append(
            "\n<a id=\"constants-not-settings\"></a>\n\n## Constants (not settings)\n\n"
        );
        text.Append(
            "These limits are **fixed in the code and are not settings**: the settings page does not show them, an owner cannot change them, and changing one is a code change. They are listed here so they can be tracked. Each value is read from the constant itself, so this list cannot drift. To list a new one, put `[FixedLimit(...)]` on the constant and run `NashaApp settings docs`.\n\n"
        );
        text.Append($"**{limits.Count} constants.**\n");
        foreach (
            IGrouping<FixedLimitArea, FixedLimitRow> area in limits.GroupBy(
                limit => limit.Area
            )
        )
        {
            text.Append(
                $"\n### {area.Key.Label()}\n\n| Constant | Value | What it does |\n|---|---|---|\n"
            );
            foreach (FixedLimitRow limit in area)
            {
                text.Append(
                    $"| `{limit.Name}` | {Cell(limit.Value)} | {Cell(limit.Meaning)} |\n"
                );
            }
        }
    }

    private static string Row(SettingDefinition setting) =>
        $"| <a id=\"{Anchor(setting.Key)}\"></a>{Cell(setting.Label)} | `{setting.Key}` | {setting.Kind} | {Cell(DefaultText(setting))} | {Cell(RangeText(setting))} | {Cell(setting.Unit ?? "-")} | {StatusText(setting)} | {EditText(setting)} | {Cell(setting.Help)} | {Cell(UsedBy(setting))} | {Cell(Notes(setting))} | {Cell(setting.Source)} |\n";

    private static bool IsShownOnly(SettingDefinition setting) =>
        setting.Kind is SettingKind.Fact or SettingKind.Link;

    private static string StatusText(SettingDefinition setting) =>
        setting.Wired ? "Wired"
        : IsShownOnly(setting) ? "Shown only"
        : "Coming soon";

    private static string EditText(SettingDefinition setting) =>
        IsShownOnly(setting) || setting.ReadOnly
            ? "nobody here"
            : setting.EditRole.ToString();

    private static string UsedBy(SettingDefinition setting) =>
        !setting.Wired ? NoneYet : setting.Consumer ?? "unknown";

    private static string Notes(SettingDefinition setting)
    {
        List<string> notes = new();
        if (setting.Provisional)
        {
            notes.Add("provisional default");
        }

        if (setting.Sensitive)
        {
            notes.Add("sensitive: never logged");
        }

        if (setting.Publishes)
        {
            notes.Add("publishes at once");
        }

        if (setting.ReadOnly)
        {
            notes.Add(
                setting.SystemWritten
                    ? "read only: written by the system"
                    : "read only: set in Entra"
            );
        }

        if (setting.IsSetByHand)
        {
            notes.Add("set by hand in a new site, not exported or imported");
        }

        if (setting.ReadRole != Role.Owner)
        {
            notes.Add($"read: {setting.ReadRole}");
        }

        string? confirmation = setting.Confirmation switch
        {
            SettingConfirmation.Always => "confirm every edit",
            SettingConfirmation.OnRemoveOrShrink =>
                "confirm removing or shrinking",
            SettingConfirmation.OnDecrease => "confirm lowering",
            SettingConfirmation.OnZero => "confirm setting to 0",
            _ => null,
        };
        if (confirmation is not null)
        {
            notes.Add(confirmation);
        }

        return notes.Count == 0 ? "-" : string.Join("; ", notes);
    }

    private static string DefaultText(SettingDefinition setting)
    {
        JsonNode? value = setting.Default;
        if (setting.Type == SettingType.List)
        {
            return ListDefault(setting, value as JsonArray);
        }

        if (value is null)
        {
            return "-";
        }

        // A sensitive text (an address) is never printed; alarm numbers are not
        // secret (the audit shows them), and the catalog holds no text default
        // of that kind.
        if (
            setting.Sensitive
            && setting.Type is SettingType.Text or SettingType.Choice
            && !IsEmpty(value)
        )
        {
            return "(hidden)";
        }

        return setting.Type switch
        {
            SettingType.Bool => value.GetValue<bool>() ? "on" : "off",
            SettingType.Int or SettingType.Decimal or SettingType.Duration =>
                value.ToJsonString()
                    + (
                        setting.Unit is null ? string.Empty : " " + setting.Unit
                    ),
            SettingType.ClockDuration =>
                $"{Clock(value.GetValue<int>())} ({value.ToJsonString()} minutes)",
            _ => TextDefault(value),
        };
    }

    private static string TextDefault(JsonNode value)
    {
        string text = value.GetValue<string>();
        return text.Length == 0 ? "(empty)" : text;
    }

    private static bool IsEmpty(JsonNode value) =>
        value is JsonArray { Count: 0 }
        || value is JsonValue
            && value.GetValueKind() == System.Text.Json.JsonValueKind.String
            && value.GetValue<string>().Length == 0;

    // Privacy zones are never printed; the list is empty by rule, so a
    // non-empty default is a mistake to fail on.
    private static string ListDefault(
        SettingDefinition setting,
        JsonArray? items
    )
    {
        if (items is null || items.Count == 0)
        {
            return setting.ListShape == ListShape.Zones
                ? "none (set on the settings page)"
                : "none";
        }

        if (setting.ListShape == ListShape.Zones || setting.Sensitive)
        {
            throw new InvalidOperationException(
                $"{setting.Key} must have an empty default: it is sensitive."
            );
        }

        return setting.ListShape == ListShape.Toggles
            ? string.Join(
                ", ",
                items.Select(item =>
                    $"{item!["name"]!.GetValue<string>()}: {(item["on"]!.GetValue<bool>() ? "on" : "off")}"
                )
            )
            : string.Join(", ", items.Select(item => item!.GetValue<string>()));
    }

    internal static string RangeText(SettingDefinition setting)
    {
        switch (setting.Type)
        {
            case SettingType.Bool:
                return "on or off";
            case SettingType.Int:
            case SettingType.Decimal:
            case SettingType.Duration:
                return $"{Number(setting.Min)} to {Number(setting.Max)}";
            case SettingType.Choice:
                return setting.ChoiceSource is not null
                    ? $"chosen at run time (source \"{setting.ChoiceSource}\")"
                    : string.Join(
                        ", ",
                        (setting.Choices ?? []).Select(choice =>
                            choice.Length == 0 ? "(empty)" : choice
                        )
                    );
            case SettingType.ClockDuration:
                return $"{Clock((int)(setting.Min ?? 0))} to {Clock((int)(setting.Max ?? 0))}";
            case SettingType.Instant:
                return "a date and time (UTC)";
            case SettingType.List:
                return ListRange(setting);
            default:
                string length = setting.AllowEmpty
                    ? $"up to {setting.MaxLength} characters"
                    : $"1 to {setting.MaxLength} characters";
                return setting.Pattern is null
                    ? length
                    : $"{length}; pattern `{setting.Pattern}`";
        }
    }

    private static string ListRange(SettingDefinition setting)
    {
        string count =
            setting.MinItems > 0
                ? $"{setting.MinItems} to {setting.MaxItems} items"
                : $"up to {setting.MaxItems} items";
        return setting.ItemPattern is null
            ? count
            : $"{count}; each item matches `{setting.ItemPattern}`";
    }

    // A whole number of minutes as hh:mm, the way the settings page shows it.
    private static string Clock(int minutes) =>
        $"{minutes / 60:00}:{minutes % 60:00}";

    // Rounded because a bound written as a double converts to
    // 0.1000000000000000055.
    private static string Number(decimal? value) =>
        value is null
            ? "-"
            : decimal.Round(value.Value, 6)
                .ToString("G29", CultureInfo.InvariantCulture);

    // Keeps one setting on one table row and the text literal: pipes, line
    // breaks and angle brackets.
    private static string Cell(string text) =>
        text.ReplaceLineEndings(" ")
            .Replace("|", "\\|", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Trim();

    [GeneratedRegex("[^a-z0-9]")]
    private static partial Regex NonAlphanumeric();
}
