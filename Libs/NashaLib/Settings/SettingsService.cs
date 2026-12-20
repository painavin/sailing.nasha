/*
 * Module Name
 *
 *      SettingsService.cs
 *
 *      Reads, saves and resets owner settings: catalog validation, then the
 *      options validators, a per-setting ETag check, confirmation where the
 *      catalog asks for it, and the audit trail. One setting at a time.
 *
 *      A save is: check everything, write an "intent" audit entry (if that
 *      fails nothing is written), write the value, write the "applied" entry
 *      and the change list. The intent entry makes the edit audited before it
 *      can take effect.
 *
 * Reference
 *
 *      docs/architecture/settings/settings.md section 4
 *      docs/architecture/common/security.md section 1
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
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Notify;
using NashaLib.Tracking;

namespace NashaLib.Settings;

public sealed record SettingState(
    SettingDefinition Definition,
    JsonNode? Value,
    bool IsDefault,
    string ETag
);

public sealed record SettingChange(
    string Key,
    string Label,
    DateTimeOffset At,
    string Kind,
    string Summary
);

// Lists the choices of a setting at run time (for example the dated basemap
// files); one per SettingDefinition.ChoiceSource.
public interface ISettingChoiceSource
{
    string Name { get; }

    Task<IReadOnlyList<string>> ListAsync(CancellationToken cancellationToken);

    // A plain line under the row when nothing valid is chosen or nothing can
    // be; null when all is well.
    Task<SettingNotice?> NoticeAsync(
        string? chosen,
        IReadOnlyList<string> listed,
        CancellationToken cancellationToken
    ) => Task.FromResult<SettingNotice?>(null);
}

// Locked: the control is disabled (nothing to pick); Warning: the row shows a
// warning badge, otherwise the line is only information.
public sealed record SettingNotice(string Text, bool Warning, bool Locked);

public sealed class SettingsService(
    ISettingsStore store,
    ISettingsReader reader,
    IAuditLog auditLog,
    IEnumerable<ISettingsOptionsCheck> optionsChecks,
    IEnumerable<ISettingChoiceSource> choiceSources,
    TimeProvider timeProvider,
    IReadOnlyList<SettingDefinition>? catalog = null,
    AlertRecipientsCheck? recipientsCheck = null,
    RunLock? runLock = null
)
{
    [FixedLimit(
        FixedLimitArea.Processing,
        "Recent settings changes kept in the change history",
        "changes"
    )]
    public const int MaxChanges = 20;

    private const string ValuesProperty = "values";

    private readonly IReadOnlyList<SettingDefinition> _catalog = catalog
        ?? SettingsCatalog.All;

    // Reads go through the reader's 30 second cache (a save in this process
    // refreshes it); a stale ETag only means a 412 on save.
    public async Task<Result<IReadOnlyList<SettingState>>> ListAsync(
        IReadOnlySet<Role> roles,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(roles);

        SettingsSnapshot snapshot = await reader.GetAsync(cancellationToken);
        return Result.Success<IReadOnlyList<SettingState>>(
            _catalog
                .Where(definition =>
                    RoleRules.Satisfies(roles, definition.ReadRole)
                )
                .Select(definition => StateOf(definition, snapshot))
                .ToList()
        );
    }

    public async Task<Result<SettingState>> GetAsync(
        IReadOnlySet<Role> roles,
        string key,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(roles);

        Result<SettingDefinition> found = Find(key, roles, edit: false);
        return found.IsFailure
            ? found.Error
            : StateOf(found.Value, await reader.GetAsync(cancellationToken));
    }

    // The choices a Choice setting allows right now, including the run-time
    // ones.
    public async Task<IReadOnlyList<string>> ChoicesAsync(
        SettingDefinition definition,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(definition);

        List<string> choices = new(definition.Choices ?? []);
        if (definition.ChoiceSource is { } name)
        {
            ISettingChoiceSource source = choiceSources.FirstOrDefault(
                candidate => candidate.Name == name
            )
                ?? throw new InvalidOperationException(
                    $"No choice source '{name}' is registered for {definition.Key}."
                );
            choices.AddRange(
                (await source.ListAsync(cancellationToken)).Where(choice =>
                    !choices.Contains(choice, StringComparer.Ordinal)
                )
            );
        }

        return choices;
    }

    // The notice of a run-time choice setting, from the files listed now (null
    // for any other setting).
    public async Task<SettingNotice?> NoticeAsync(
        SettingDefinition definition,
        JsonNode? value,
        IReadOnlyList<string> listed,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(definition);

        ISettingChoiceSource? source = definition.ChoiceSource is { } name
            ? choiceSources.FirstOrDefault(candidate => candidate.Name == name)
            : null;
        string? chosen =
            value is JsonValue text && text.TryGetValue(out string? letters)
                ? letters
                : null;
        return source is null
            ? null
            : await source.NoticeAsync(
                chosen,
                [.. listed.Where(choice => choice.Length > 0)],
                cancellationToken
            );
    }

    public Task<Result<SettingState>> SaveAsync(
        SettingsEdit edit,
        JsonNode? value,
        CancellationToken cancellationToken
    ) => ChangeAsync(edit, value, reset: false, cancellationToken);

    // Reset to default: removes the stored value, so the catalog default
    // applies again.
    public Task<Result<SettingState>> ResetAsync(
        SettingsEdit edit,
        CancellationToken cancellationToken
    ) => ChangeAsync(edit, null, reset: true, cancellationToken);

    // The stored value read straight from the store (not the reader's cache),
    // for checking what a failed save left behind.
    public async Task<Result<JsonNode?>> ReadStoredAsync(
        SettingDefinition definition,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(definition);

        Result<JsonObject?> read = await store.ReadAsync(
            Vessels.Nasha,
            SettingDocuments.IdOf(definition.Area),
            cancellationToken
        );
        return read.IsFailure
            ? read.Error
            : StoredValue(definition, read.Value);
    }

    // Everything a save checks except the ETag and the confirmation, so a CLI
    // dry run can say what would happen.
    public async Task<Result<JsonNode?>> ValidateAsync(
        IReadOnlySet<Role> roles,
        string key,
        JsonNode? proposed,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(roles);

        Result<SettingDefinition> found = Find(key, roles, edit: true);
        if (found.IsFailure)
        {
            return found.Error;
        }

        Error? editable = CheckEditable(found.Value);
        return editable is not null
            ? editable
            : await ValidateValueAsync(
                found.Value,
                proposed,
                cancellationToken
            );
    }

    // True when a save of this change needs confirm; the same rule SaveAsync
    // applies, so a plan can list it first.
    public static bool NeedsConfirmation(
        SettingDefinition definition,
        JsonNode? before,
        JsonNode? after
    ) =>
        RequiredConfirmation(definition, before ?? definition.Default, after)
            is not null;

    // The options validators over the whole proposed set (null node = back to
    // default), so an import is checked as one change, not key by key.
    public async Task<Error?> CheckTogetherAsync(
        IReadOnlyDictionary<string, JsonNode?> proposed,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(proposed);

        SettingsSnapshot snapshot = await reader.GetAsync(cancellationToken);
        Dictionary<string, JsonNode?> candidate = new(
            snapshot.Stored,
            StringComparer.Ordinal
        );
        foreach ((string key, JsonNode? value) in proposed)
        {
            if (value is null)
            {
                candidate.Remove(key);
            }
            else
            {
                candidate[key] = value;
            }
        }

        foreach (
            ISettingsOptionsCheck check in optionsChecks.Where(check =>
                proposed.Keys.Any(key =>
                    key.StartsWith(
                        check.SectionName + ":",
                        StringComparison.Ordinal
                    )
                )
            )
        )
        {
            Result checkedValues = check.Check(candidate);
            if (checkedValues.IsFailure)
            {
                return Error.Validation("value", checkedValues.Error.Message);
            }
        }

        return null;
    }

    public async Task<Result<IReadOnlyList<SettingChange>>> ChangesAsync(
        IReadOnlySet<Role> roles,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(roles);

        Result<JsonObject?> read = await store.ReadAsync(
            Vessels.Nasha,
            SettingDocuments.ChangesId,
            cancellationToken
        );
        if (read.IsFailure)
        {
            return read.Error;
        }

        List<SettingChange> changes = new();
        if (read.Value?["entries"] is JsonArray entries)
        {
            foreach (JsonObject entry in entries.OfType<JsonObject>())
            {
                string key = entry["key"]?.GetValue<string>() ?? string.Empty;

                // Only what the caller could read; a key this build doesn't
                // know is skipped.
                SettingDefinition? definition = _catalog.FirstOrDefault(
                    candidate => candidate.Key == key
                );
                if (
                    definition is not null
                    && RoleRules.Satisfies(roles, definition.ReadRole)
                )
                {
                    changes.Add(
                        new SettingChange(
                            key,
                            definition.Label,
                            StoredInstant.FromEpochMilliseconds(
                                entry["at"]?.GetValue<long>() ?? 0
                            ),
                            entry["kind"]?.GetValue<string>() ?? "updated",
                            entry["summary"]?.GetValue<string>() ?? string.Empty
                        )
                    );
                }
            }
        }

        return Result.Success<IReadOnlyList<SettingChange>>(changes);
    }

    private static SettingState StateOf(
        SettingDefinition definition,
        SettingsSnapshot snapshot
    ) =>
        definition.Kind != SettingKind.Value
            ? new SettingState(
                definition,
                definition.Default?.DeepClone(),
                true,
                SettingsCodec.DefaultETag
            )
        : snapshot.Stored.TryGetValue(definition.Key, out JsonNode? stored)
            ? new SettingState(
                definition,
                stored?.DeepClone(),
                false,
                SettingsCodec.ETagOf(stored)
            )
        : new SettingState(
            definition,
            definition.Default?.DeepClone(),
            true,
            SettingsCodec.DefaultETag
        );

    // 404 when it isn't a setting; 403 when the role is too low. The catalog is
    // public knowledge to the owner only.
    private Result<SettingDefinition> Find(
        string key,
        IReadOnlySet<Role> roles,
        bool edit
    )
    {
        SettingDefinition? definition = _catalog.FirstOrDefault(candidate =>
            candidate.Key == key
        );
        if (definition is null)
        {
            return Error.NotFound("There is no such setting.");
        }

        Role required = edit ? definition.EditRole : definition.ReadRole;
        return RoleRules.Satisfies(roles, required)
            ? definition
            : Error.Forbidden($"This needs the {required} role.");
    }

    private static Error? CheckEditable(SettingDefinition definition)
    {
        if (definition.ReadOnly)
        {
            return Error.Validation(
                $"\"{definition.Label}\" is read-only here. {definition.Help}"
            );
        }

        if (definition.Kind != SettingKind.Value)
        {
            return Error.Validation(
                $"\"{definition.Label}\" is shown for information and can't be changed."
            );
        }

        return definition.Wired
            ? null
            : Error.Validation(
                $"\"{definition.Label}\" is coming soon; nothing reads it yet."
            );
    }

    private async Task<Result<JsonNode?>> ValidateValueAsync(
        SettingDefinition definition,
        JsonNode? proposed,
        CancellationToken cancellationToken
    )
    {
        if (
            definition.ChoiceSource is { } name
            && !choiceSources.Any(candidate => candidate.Name == name)
        )
        {
            return Error.Validation(
                $"The choices for \"{definition.Label}\" can only be listed by the site; use the settings page."
            );
        }

        Result<JsonNode?> validated = SettingValidator.Validate(
            definition,
            proposed,
            definition.ChoiceSource is null
                ? null
                : await ChoicesAsync(definition, cancellationToken)
        );
        if (validated.IsFailure)
        {
            return validated;
        }

        Error? optionsFailure = CheckOptions(
            definition,
            validated.Value,
            await reader.GetAsync(cancellationToken)
        );
        if (optionsFailure is not null)
        {
            return optionsFailure;
        }

        Error? recipientsFailure = await CheckRecipientsAsync(
            definition.Key,
            validated.Value,
            cancellationToken
        );
        return recipientsFailure is not null ? recipientsFailure : validated;
    }

    // Who may be added to the alert list is decided here, so the settings
    // page, "settings set" and a file import share it. No check, no save.
    public async Task<Error?> CheckRecipientsAsync(
        string key,
        JsonNode? value,
        CancellationToken cancellationToken
    )
    {
        if (key != SettingKeys.AlertRecipients)
        {
            return null;
        }

        if (recipientsCheck is null)
        {
            return Error.Validation(
                "value",
                "The alert list cannot be checked here, so it is not changed."
            );
        }

        List<string> proposed = value is JsonArray ids
            ?
            [
                .. ids.OfType<JsonValue>()
                    .Select(id =>
                        id.TryGetValue(out string? text) ? text : string.Empty
                    ),
            ]
            : [];
        return await recipientsCheck.CheckAsync(proposed, cancellationToken);
    }

    private Error? CheckOptions(
        SettingDefinition definition,
        JsonNode? normalised,
        SettingsSnapshot snapshot
    )
    {
        ISettingsOptionsCheck? check = optionsChecks.FirstOrDefault(candidate =>
            definition.Key.StartsWith(
                candidate.SectionName + ":",
                StringComparison.Ordinal
            )
        );
        if (check is null)
        {
            return null;
        }

        Dictionary<string, JsonNode?> candidateValues = new(
            snapshot.Stored,
            StringComparer.Ordinal
        )
        {
            [definition.Key] = normalised,
        };
        Result checkedValues = check.Check(candidateValues);
        return checkedValues.IsFailure
            ? Error.Validation("value", checkedValues.Error.Message)
            : null;
    }

    private async Task<Result<SettingState>> ChangeAsync(
        SettingsEdit edit,
        JsonNode? proposed,
        bool reset,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(edit);

        Result<SettingDefinition> found = Find(
            edit.Key,
            edit.Roles,
            edit: true
        );
        if (found.IsFailure)
        {
            return found.Error;
        }

        SettingDefinition definition = found.Value;
        Error? editable = CheckEditable(definition);
        if (editable is not null)
        {
            return editable;
        }

        // A run reads this setting, so changing it now would change how the
        // segments are made: the save takes the run lock for its own writes.
        if (SettingsCatalog.IsReadByRun(edit.Key))
        {
            // Fail closed, as the recipients check does: no lock, no change.
            if (runLock is null)
            {
                return Error.Validation(
                    "value",
                    "The run lock is not available here, so this setting "
                        + "is not changed."
                );
            }

            return await runLock.EditAllAsync(
                lockedToken =>
                    ChangeLockedAsync(
                        definition,
                        edit,
                        proposed,
                        reset,
                        lockedToken
                    ),
                cancellationToken
            );
        }

        return await ChangeLockedAsync(
            definition,
            edit,
            proposed,
            reset,
            cancellationToken
        );
    }

    private async Task<Result<SettingState>> ChangeLockedAsync(
        SettingDefinition definition,
        SettingsEdit edit,
        JsonNode? proposed,
        bool reset,
        CancellationToken cancellationToken
    )
    {
        if (
            string.IsNullOrWhiteSpace(edit.IfMatch)
            || edit.IfMatch.Trim() == "*"
        )
        {
            return Error.Validation(
                "If-Match",
                "Send the etag you read in an If-Match header."
            );
        }

        JsonNode? normalised = null;
        if (!reset)
        {
            Result<JsonNode?> validated = await ValidateValueAsync(
                definition,
                proposed,
                cancellationToken
            );
            if (validated.IsFailure)
            {
                return validated.Error;
            }

            normalised = validated.Value;
        }

        // Check against what is stored right now, and decide the audit detail
        // from it, before anything is written.
        string area = SettingDocuments.IdOf(definition.Area);
        Result<JsonObject?> read = await store.ReadAsync(
            Vessels.Nasha,
            area,
            cancellationToken
        );
        if (read.IsFailure)
        {
            return read.Error;
        }

        JsonNode? before = StoredValue(definition, read.Value);
        JsonNode? effectiveBefore = before
            ?? UnreadableZones(definition, read.Value)
            ?? definition.Default;
        Verdict verdict = Judge(
            edit,
            definition,
            before,
            effectiveBefore,
            reset ? definition.Default : normalised,
            reset
        );
        if (verdict.Failure is not null)
        {
            return verdict.Failure;
        }

        JsonNode? after = reset ? null : normalised;
        DateTimeOffset now = timeProvider.GetUtcNow();
        if (verdict.NoChange)
        {
            return StateOfValue(definition, before);
        }

        // 1. Intent: audited before it can take effect. If this throws, nothing
        //    has been written and the request fails.
        JsonNode? effectiveAfter = reset ? definition.Default : normalised;
        List<string> detail = AuditDetail(
            definition,
            effectiveBefore,
            effectiveAfter
        );
        await auditLog.AppendAsync(
            Entry(
                edit,
                now,
                AuditActions.SettingIntent,
                definition,
                [$"intent: {ActionName(definition, reset)}", .. detail]
            ),
            cancellationToken
        );

        // 2. The write re-checks the ETag against the fresh document, so a
        //    racing save is a conflict, never a lost update.
        Error? raced = null;
        Result written = await store.UpdateAsync(
            Vessels.Nasha,
            area,
            body =>
            {
                JsonObject values =
                    body[ValuesProperty] as JsonObject ?? new JsonObject();
                JsonNode? current = values.TryGetPropertyValue(
                    definition.Key,
                    out JsonNode? node
                )
                    ? SettingsCodec.Accept(definition, node)
                    : null;
                if (
                    !SettingsCodec.SameETag(
                        edit.IfMatch,
                        SettingsCodec.ETagOf(current)
                    ) || !SettingsCodec.SameValue(current, before)
                )
                {
                    raced = Error.Conflict(
                        "Someone else changed this since you read it."
                    ) with
                    {
                        Details = StateOfValue(definition, current),
                    };
                    return raced;
                }

                if (reset)
                {
                    values.Remove(definition.Key);
                }
                else
                {
                    values[definition.Key] = SettingsCodec.Encode(
                        definition,
                        after
                    );
                }

                body[ValuesProperty] = values;
                body["updatedAt"] = StoredInstant.ToEpochMilliseconds(now);
                return Result.Success();
            },
            cancellationToken
        );

        if (written.IsFailure)
        {
            // The intent was recorded and the edit did not happen: say so, so
            // the trail never shows a change that didn't occur.
            await auditLog.AppendAsync(
                Entry(
                    edit,
                    now,
                    AuditActions.SettingAborted,
                    definition,
                    [
                        $"aborted: {ActionName(definition, reset)}",
                        written.Error.Kind.ToString(),
                    ]
                ),
                cancellationToken
            );
            return written.Error;
        }

        // 3. Applied: the completion entry, the change list and a reader
        //    refresh.
        await auditLog.AppendAsync(
            Entry(
                edit,
                now,
                CompletionAction(definition, reset),
                definition,
                ["applied", .. detail]
            ),
            cancellationToken
        );
        await AddChangeAsync(
            definition,
            reset,
            effectiveBefore,
            effectiveAfter,
            now,
            cancellationToken
        );
        await reader.RefreshAsync(cancellationToken);
        return StateOfValue(definition, after);
    }

    private static SettingState StateOfValue(
        SettingDefinition definition,
        JsonNode? stored
    ) =>
        stored is null
            ? new SettingState(
                definition,
                definition.Default?.DeepClone(),
                true,
                SettingsCodec.DefaultETag
            )
            : new SettingState(
                definition,
                stored.DeepClone(),
                false,
                SettingsCodec.ETagOf(stored)
            );

    // The same form the reader keeps, so the ETag the page got and the one
    // checked here are hashed from the same value.
    private static JsonNode? StoredValue(
        SettingDefinition definition,
        JsonObject? body
    ) =>
        body?[ValuesProperty] is JsonObject values
        && values.TryGetPropertyValue(definition.Key, out JsonNode? node)
            ? SettingsCodec.Accept(definition, node)
            : null;

    private readonly record struct Verdict(Error? Failure, bool NoChange);

    // A zone list that is stored but cannot be read never took effect, but
    // replacing it still needs the confirmation: it may hold zones the Owner
    // meant to keep. Returned as the raw value so the zone parse fails and the
    // confirmation applies.
    private static JsonNode? UnreadableZones(
        SettingDefinition definition,
        JsonObject? body
    ) =>
        definition.ListShape == ListShape.Zones
        && body?[ValuesProperty] is JsonObject values
        && values.TryGetPropertyValue(definition.Key, out JsonNode? node)
        && node is not null
        && SettingsCodec.Accept(definition, node) is null
            ? node.DeepClone()
            : null;

    private static Verdict Judge(
        SettingsEdit edit,
        SettingDefinition definition,
        JsonNode? before,
        JsonNode? effectiveBefore,
        JsonNode? effectiveAfter,
        bool reset
    )
    {
        if (!SettingsCodec.SameETag(edit.IfMatch, SettingsCodec.ETagOf(before)))
        {
            return new Verdict(
                Error.Conflict(
                    "Someone else changed this since you read it."
                ) with
                {
                    Details = StateOfValue(definition, before),
                },
                false
            );
        }

        string? confirmation = RequiredConfirmation(
            definition,
            effectiveBefore,
            effectiveAfter
        );
        if (confirmation is not null && !edit.Confirm)
        {
            return new Verdict(
                Error.Validation("confirm", confirmation),
                false
            );
        }

        bool same =
            SettingsCodec.SameValue(effectiveBefore, effectiveAfter)
            && (reset ? before is null : before is not null);
        return new Verdict(null, same);
    }

    public const string RulesOffConfirmation =
        "This switches off the public privacy rules: everyone can see every passage, including the one in progress, and privacy zones and the hold-back are ignored. Send confirm to go ahead.";

    // Alarms need confirm on every edit; zones when a change can make positions
    // public; the public delay when lowered and the hold-back distance when set
    // to 0, because both let more positions out.
    private static string? RequiredConfirmation(
        SettingDefinition definition,
        JsonNode? before,
        JsonNode? after
    )
    {
        switch (definition.Confirmation)
        {
            case SettingConfirmation.Always:
                return $"\"{definition.Label}\" is an alarm setting. Send confirm to change it; the change is audited.";
            case SettingConfirmation.OnRemoveOrShrink:
                Result<IReadOnlyList<PrivacyZone>> oldZones =
                    PrivacyZones.Parse(before);
                Result<IReadOnlyList<PrivacyZone>> newZones =
                    PrivacyZones.Parse(after);

                // A stored list that doesn't parse is replaced only knowingly:
                // it may hide zones nobody can read any more.
                if (
                    oldZones.IsFailure
                    || newZones.IsFailure
                    || PrivacyZones
                        .Diff(oldZones.Value, newZones.Value)
                        .NeedsConfirmation
                )
                {
                    return "Removing a zone, moving it or making its radius smaller can make positions public. Send confirm to go ahead.";
                }

                return null;
            case SettingConfirmation.OnDecrease:
                if (
                    definition.Key == SettingKeys.PublicDelayMinutes
                    && Number(after) == 0
                    && Number(before) != 0
                )
                {
                    return RulesOffConfirmation;
                }

                return Number(after) < Number(before)
                    ? $"Lowering \"{definition.Label}\" can make more positions public. Send confirm to go ahead."
                    : null;
            case SettingConfirmation.OnZero:
                return Number(after) == 0 && Number(before) != 0
                    ? $"Setting \"{definition.Label}\" to 0 turns the protection off. Send confirm to go ahead."
                    : null;
            default:
                return null;
        }
    }

    private static decimal Number(JsonNode? node)
    {
        if (node is not JsonValue)
        {
            return 0m;
        }

        JsonElement element =
            System.Text.Json.JsonSerializer.SerializeToElement(node);
        return
            element.ValueKind == System.Text.Json.JsonValueKind.Number
            && element.TryGetDecimal(out decimal number)
            ? number
            : 0m;
    }

    private static string ActionName(
        SettingDefinition definition,
        bool reset
    ) => CompletionAction(definition, reset);

    private static string CompletionAction(
        SettingDefinition definition,
        bool reset
    )
    {
        if (definition.Confirmation == SettingConfirmation.Always)
        {
            // The stronger entry (CLAUDE.md, alarm settings).
            return reset
                ? AuditActions.SettingAlarmReset
                : AuditActions.SettingAlarmUpdate;
        }

        return definition.ListShape == ListShape.Zones
            && definition.Type == SettingType.List
                ? AuditActions.SettingZoneUpdate
            : reset ? AuditActions.SettingReset
            : AuditActions.SettingUpdate;
    }

    private static AuditEntry Entry(
        SettingsEdit edit,
        DateTimeOffset now,
        string action,
        SettingDefinition definition,
        IEnumerable<string> fields
    ) =>
        new(
            now,
            edit.Actor,
            Vessels.Nasha,
            action,
            SettingDocuments.DocumentType,
            definition.Key,
            [
                definition.Key,
                .. fields.Select(Clip).Take(AuditLimits.MaxChangedFields - 1),
            ]
        );

    // Names and plain numbers only. A zone is named, never located; recipients
    // are counted and hashed, never listed.
    private static List<string> AuditDetail(
        SettingDefinition definition,
        JsonNode? before,
        JsonNode? after
    )
    {
        List<string> fields = new();
        if (definition.Confirmation == SettingConfirmation.Always)
        {
            fields.Add("confirmed");
            if (
                definition.Type
                is SettingType.Int
                    or SettingType.Duration
                    or SettingType.ClockDuration
                    or SettingType.Decimal
            )
            {
                fields.Add(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"before: {Number(before)}"
                    )
                );
                fields.Add(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"after: {Number(after)}"
                    )
                );
            }
            else if (definition.Type == SettingType.List)
            {
                fields.Add(
                    $"recipients before: {Count(before)}, hash {Hash(before)}"
                );
                fields.Add(
                    $"recipients after: {Count(after)}, hash {Hash(after)}"
                );
            }
        }
        else if (
            definition.ListShape == ListShape.Zones
            && definition.Type == SettingType.List
        )
        {
            Result<IReadOnlyList<PrivacyZone>> oldZones = PrivacyZones.Parse(
                before
            );
            Result<IReadOnlyList<PrivacyZone>> newZones = PrivacyZones.Parse(
                after
            );
            if (oldZones.IsSuccess && newZones.IsSuccess)
            {
                ZoneChanges diff = PrivacyZones.Diff(
                    oldZones.Value,
                    newZones.Value
                );
                fields.AddRange(
                    diff.Added.Select(name => "zone added: " + name)
                );
                fields.AddRange(
                    diff.Removed.Select(name => "zone removed: " + name)
                );
                fields.AddRange(
                    diff.Changed.Select(name => "zone changed: " + name)
                );
                if (diff.NeedsConfirmation)
                {
                    fields.Add("confirmed");
                }
            }
            else
            {
                fields.Add(
                    "zone list replaced: the stored list could not be read"
                );
                fields.Add("confirmed");
            }
        }
        else if (
            definition.Confirmation
            is SettingConfirmation.OnDecrease
                or SettingConfirmation.OnZero
        )
        {
            fields.Add(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"before: {Number(before)}"
                )
            );
            fields.Add(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"after: {Number(after)}"
                )
            );
            if (RequiredConfirmation(definition, before, after) is not null)
            {
                fields.Add("confirmed");
            }
        }

        return fields;
    }

    private static int Count(JsonNode? list) =>
        list is JsonArray array ? array.Count : 0;

    // A short fingerprint of the list, enough to tell that a recipient changed
    // without writing an address down.
    private static string Hash(JsonNode? list)
    {
        IEnumerable<string> items = list is JsonArray array
            ? array
                .Select(item =>
                    item?.GetValue<string>().Trim().ToLowerInvariant()
                    ?? string.Empty
                )
                .Order(StringComparer.Ordinal)
            : [];
        return Convert
            .ToHexString(
                SHA256.HashData(
                    Encoding.UTF8.GetBytes(string.Join('\n', items))
                ),
                0,
                4
            )
            .ToLowerInvariant();
    }

    private static string Clip(string text) =>
        text.Length <= AuditLimits.MaxFieldNameLength
            ? text
            : text[..AuditLimits.MaxFieldNameLength];

    private async Task AddChangeAsync(
        SettingDefinition definition,
        bool reset,
        JsonNode? before,
        JsonNode? after,
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        JsonObject entry = new()
        {
            ["key"] = definition.Key,
            ["at"] = StoredInstant.ToEpochMilliseconds(now),
            ["kind"] = reset ? "reset" : "updated",
            ["summary"] = Summary(definition, reset, before, after),
        };
        Result done = await store.UpdateAsync(
            Vessels.Nasha,
            SettingDocuments.ChangesId,
            body =>
            {
                JsonArray entries = new() { entry.DeepClone() };
                foreach (
                    JsonNode? old in (body["entries"] as JsonArray ?? []).Take(
                        MaxChanges - 1
                    )
                )
                {
                    entries.Add(old?.DeepClone());
                }

                body["entries"] = entries;
                return Result.Success();
            },
            cancellationToken
        );
        if (done.IsFailure)
        {
            throw new InvalidOperationException(
                $"Recording the change to {definition.Key} failed: {done.Error.Message}"
            );
        }
    }

    // Plain numbers and choices are shown; lists and anything else sensitive
    // say "Updated", so no coordinate, address or contact is copied into the
    // list. An alarm threshold is not a secret: before and after are what an
    // owner needs to see.
    private static string Summary(
        SettingDefinition definition,
        bool reset,
        JsonNode? before,
        JsonNode? after
    )
    {
        if (reset)
        {
            return "Reset to default";
        }

        bool isNumber =
            definition.Type
            is SettingType.Int
                or SettingType.Duration
                or SettingType.ClockDuration
                or SettingType.Decimal;
        if (
            (definition.Sensitive && !isNumber)
            || definition.Type == SettingType.List
        )
        {
            return "Updated";
        }

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{Show(before, definition)} to {Show(after, definition)}"
        );
    }

    private static string Show(JsonNode? value, SettingDefinition definition)
    {
        if (
            definition.Type == SettingType.ClockDuration
            && Number(value) is decimal minutes and >= 0
        )
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"{(int)minutes / 60:00}:{(int)minutes % 60:00}"
            );
        }

        string text = value?.ToString() ?? string.Empty;
        text = text.Length > 40 ? text[..40] + "…" : text;
        return definition.Unit is { Length: > 0 } unit
            ? $"{text} {unit}"
            : text;
    }
}

public sealed record SettingsEdit(
    string Actor,
    IReadOnlySet<Role> Roles,
    string Key,
    string? IfMatch
)
{
    public bool Confirm { get; init; }
}
