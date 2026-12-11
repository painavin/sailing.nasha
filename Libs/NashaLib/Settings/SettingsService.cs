/*
 * Module Name
 *
 *      SettingsService.cs
 *
 *      Reads, saves and resets owner settings (decision #88): catalog validation, then the options validators, a
 *      per-setting ETag check, an audit entry, and the recent-changes list. One setting at a time.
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
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

using NashaLib.Common;


namespace NashaLib.Settings;

public sealed record SettingState(SettingDefinition Definition, JsonNode? Value, bool IsDefault, string ETag);

public sealed record SettingChange(string Key, string Label, DateTimeOffset At, string Kind, string Summary);

// Lists the choices of a setting at run time (for example the dated basemap files); one per SettingDefinition.ChoiceSource.
public interface ISettingChoiceSource
{
    string Name { get; }

    Task<IReadOnlyList<string>> ListAsync(CancellationToken cancellationToken);
}

public sealed class SettingsService(
    ISettingsStore store,
    ISettingsReader reader,
    IAuditLog auditLog,
    IEnumerable<ISettingsOptionsCheck> optionsChecks,
    IEnumerable<ISettingChoiceSource> choiceSources,
    TimeProvider timeProvider)
{
    public const int MaxChanges = 20;

    private const string ValuesProperty = "values";

    public async Task<Result<IReadOnlyList<SettingState>>> ListAsync(IReadOnlySet<Role> roles, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(roles);

        var snapshot = await reader.RefreshAsync(cancellationToken);
        return Result.Success<IReadOnlyList<SettingState>>(
            SettingsCatalog.All.Where(definition => RoleRules.Satisfies(roles, definition.ReadRole)).Select(definition => StateOf(definition, snapshot)).ToList());
    }

    public async Task<Result<SettingState>> GetAsync(IReadOnlySet<Role> roles, string key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(roles);

        var found = Find(key, roles, edit: false);
        return found.IsFailure ? found.Error : StateOf(found.Value, await reader.RefreshAsync(cancellationToken));
    }

    // The choices a Choice setting allows right now, including the run-time ones.
    public async Task<IReadOnlyList<string>> ChoicesAsync(SettingDefinition definition, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(definition);

        var choices = new List<string>(definition.Choices ?? []);
        if (definition.ChoiceSource is { } name)
        {
            var source = choiceSources.FirstOrDefault(candidate => candidate.Name == name)
                ?? throw new InvalidOperationException($"No choice source '{name}' is registered for {definition.Key}.");
            choices.AddRange((await source.ListAsync(cancellationToken)).Where(choice => !choices.Contains(choice, StringComparer.Ordinal)));
        }

        return choices;
    }

    public Task<Result<SettingState>> SaveAsync(SettingsEdit edit, JsonNode? value, CancellationToken cancellationToken) =>
        ChangeAsync(edit, value, reset: false, cancellationToken);

    // Reset to default: removes the stored value, so the catalog default applies again.
    public Task<Result<SettingState>> ResetAsync(SettingsEdit edit, CancellationToken cancellationToken) =>
        ChangeAsync(edit, null, reset: true, cancellationToken);

    public async Task<Result<IReadOnlyList<SettingChange>>> ChangesAsync(IReadOnlySet<Role> roles, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(roles);

        var read = await store.ReadAsync(Vessels.Nasha, SettingDocuments.ChangesId, cancellationToken);
        if (read.IsFailure)
        {
            return read.Error;
        }

        var changes = new List<SettingChange>();
        if (read.Value?["entries"] is JsonArray entries)
        {
            foreach (var entry in entries.OfType<JsonObject>())
            {
                var key = entry["key"]?.GetValue<string>() ?? string.Empty;

                // Only what the caller could read; a key this build doesn't know is skipped.
                if (SettingsCatalog.TryGet(key, out var definition) && RoleRules.Satisfies(roles, definition.ReadRole))
                {
                    changes.Add(new SettingChange(
                        key,
                        definition.Label,
                        StoredInstant.FromEpochMilliseconds(entry["at"]?.GetValue<long>() ?? 0),
                        entry["kind"]?.GetValue<string>() ?? "updated",
                        entry["summary"]?.GetValue<string>() ?? string.Empty));
                }
            }
        }

        return Result.Success<IReadOnlyList<SettingChange>>(changes);
    }

    private static SettingState StateOf(SettingDefinition definition, SettingsSnapshot snapshot) =>
        definition.Kind != SettingKind.Value
            ? new SettingState(definition, definition.Default?.DeepClone(), true, SettingsCodec.DefaultETag)
            : snapshot.Stored.TryGetValue(definition.Key, out var stored)
                ? new SettingState(definition, stored?.DeepClone(), false, SettingsCodec.ETagOf(stored))
                : new SettingState(definition, definition.Default?.DeepClone(), true, SettingsCodec.DefaultETag);

    // 404 when it isn't a setting; 403 when the role is too low. The catalog is public knowledge to the owner only.
    private static Result<SettingDefinition> Find(string key, IReadOnlySet<Role> roles, bool edit)
    {
        if (!SettingsCatalog.TryGet(key, out var definition))
        {
            return Error.NotFound("There is no such setting.");
        }

        var required = edit ? definition.EditRole : definition.ReadRole;
        return RoleRules.Satisfies(roles, required) ? definition : Error.Forbidden($"This needs the {required} role.");
    }

    private async Task<Result<SettingState>> ChangeAsync(SettingsEdit edit, JsonNode? proposed, bool reset, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(edit);

        var found = Find(edit.Key, edit.Roles, edit: true);
        if (found.IsFailure)
        {
            return found.Error;
        }

        var definition = found.Value;
        var editable = CheckEditable(definition);
        if (editable is not null)
        {
            return editable;
        }

        if (string.IsNullOrWhiteSpace(edit.IfMatch) || edit.IfMatch.Trim() == "*")
        {
            return Error.Validation("If-Match", "Send the etag you read in an If-Match header.");
        }

        JsonNode? normalised = null;
        if (!reset)
        {
            var validated = await ValidateValueAsync(definition, proposed, cancellationToken);
            if (validated.IsFailure)
            {
                return validated.Error;
            }

            normalised = validated.Value;
        }

        var now = timeProvider.GetUtcNow();
        var noChange = false;
        JsonNode? before = null;
        JsonNode? after = null;
        var area = SettingDocuments.IdOf(definition.Area);
        var written = await store.UpdateAsync(Vessels.Nasha, area, body =>
        {
            noChange = false;
            var values = body[ValuesProperty] as JsonObject ?? new JsonObject();
            before = values.TryGetPropertyValue(definition.Key, out var current) && current is not null ? SettingsCodec.Decode(definition, current) : null;
            var currentETag = SettingsCodec.ETagOf(before);
            if (!SettingsCodec.SameETag(edit.IfMatch, currentETag))
            {
                return Error.Conflict("Someone else changed this since you read it.") with { Details = new SettingState(definition, before?.DeepClone() ?? definition.Default?.DeepClone(), before is null, currentETag) };
            }

            var effectiveBefore = before ?? definition.Default;
            var effectiveAfter = reset ? definition.Default : normalised;
            var confirmation = RequiredConfirmation(definition, effectiveBefore, effectiveAfter);
            if (confirmation is not null && !edit.Confirm)
            {
                return Error.Validation("confirm", confirmation);
            }

            if (SettingsCodec.SameValue(effectiveBefore, effectiveAfter) && (reset ? before is null : before is not null))
            {
                noChange = true;
                after = before;
                return Result.Success();
            }

            if (reset)
            {
                values.Remove(definition.Key);
                after = null;
            }
            else
            {
                values[definition.Key] = SettingsCodec.Encode(definition, normalised);
                after = normalised;
            }

            body[ValuesProperty] = values;
            body["updatedAt"] = StoredInstant.ToEpochMilliseconds(now);
            return Result.Success();
        }, cancellationToken);

        if (written.IsFailure)
        {
            return written.Error;
        }

        var state = after is null
            ? new SettingState(definition, definition.Default?.DeepClone(), true, SettingsCodec.DefaultETag)
            : new SettingState(definition, after.DeepClone(), false, SettingsCodec.ETagOf(after));
        if (noChange)
        {
            return state;
        }

        // Audit before the change list and the cache: an edit that can't be audited must not look successful (X4).
        await auditLog.AppendAsync(AuditFor(edit, definition, reset, before ?? definition.Default, after ?? definition.Default, now), cancellationToken);
        await AddChangeAsync(definition, reset, before, after, now, cancellationToken);
        await reader.RefreshAsync(cancellationToken);
        return state;
    }

    // Everything a save checks except the ETag and the confirmation, so a CLI dry run can say what would happen.
    public async Task<Result<JsonNode?>> ValidateAsync(IReadOnlySet<Role> roles, string key, JsonNode? proposed, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(roles);

        var found = Find(key, roles, edit: true);
        if (found.IsFailure)
        {
            return found.Error;
        }

        var editable = CheckEditable(found.Value);
        return editable is not null ? editable : await ValidateValueAsync(found.Value, proposed, cancellationToken);
    }

    private static Error? CheckEditable(SettingDefinition definition)
    {
        if (definition.ReadOnly)
        {
            return Error.Validation($"\"{definition.Label}\" is read-only here. {definition.Help}");
        }

        if (definition.Kind != SettingKind.Value)
        {
            return Error.Validation($"\"{definition.Label}\" is shown for information and can't be changed.");
        }

        return definition.Wired ? null : Error.Validation($"\"{definition.Label}\" is coming soon; nothing reads it yet.");
    }

    private async Task<Result<JsonNode?>> ValidateValueAsync(SettingDefinition definition, JsonNode? proposed, CancellationToken cancellationToken)
    {
        if (definition.ChoiceSource is { } name && !choiceSources.Any(candidate => candidate.Name == name))
        {
            return Error.Validation($"The choices for \"{definition.Label}\" can only be listed by the site; use the settings page.");
        }

        var validated = SettingValidator.Validate(definition, proposed, definition.ChoiceSource is null ? null : await ChoicesAsync(definition, cancellationToken));
        if (validated.IsFailure)
        {
            return validated;
        }

        var optionsFailure = CheckOptions(definition, validated.Value, await reader.RefreshAsync(cancellationToken));
        return optionsFailure is not null ? optionsFailure : validated;
    }

    private Error? CheckOptions(SettingDefinition definition, JsonNode? normalised, SettingsSnapshot snapshot)
    {
        var check = optionsChecks.FirstOrDefault(candidate => definition.Key.StartsWith(candidate.SectionName + ":", StringComparison.Ordinal));
        if (check is null)
        {
            return null;
        }

        var candidateValues = new Dictionary<string, JsonNode?>(snapshot.Stored, StringComparer.Ordinal) { [definition.Key] = normalised };
        var checked_ = check.Check(candidateValues);
        return checked_.IsFailure ? Error.Validation("value", checked_.Error.Message) : null;
    }

    // Alarms need confirm on every edit; zones only when a change can make positions public (S4).
    private static string? RequiredConfirmation(SettingDefinition definition, JsonNode? before, JsonNode? after)
    {
        switch (definition.Confirmation)
        {
            case SettingConfirmation.Always:
                return $"\"{definition.Label}\" is an alarm setting. Send confirm to change it; the change is audited.";
            case SettingConfirmation.OnRemoveOrShrink:
                var oldZones = PrivacyZones.Parse(before);
                var newZones = PrivacyZones.Parse(after);
                if (oldZones.IsFailure || newZones.IsFailure)
                {
                    return null;
                }

                return PrivacyZones.Diff(oldZones.Value, newZones.Value).NeedsConfirmation
                    ? "Removing a zone, moving it or making its radius smaller can make positions public. Send confirm to go ahead."
                    : null;
            default:
                return null;
        }
    }

    private static AuditEntry AuditFor(SettingsEdit edit, SettingDefinition definition, bool reset, JsonNode? before, JsonNode? after, DateTimeOffset now)
    {
        var fields = new List<string> { definition.Key };
        var action = reset ? AuditActions.SettingReset : AuditActions.SettingUpdate;
        if (definition.Confirmation == SettingConfirmation.Always)
        {
            // The stronger entry: it says the edit was confirmed (CLAUDE.md, alarm settings).
            action = reset ? AuditActions.SettingAlarmReset : AuditActions.SettingAlarmUpdate;
            fields.Add("confirmed");
        }
        else if (definition.ListShape == ListShape.Zones && definition.Type == SettingType.List)
        {
            action = AuditActions.SettingZoneUpdate;
            var oldZones = PrivacyZones.Parse(before);
            var newZones = PrivacyZones.Parse(after);
            if (oldZones.IsSuccess && newZones.IsSuccess)
            {
                var diff = PrivacyZones.Diff(oldZones.Value, newZones.Value);
                fields.AddRange(diff.Added.Select(name => Clip("zone added: " + name)));
                fields.AddRange(diff.Removed.Select(name => Clip("zone removed: " + name)));
                fields.AddRange(diff.Changed.Select(name => Clip("zone changed: " + name)));
                if (diff.NeedsConfirmation)
                {
                    fields.Add("confirmed");
                }
            }
        }

        return new AuditEntry(now, edit.Actor, Vessels.Nasha, action, SettingDocuments.DocumentType, definition.Key, [.. fields.Take(AuditLimits.MaxChangedFields)]);
    }

    private static string Clip(string text) => text.Length <= AuditLimits.MaxFieldNameLength ? text : text[..AuditLimits.MaxFieldNameLength];

    private async Task AddChangeAsync(SettingDefinition definition, bool reset, JsonNode? before, JsonNode? after, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var entry = new JsonObject
        {
            ["key"] = definition.Key,
            ["at"] = StoredInstant.ToEpochMilliseconds(now),
            ["kind"] = reset ? "reset" : "updated",
            ["summary"] = Summary(definition, reset, before, after),
        };
        var done = await store.UpdateAsync(Vessels.Nasha, SettingDocuments.ChangesId, body =>
        {
            var entries = new JsonArray { entry.DeepClone() };
            foreach (var old in (body["entries"] as JsonArray ?? []).Take(MaxChanges - 1))
            {
                entries.Add(old?.DeepClone());
            }

            body["entries"] = entries;
            return Result.Success();
        }, cancellationToken);
        if (done.IsFailure)
        {
            throw new InvalidOperationException($"Recording the change to {definition.Key} failed: {done.Error.Message}");
        }
    }

    // Plain values only; a list or anything sensitive says "Updated", so no coordinate or recipient is copied.
    private static string Summary(SettingDefinition definition, bool reset, JsonNode? before, JsonNode? after)
    {
        if (reset)
        {
            return "Reset to default";
        }

        if (definition.Sensitive || definition.Type == SettingType.List)
        {
            return "Updated";
        }

        return string.Create(CultureInfo.InvariantCulture, $"{Show(before, definition)} to {Show(after, definition)}");
    }

    private static string Show(JsonNode? value, SettingDefinition definition)
    {
        var text = value?.ToString() ?? string.Empty;
        text = text.Length > 40 ? text[..40] + "…" : text;
        return definition.Unit is { Length: > 0 } unit ? $"{text} {unit}" : text;
    }
}

public sealed record SettingsEdit(string Actor, IReadOnlySet<Role> Roles, string Key, string? IfMatch)
{
    public bool Confirm { get; init; }
}
