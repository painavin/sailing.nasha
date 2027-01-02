/*
 * Module Name
 *
 *      SettingsFile.cs
 *
 * Reference
 *
 *      docs/architecture/settings/settings.md section 11
 *
 * Abstract
 *
 *      The settings export file: one JSON document, areas then sections then
 *      keys in the order of the generated reference. Building and strict
 *      parsing are pure; the settings part (Export/Settings) does the file I/O. The file holds real values
 *      (zones, recipients), so nothing here ever prints one.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NashaLib.Settings;

public sealed record SettingsFileProblem(string Key, string Reason);

// Values keep the file's order; a null node is a "value": null the planner
// refuses. ExportedFrom is null when the file does not say (the short form).
public sealed record ParsedSettingsFile(
    IReadOnlyList<KeyValuePair<string, JsonNode?>> Values,
    IReadOnlyList<SettingsFileProblem> Problems,
    string? ExportedFrom = null
);

public static class SettingsFile
{
    public const string FormatName = "nasha-settings";

    [FixedLimit(
        FixedLimitArea.CommandLine,
        "Largest settings file import reads; a larger one is refused unread",
        "bytes"
    )]
    public const int MaxImportBytes = 256 * 1024;

    private const int MaxDepth = 16;

    private static readonly HashSet<string> _entryProperties = new(
        StringComparer.Ordinal
    )
    {
        "label",
        "value",
        "default",
        "unit",
        "range",
    };

    private static readonly JsonSerializerOptions _writeOptions = new()
    {
        WriteIndented = true,
        IndentSize = 2,
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static bool IsExportable(SettingDefinition definition) =>
        definition.IsEditable && !definition.IsSetByHand;

    // The areas and sections the reference prints, in its order
    // (SettingsReference.Render groups the same way).
    public static IReadOnlyList<(
        SettingCategory Category,
        string Section,
        IReadOnlyList<SettingDefinition> Settings
    )> Layout(IEnumerable<SettingDefinition> settings) =>
        [
            .. settings
                .GroupBy(setting => setting.Category)
                .OrderBy(area => area.Key)
                .SelectMany(area =>
                    area.GroupBy(setting => setting.Section)
                        .Select(section =>
                            (
                                area.Key,
                                section.Key,
                                (IReadOnlyList<SettingDefinition>)
                                    section.ToList()
                            )
                        )
                ),
        ];

    public static string Serialize(
        IReadOnlyList<SettingDefinition> catalog,
        Func<SettingDefinition, JsonNode?> valueOf,
        string exportedFrom
    )
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(valueOf);

        JsonObject areas = new();
        foreach (
            (
                SettingCategory category,
                string section,
                IReadOnlyList<SettingDefinition> settings
            ) in Layout(catalog.Where(IsExportable))
        )
        {
            string slug = category.ToSlug();
            if (areas[slug] is not JsonObject area)
            {
                area = new JsonObject();
                areas[slug] = area;
            }

            JsonObject entries = new();
            foreach (SettingDefinition setting in settings)
            {
                JsonObject entry = new()
                {
                    ["label"] = setting.Label,
                    ["value"] = valueOf(setting)?.DeepClone(),
                    ["default"] = setting.Default?.DeepClone(),
                };
                if (setting.Unit is { Length: > 0 } unit)
                {
                    entry["unit"] = unit;
                }

                entry["range"] = SettingsReference.RangeText(setting);
                entries[setting.Key] = entry;
            }

            area[section] = entries;
        }

        JsonObject root = new()
        {
            ["format"] = FormatName,
            ["exportedFrom"] = exportedFrom,
            ["areas"] = areas,
        };
        return root.ToJsonString(_writeOptions) + "\n";
    }

    public static ParsedSettingsFile Parse(
        byte[] content,
        IReadOnlyList<SettingDefinition> catalog
    )
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(catalog);

        if (content.Length > MaxImportBytes)
        {
            return Refused(
                $"The file is larger than {MaxImportBytes / 1024} KiB."
            );
        }

        ReadOnlySpan<byte> bytes = content.AsSpan();
        if (bytes.StartsWith(Encoding.UTF8.Preamble))
        {
            bytes = bytes[Encoding.UTF8.Preamble.Length..];
        }

        JsonNode? root;
        try
        {
            // Duplicate names, comments and trailing commas are errors: a typo
            // must not pass quietly.
            root = JsonNode.Parse(
                bytes,
                null,
                new JsonDocumentOptions
                {
                    MaxDepth = MaxDepth,
                    AllowDuplicateProperties = false,
                }
            );
        }
        catch (Exception problem)
            when (problem is JsonException or ArgumentException)
        {
            return Refused("The file is not valid JSON.");
        }

        if (root is not JsonObject top)
        {
            return Refused("The file must be a JSON object.");
        }

        List<SettingsFileProblem> problems = new();
        foreach (
            string name in top.Select(property => property.Key)
                .Where(name =>
                    name is not ("format" or "exportedFrom" or "areas")
                )
        )
        {
            problems.Add(
                new SettingsFileProblem(
                    string.Empty,
                    $"Unknown top-level property \"{Clip(name)}\"."
                )
            );
        }

        if (
            top["format"] is not JsonValue format
            || format.GetValueKind() != JsonValueKind.String
            || format.GetValue<string>() != FormatName
        )
        {
            return Refused($"This is not a {FormatName} file.");
        }

        if (top["areas"] is not JsonObject areas)
        {
            return Refused("The file has no \"areas\" object.");
        }

        string? exportedFrom = null;
        if (
            top["exportedFrom"] is JsonValue origin
            && origin.GetValueKind() == JsonValueKind.String
        )
        {
            exportedFrom = origin.GetValue<string>();
        }
        else if (top.ContainsKey("exportedFrom"))
        {
            problems.Add(
                new SettingsFileProblem(
                    string.Empty,
                    "\"exportedFrom\" must be text."
                )
            );
        }

        List<KeyValuePair<string, JsonNode?>> values = new();
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach ((string areaName, JsonNode? areaNode) in areas)
        {
            if (
                !Enum.GetValues<SettingCategory>()
                    .Any(category => category.ToSlug() == areaName)
            )
            {
                problems.Add(
                    new SettingsFileProblem(
                        string.Empty,
                        $"Unknown area \"{Clip(areaName)}\"."
                    )
                );
                continue;
            }

            if (areaNode is not JsonObject sections)
            {
                problems.Add(
                    new SettingsFileProblem(
                        string.Empty,
                        $"Area \"{areaName}\" must be an object of sections."
                    )
                );
                continue;
            }

            foreach ((string sectionName, JsonNode? sectionNode) in sections)
            {
                ReadSection(
                    areaName,
                    sectionName,
                    sectionNode,
                    catalog,
                    values,
                    seen,
                    problems
                );
            }
        }

        return new ParsedSettingsFile(values, problems, exportedFrom);
    }

    private static void ReadSection(
        string areaName,
        string sectionName,
        JsonNode? sectionNode,
        IReadOnlyList<SettingDefinition> catalog,
        List<KeyValuePair<string, JsonNode?>> values,
        HashSet<string> seen,
        List<SettingsFileProblem> problems
    )
    {
        if (
            !catalog.Any(setting =>
                setting.Area == areaName && setting.Section == sectionName
            )
        )
        {
            problems.Add(
                new SettingsFileProblem(
                    string.Empty,
                    $"Unknown section \"{Clip(sectionName)}\" in area \"{areaName}\"."
                )
            );
            return;
        }

        if (sectionNode is not JsonObject entries)
        {
            problems.Add(
                new SettingsFileProblem(
                    string.Empty,
                    $"Section \"{sectionName}\" must be an object of settings."
                )
            );
            return;
        }

        foreach ((string key, JsonNode? entry) in entries)
        {
            SettingDefinition? definition = catalog.FirstOrDefault(setting =>
                setting.Key == key
            );
            if (definition is null)
            {
                problems.Add(
                    new SettingsFileProblem(
                        Clip(key),
                        "There is no such setting."
                    )
                );
            }
            else if (
                definition.Area != areaName
                || definition.Section != sectionName
            )
            {
                problems.Add(
                    new SettingsFileProblem(
                        key,
                        $"It belongs under area \"{definition.Area}\", section \"{definition.Section}\"."
                    )
                );
            }
            else if (!seen.Add(key))
            {
                problems.Add(
                    new SettingsFileProblem(key, "It is listed twice.")
                );
            }
            else if (entry is JsonObject fields)
            {
                string? unknown = fields
                    .Select(field => field.Key)
                    .FirstOrDefault(name => !_entryProperties.Contains(name));
                if (unknown is not null)
                {
                    problems.Add(
                        new SettingsFileProblem(
                            key,
                            $"Unknown property \"{Clip(unknown)}\"."
                        )
                    );
                }
                else if (fields.ContainsKey("value"))
                {
                    values.Add(
                        new KeyValuePair<string, JsonNode?>(
                            key,
                            fields["value"]
                        )
                    );
                }
                else
                {
                    // Named without a value: refused, so --replace can never
                    // treat it as absent and reset it.
                    problems.Add(
                        new SettingsFileProblem(
                            key,
                            "The entry has no \"value\"."
                        )
                    );
                }
            }
            else
            {
                values.Add(new KeyValuePair<string, JsonNode?>(key, entry));
            }
        }
    }

    private static ParsedSettingsFile Refused(string reason) =>
        new([], [new SettingsFileProblem(string.Empty, reason)]);

    // Names come from the file, so they are cut short and stripped of control
    // characters before they are printed.
    internal static string Clip(string name)
    {
        string clean = new(
            name.Where(character => !char.IsControl(character)).ToArray()
        );
        return clean.Length <= 80 ? clean : clean[..80] + "...";
    }
}
