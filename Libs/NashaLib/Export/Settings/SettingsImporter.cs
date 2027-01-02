/*
 * Module Name
 *
 *      SettingsImporter.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 11
 *      docs/architecture/settings/settings.md section 11
 *
 * Abstract
 *
 *      The settings part of an import: the settings import's own dry run,
 *      whole-file refusal and "writes only the keys in the file" rule. No
 *      sensitive value is printed.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Settings;

namespace NashaLib.Export;

public sealed class SettingsImporter(SettingsTransfer transfer)
    : IArchiveImporter
{
    private const int ShownValueLength = 60;

    public string Name => ArchivePartNames.Settings;

    // Changes count as New (they would be written), unchanged as Same; a
    // setting is never "different": the file always wins, key by key.
    public async Task<Result<PartImportPlan>> PlanAsync(
        ImportContext context,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(context);

        Result<(ParsedSettingsFile File, SettingsImportPlan Plan)> read =
            await ReadPlanAsync(context, cancellationToken);
        if (read.IsFailure)
        {
            return read.Error;
        }

        SettingsImportPlan plan = read.Value.Plan;
        if (plan.Problems.Count > 0)
        {
            foreach (SettingsFileProblem problem in plan.Problems)
            {
                await context.Out.WriteLineAsync(
                    problem.Key.Length == 0
                        ? $"  problem  {problem.Reason}"
                        : $"  problem  {problem.Key}: {problem.Reason}"
                );
            }

            await WriteTotalsAsync(context, plan);
            await WriteSetByHandAsync(context, plan);
            return Error.Validation(
                $"The file was refused with {plan.Problems.Count} problem(s); nothing was written."
            );
        }

        foreach (
            PlannedEntry entry in plan.Entries.Where(entry =>
                entry.Action != ImportAction.Unchanged
            )
        )
        {
            await context.Out.WriteLineAsync(Describe(entry));
        }

        await WriteTotalsAsync(context, plan);
        await WriteSetByHandAsync(context, plan);
        List<string> notes = [];
        string? mismatch = EnvironmentMismatch(
            read.Value.File.ExportedFrom,
            context.Environment
        );
        if (mismatch is not null)
        {
            notes.Add(mismatch);
            await context.Out.WriteLineAsync($"warning  {mismatch}");
        }

        if (!context.Apply && context.OnlyPart == Name)
        {
            await context.Out.WriteLineAsync(
                "Dry run: nothing was written. Add --apply to save these changes."
                    + (
                        plan.NeedingConfirmation > 0
                            ? " Lines marked \"loosens\" lower an alarm or privacy protection; --apply saves them too."
                            : string.Empty
                    )
            );
        }

        return new PartImportPlan(
            Name,
            [new PlanCount("settings", plan.Changed, plan.Unchanged, 0)],
            [],
            notes
        );
    }

    public async Task<Result<PartImportOutcome>> ApplyAsync(
        ImportContext context,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(context);

        // Planned again so the ETags are the ones of this moment.
        Result<(ParsedSettingsFile File, SettingsImportPlan Plan)> read =
            await ReadPlanAsync(context, cancellationToken);
        if (read.IsFailure)
        {
            return read.Error;
        }

        Result<SettingsApplyOutcome> applied = await transfer.ApplyAsync(
            read.Value.Plan,
            new SettingsApplyOptions(context.Actor),
            cancellationToken
        );
        if (applied.IsFailure)
        {
            return applied.Error;
        }

        SettingsApplyOutcome outcome = applied.Value;
        await context.Out.WriteLineAsync(
            $"Applied {outcome.Written.Count} change(s)."
        );
        if (outcome.Failure is null)
        {
            return new PartImportOutcome(
                Name,
                outcome.Written.Count,
                read.Value.Plan.Unchanged,
                []
            );
        }

        // A partial write is never quiet: say what was saved and what was not.
        await context.Out.WriteLineAsync(
            $"Written: {(outcome.Written.Count == 0 ? "none" : string.Join(", ", outcome.Written))}."
        );
        await context.Out.WriteLineAsync(
            $"Not written: {string.Join(", ", outcome.NotWritten)}."
        );
        return outcome.Failure;
    }

    public async Task<PartVerifyResult> VerifyAppliedAsync(
        ImportContext context,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(context);

        Result<(ParsedSettingsFile File, SettingsImportPlan Plan)> read =
            await ReadPlanAsync(context, cancellationToken);
        if (read.IsFailure)
        {
            return new PartVerifyResult(Name, false, [read.Error.Message]);
        }

        List<string> problems =
        [
            .. read
                .Value.Plan.Entries.Where(entry =>
                    entry.Action == ImportAction.Change
                )
                .Select(entry =>
                    $"{entry.Definition.Key} differs from the file."
                ),
            .. read.Value.Plan.Problems.Select(problem =>
                $"{problem.Key}: {problem.Reason}"
            ),
        ];
        return new PartVerifyResult(Name, problems.Count == 0, problems);
    }

    private async Task<
        Result<(ParsedSettingsFile File, SettingsImportPlan Plan)>
    > ReadPlanAsync(ImportContext context, CancellationToken cancellationToken)
    {
        ParsedSettingsFile parsed;
        if (context.Archive is null)
        {
            string path = Path.GetFullPath(
                context.SettingsPath
                    ?? throw new InvalidOperationException(
                        "The settings part needs a file or an archive."
                    )
            );
            FileInfo file = new(path);
            if (!file.Exists)
            {
                return Error.NotFound("The settings file does not exist.");
            }

            if (file.Length > SettingsFile.MaxImportBytes)
            {
                return Error.Validation(
                    $"The file is larger than {SettingsFile.MaxImportBytes / 1024} KiB; it was not read."
                );
            }

            parsed = transfer.Parse(
                await File.ReadAllBytesAsync(path, cancellationToken)
            );
        }
        else
        {
            List<ArchiveSettingRow> rows = [];
            await foreach (
                ArchiveSettingRow row in context.Archive.ReadSettingsAsync(
                    cancellationToken
                )
            )
            {
                rows.Add(row);
            }

            parsed = transfer.FromRows(rows, context.Manifest.ExportedFrom);
        }

        Result<SettingsImportPlan> planned = await transfer.PlanAsync(
            parsed,
            cancellationToken
        );
        if (planned.IsFailure)
        {
            return planned.Error;
        }

        return (parsed, planned.Value);
    }

    // Null when the file is for this environment or does not say (the short
    // form); otherwise the warning shown before --apply.
    internal static string? EnvironmentMismatch(
        string? exportedFrom,
        NashaEnvironment environment
    )
    {
        string current = environment.ToString().ToLowerInvariant();
        return
            exportedFrom is null
            || string.Equals(
                exportedFrom.Trim(),
                current,
                StringComparison.OrdinalIgnoreCase
            )
            ? null
            : $"The file was exported from \"{SettingsFile.Clip(exportedFrom)}\" but this run is --env {current}.";
    }

    // Sensitive settings (recipients, zones, anything marked sensitive) show
    // the kind of change and counts, never a value.
    internal static string Describe(PlannedEntry entry)
    {
        SettingDefinition definition = entry.Definition;
        string flag = entry.NeedsConfirmation
            ? ", loosens an alarm or privacy setting"
            : string.Empty;
        return $"  change   {definition.Key}: {Show(definition, entry.Before)} -> {Show(definition, entry.After)}{flag}";
    }

    private static string Show(SettingDefinition definition, JsonNode? value)
    {
        if (definition.Sensitive)
        {
            return value is JsonArray list
                ? $"{list.Count} entries"
                : "(hidden)";
        }

        string text = value?.ToJsonString() ?? "(none)";
        return text.Length <= ShownValueLength
            ? text
            : text[..ShownValueLength] + "...";
    }

    // One block per reason: the keys, then the reason, so a long list reads.
    internal static string SetByHandLines(
        string header,
        IReadOnlyList<SettingDefinition> setByHand
    ) =>
        header
        + string.Concat(
            setByHand
                .GroupBy(setting => setting.SetByHand)
                .Select(group =>
                    $"{Environment.NewLine}  {string.Join(", ", group.Select(setting => setting.Key).Order())}"
                    + $"{Environment.NewLine}    {group.Key}"
                )
        );

    private static async Task WriteSetByHandAsync(
        ImportContext context,
        SettingsImportPlan plan
    )
    {
        if (plan.SetByHand.Count > 0)
        {
            await context.Out.WriteLineAsync(
                SetByHandLines(
                    "Set these by hand on the settings page:",
                    plan.SetByHand
                )
            );
        }
    }

    private static Task WriteTotalsAsync(
        ImportContext context,
        SettingsImportPlan plan
    ) =>
        context.Out.WriteLineAsync(
            $"Totals: {plan.Changed} changed, {plan.Unchanged} unchanged, {plan.NeedingConfirmation} loosening, {plan.Problems.Count} invalid."
        );
}
