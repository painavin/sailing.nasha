/*
 * Module Name
 *
 *      SettingsTransfer.cs
 *
 * Reference
 *
 *      docs/architecture/settings/settings.md section 11
 *      docs/architecture/tech-stack.md section 8
 *      docs/architecture/tracking/gps-fix-privacy.md section 5
 *      docs/architecture/tracking/gps-fix-privacy.md section 6
 *
 * Abstract
 *
 *      Export and import of the owner's settings. Export reads the effective
 *      values; import plans first (every entry validated like "set", nothing
 *      written), then applies key by key through SettingsService, so each
 *      change keeps its ETag check, confirmation rule and audit entries. No
 *      value is ever put in a message here.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Export;

namespace NashaLib.Settings;

public enum ImportAction
{
    Change,
    Unchanged,
}

// NeedsConfirmation only marks the dry run's line: --apply is the confirmation.
public sealed record PlannedEntry(
    SettingDefinition Definition,
    ImportAction Action,
    JsonNode? Before,
    JsonNode? After,
    string ETag,
    bool NeedsConfirmation
);

public sealed record SettingsImportPlan(
    IReadOnlyList<PlannedEntry> Entries,
    IReadOnlyList<SettingsFileProblem> Problems
)
{
    // Flagged settings: never checked or applied, whatever the file holds.
    public IReadOnlyList<SettingDefinition> SetByHand { get; init; } = [];

    public int Changed =>
        Entries.Count(entry => entry.Action == ImportAction.Change);

    public int Unchanged =>
        Entries.Count(entry => entry.Action == ImportAction.Unchanged);

    public int NeedingConfirmation =>
        Entries.Count(entry => entry.NeedsConfirmation);
}

public sealed class SettingsApplyOptions(string actor)
{
    public string Actor { get; } = actor;
}

public sealed record SettingsApplyOutcome(
    IReadOnlyList<string> Written,
    IReadOnlyList<string> NotWritten,
    Error? Failure
);

public sealed record SettingsExport(
    string Text,
    int Exported,
    int Skipped,
    IReadOnlyList<SettingDefinition> SetByHand
);

public sealed class SettingsTransfer(
    SettingsService service,
    IReadOnlyList<SettingDefinition>? catalog = null
)
{
    private readonly IReadOnlyList<SettingDefinition> _catalog = catalog
        ?? SettingsCatalog.All;

    public ParsedSettingsFile Parse(byte[] content) =>
        SettingsFile.Parse(content, _catalog);

    public static IReadOnlyList<SettingDefinition> SetByHandOf(
        IEnumerable<SettingDefinition> catalog
    ) =>
        [
            .. catalog.Where(setting =>
                setting.IsEditable && setting.IsSetByHand
            ),
        ];

    // One archive row per exported setting: its entry of the settings file.
    public static IReadOnlyList<ArchiveSettingRow> RowsOf(string fileText)
    {
        ArgumentNullException.ThrowIfNull(fileText);

        List<ArchiveSettingRow> rows = [];
        JsonObject areas =
            (JsonNode.Parse(fileText) as JsonObject)?["areas"] as JsonObject
            ?? throw new FormatException("The settings text has no areas.");
        foreach ((string _, JsonNode? sections) in areas)
        {
            foreach ((string _, JsonNode? entries) in sections!.AsObject())
            {
                foreach ((string key, JsonNode? entry) in entries!.AsObject())
                {
                    rows.Add(new ArchiveSettingRow(key, entry!.ToJsonString()));
                }
            }
        }

        rows.Sort((left, right) => string.CompareOrdinal(left.Key, right.Key));
        return rows;
    }

    // The archive's rows as a parsed file. A key that is no setting, a body
    // that is not an object with a value, or a key twice is a problem that
    // refuses the import (the archive is untrusted input).
    public ParsedSettingsFile FromRows(
        IEnumerable<ArchiveSettingRow> rows,
        string? exportedFrom
    )
    {
        ArgumentNullException.ThrowIfNull(rows);

        List<KeyValuePair<string, JsonNode?>> values = [];
        List<SettingsFileProblem> problems = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (ArchiveSettingRow row in rows)
        {
            if (!_catalog.Any(setting => setting.Key == row.Key))
            {
                problems.Add(
                    new SettingsFileProblem(
                        string.Empty,
                        $"The archive holds a setting that does not exist: \"{SettingsFile.Clip(row.Key)}\"."
                    )
                );
                continue;
            }

            if (!seen.Add(row.Key))
            {
                problems.Add(
                    new SettingsFileProblem(row.Key, "It is listed twice.")
                );
                continue;
            }

            JsonObject? body;
            try
            {
                body = JsonNode.Parse(row.Body) as JsonObject;
            }
            catch (JsonException)
            {
                body = null;
            }

            if (body is null || !body.ContainsKey("value"))
            {
                problems.Add(
                    new SettingsFileProblem(
                        row.Key,
                        "Its row is not an object with a value."
                    )
                );
                continue;
            }

            values.Add(new(row.Key, body["value"]?.DeepClone()));
        }

        return new ParsedSettingsFile(values, problems, exportedFrom);
    }

    public async Task<Result<SettingsExport>> ExportAsync(
        bool template,
        string exportedFrom,
        CancellationToken cancellationToken
    )
    {
        // A template holds the catalog defaults, so it reads no stored value at
        // all.
        Dictionary<string, SettingState> states = new(StringComparer.Ordinal);
        if (!template)
        {
            Result<IReadOnlyList<SettingState>> listed =
                await service.ListAsync(
                    SettingsCommands.OwnerRoles,
                    cancellationToken
                );
            if (listed.IsFailure)
            {
                return listed.Error;
            }

            states = listed.Value.ToDictionary(
                state => state.Definition.Key,
                StringComparer.Ordinal
            );
        }

        string text = SettingsFile.Serialize(
            _catalog,
            definition =>
                template ? definition.Default : states[definition.Key].Value,
            exportedFrom
        );
        int exported = _catalog.Count(SettingsFile.IsExportable);
        return new SettingsExport(
            text,
            exported,
            _catalog.Count - exported,
            SetByHandOf(_catalog)
        );
    }

    // Nothing is written. A problem anywhere refuses the whole file, so Entries
    // are only trusted when Problems is empty.
    public async Task<Result<SettingsImportPlan>> PlanAsync(
        ParsedSettingsFile file,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(file);

        Result<IReadOnlyList<SettingState>> listed = await service.ListAsync(
            SettingsCommands.OwnerRoles,
            cancellationToken
        );
        if (listed.IsFailure)
        {
            return listed.Error;
        }

        Dictionary<string, SettingState> states = listed.Value.ToDictionary(
            state => state.Definition.Key,
            StringComparer.Ordinal
        );
        List<SettingsFileProblem> problems = [.. file.Problems];
        Dictionary<string, PlannedEntry> planned = new(StringComparer.Ordinal);
        foreach ((string key, JsonNode? raw) in file.Values)
        {
            SettingState state = states[key];
            SettingDefinition definition = state.Definition;
            if (definition.IsSetByHand)
            {
                continue;
            }

            if (!definition.IsEditable)
            {
                problems.Add(
                    new SettingsFileProblem(
                        key,
                        "It cannot be changed here (read-only, shown only, or coming soon)."
                    )
                );
                continue;
            }

            PlannedEntry? entry = await PlanKeyAsync(
                state,
                raw,
                problems,
                cancellationToken
            );
            if (entry is not null)
            {
                planned[key] = entry;
            }
        }

        List<PlannedEntry> entries = new();
        foreach (
            SettingDefinition definition in _catalog.Where(setting =>
                setting.IsEditable && !setting.IsSetByHand
            )
        )
        {
            if (planned.TryGetValue(definition.Key, out PlannedEntry? entry))
            {
                entries.Add(entry);
            }
        }

        if (problems.Count == 0)
        {
            Error? together = await service.CheckTogetherAsync(
                entries
                    .Where(entry => entry.Action == ImportAction.Change)
                    .ToDictionary(
                        entry => entry.Definition.Key,
                        entry => entry.After,
                        StringComparer.Ordinal
                    ),
                cancellationToken
            );
            if (together is not null)
            {
                // An options message could carry a value, so it is shown only
                // when no sensitive setting is involved.
                bool sensitive = entries.Any(entry =>
                    entry.Definition.Sensitive
                    && entry.Action == ImportAction.Change
                );
                problems.Add(
                    new SettingsFileProblem(
                        string.Empty,
                        sensitive
                            ? "The settings are not valid together (details hidden: a sensitive setting is involved)."
                            : "The settings are not valid together: "
                                + together.Message
                    )
                );
            }
        }

        return new SettingsImportPlan(entries, problems)
        {
            SetByHand = SetByHandOf(_catalog),
        };
    }

    // Safety rules first, then one SaveAsync/ResetAsync per key with the ETag
    // the plan read; the first failure stops the run and says what was and was
    // not written.
    public async Task<Result<SettingsApplyOutcome>> ApplyAsync(
        SettingsImportPlan plan,
        SettingsApplyOptions options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(options);

        if (plan.Problems.Count > 0)
        {
            return Error.Validation(
                "The file has problems; nothing was written."
            );
        }

        // Tightening first, so a run between two writes never sees a looser
        // delay without its zone; the sort is stable.
        List<PlannedEntry> todo = plan
            .Entries.Where(entry => entry.Action == ImportAction.Change)
            .OrderBy(entry => IsTightening(entry) ? 0 : 1)
            .ToList();
        List<string> written = new();
        for (int entryIdx = 0; entryIdx < todo.Count; entryIdx++)
        {
            PlannedEntry entry = todo[entryIdx];
            SettingsEdit edit = new(
                options.Actor,
                SettingsCommands.OwnerRoles,
                entry.Definition.Key,
                entry.ETag
            )
            {
                Confirm = true,
            };
            Error? failure;
            bool stored = false;
            try
            {
                Result<SettingState> saved = await service.SaveAsync(
                    edit,
                    entry.After,
                    cancellationToken
                );
                failure = saved.IsFailure ? saved.Error : null;
            }
            catch (Exception problem)
                when (problem is not OperationCanceledException)
            {
                // Infrastructure failure, perhaps after the store write (the
                // audit entry, the refresh): look before saying "not written".
                stored = await IsStoredAsync(entry, cancellationToken);
                string state = stored
                    ? "the value IS stored but a later step failed; check the audit log"
                    : "the value may not be stored";
                failure = new Error(
                    ErrorKind.Busy,
                    $"Writing stopped on an unexpected {problem.GetType().Name}; {state}."
                );
            }

            if (failure is not null)
            {
                string reason =
                    failure.Kind == ErrorKind.Conflict
                        ? "It changed since the plan; run the dry run again."
                        : failure.Message;
                if (stored)
                {
                    written.Add(entry.Definition.Key);
                }

                return new SettingsApplyOutcome(
                    written,
                    todo.Skip(stored ? entryIdx + 1 : entryIdx)
                        .Select(left => left.Definition.Key)
                        .ToList(),
                    failure with
                    {
                        Message = $"{entry.Definition.Key}: {reason}",
                    }
                );
            }

            written.Add(entry.Definition.Key);
        }

        return new SettingsApplyOutcome(written, [], null);
    }

    // A read that fails too counts as "not stored": the message still says the
    // value may not be stored, never that it is certain.
    private async Task<bool> IsStoredAsync(
        PlannedEntry entry,
        CancellationToken cancellationToken
    )
    {
        try
        {
            Result<JsonNode?> now = await service.ReadStoredAsync(
                entry.Definition,
                cancellationToken
            );
            return now.IsSuccess
                && SettingsCodec.SameValue(
                    now.Value ?? entry.Definition.Default,
                    entry.After
                );
        }
        catch (Exception problem)
            when (problem is not OperationCanceledException)
        {
            return false;
        }
    }

    // The one definition of "tightening": a privacy setting that gets stricter
    // (longer delay, bigger hold-back, zones only added or grown). Anything not
    // decidable here (alarms, other settings, unreadable zones) counts as
    // loosening and is written last.
    internal static bool IsTightening(PlannedEntry entry) =>
        entry.Definition.Confirmation switch
        {
            // The confirmation rule only fires at 0, so compare the numbers: only
            // after >= before is stricter.
            SettingConfirmation.OnDecrease or SettingConfirmation.OnZero =>
                TryNumber(
                    entry.Before ?? entry.Definition.Default,
                    out decimal before
                )
                    && TryNumber(entry.After, out decimal after)
                    && after >= before,
            SettingConfirmation.OnRemoveOrShrink =>
                !SettingsService.NeedsConfirmation(
                    entry.Definition,
                    entry.Before,
                    entry.After
                ),
            _ => false,
        };

    private static bool TryNumber(JsonNode? node, out decimal number)
    {
        number = 0m;
        if (node is not JsonValue)
        {
            return false;
        }

        System.Text.Json.JsonElement element =
            System.Text.Json.JsonSerializer.SerializeToElement(node);
        return element.ValueKind == System.Text.Json.JsonValueKind.Number
            && element.TryGetDecimal(out number);
    }

    private async Task<PlannedEntry?> PlanKeyAsync(
        SettingState state,
        JsonNode? raw,
        List<SettingsFileProblem> problems,
        CancellationToken cancellationToken
    )
    {
        SettingDefinition definition = state.Definition;
        if (raw is not null && SettingsCodec.SameValue(raw, state.Value))
        {
            // Equal to what is in force: nothing to validate or write (an unset
            // recipient list round-trips this way).
            return new PlannedEntry(
                definition,
                ImportAction.Unchanged,
                state.Value,
                state.Value,
                state.ETag,
                false
            );
        }

        IReadOnlyList<string>? choices = null;
        if (definition.ChoiceSource is not null)
        {
            try
            {
                choices = await service.ChoicesAsync(
                    definition,
                    cancellationToken
                );
            }
            catch (InvalidOperationException)
            {
                problems.Add(
                    new SettingsFileProblem(
                        definition.Key,
                        "Its choices can only be listed by the site; set it on the settings page."
                    )
                );
                return null;
            }
        }

        // SettingValidator is the same check "set" runs, and its messages never
        // contain the value.
        Result<JsonNode?> validated = SettingValidator.Validate(
            definition,
            raw,
            choices
        );
        if (validated.IsFailure)
        {
            problems.Add(
                new SettingsFileProblem(definition.Key, validated.Error.Message)
            );
            return null;
        }

        Error? recipientsRefused = await service.CheckRecipientsAsync(
            definition.Key,
            validated.Value,
            cancellationToken
        );
        if (recipientsRefused is not null)
        {
            problems.Add(
                new SettingsFileProblem(
                    definition.Key,
                    recipientsRefused.Message
                )
            );
            return null;
        }

        if (SettingsCodec.SameValue(validated.Value, state.Value))
        {
            return new PlannedEntry(
                definition,
                ImportAction.Unchanged,
                state.Value,
                state.Value,
                state.ETag,
                false
            );
        }

        return new PlannedEntry(
            definition,
            ImportAction.Change,
            state.Value,
            validated.Value,
            state.ETag,
            SettingsService.NeedsConfirmation(
                definition,
                state.Value,
                validated.Value
            )
        );
    }
}
