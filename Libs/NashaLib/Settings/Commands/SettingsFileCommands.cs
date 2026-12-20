/*
 * Module Name
 *
 *      SettingsFileCommands.cs
 *
 * Reference
 *
 *      docs/architecture/settings/settings.md section 11
 *      docs/architecture/tech-stack.md section 8
 *
 * Abstract
 *
 *      "settings export" and "settings import": a dry run unless --apply, and
 *      no sensitive value printed. Prod needs the typed word and the owner
 *      sign-in, for reads too.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.CommandLine;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using NashaLib.Common;

namespace NashaLib.Settings;

internal static class SettingsFileCommands
{
    public const string ExportName = "export";

    public const string ImportName = "import";

    public static Command BuildExport(NashaCli cli)
    {
        ArgumentNullException.ThrowIfNull(cli);

        Option<string?> file = new("--file")
        {
            Description =
                "Where to write it. Default: <repo>/.nasha-data/settings/settings-<env>.json. The default folder is git-ignored.",
        };
        Option<bool> template = new("--template")
        {
            Description =
                "Write the catalog defaults instead of the current values.",
        };

        Command export = new(
            ExportName,
            "Write every setting that can be changed to one JSON file (it holds personal data)."
        )
        {
            file,
            template,
        };

        // writes: true makes the production guard run the owner sign-in check;
        // an export of real values is a sensitive read.
        cli.SetVerbAction<SettingsExportCommand>(
            export,
            (command, parse, token) =>
                command.RunAsync(
                    parse.GetValue(file),
                    parse.GetValue(template),
                    token
                ),
            writes: _ => true
        );
        return export;
    }

    public static Command BuildImport(NashaCli cli)
    {
        ArgumentNullException.ThrowIfNull(cli);

        Option<string> file = new("--file")
        {
            Description = "The file to read, as written by settings export.",
            Required = true,
        };
        Option<bool> apply = new("--apply")
        {
            Description =
                "Save the changes. Without it nothing is written: it prints the diff.",
        };

        Command import = new(
            ImportName,
            "Read a settings file and apply it (dry run unless --apply)."
        )
        {
            file,
            apply,
        };
        cli.SetVerbAction<SettingsImportCommand>(
            import,
            (command, parse, token) =>
                command.RunAsync(
                    new SettingsImportRequest(parse.GetValue(file)!)
                    {
                        Apply = parse.GetValue(apply),
                    },
                    token
                ),
            writes: _ => true
        );
        return import;
    }
}

internal sealed class SettingsImportRequest(string path)
{
    public string Path { get; } = path;

    public bool Apply { get; init; }
}

// The default export location: the git-ignored private folder.
internal static class SettingsFilePaths
{
    // Null when no repository is found above the working folder or the app's
    // folder.
    public static string? DefaultExportPath(NashaEnvironment environment) =>
        NashaDataFolder.FindRepositoryRoot() is { } root
            ? Path.Combine(
                root,
                NashaDataFolder.Name,
                NashaDataFolder.SettingsFolderName,
                $"settings-{environment.ToString().ToLowerInvariant()}.json"
            )
            : null;
}

internal sealed class SettingsExportCommand(
    SettingsTransfer transfer,
    INashaConsole console,
    IOptions<NashaOptions> nasha
)
{
    private static readonly UTF8Encoding _utf8 = new(false);

    public async Task<Result> RunAsync(
        string? path,
        bool template,
        CancellationToken cancellationToken
    )
    {
        string? chosen = path
            ?? SettingsFilePaths.DefaultExportPath(nasha.Value.Environment);
        if (chosen is null)
        {
            return Error.Validation(
                "Can't find the repository to place the default file in; pass --file."
            );
        }

        string target = CliPaths.Expand(chosen);
        Result<SettingsExport> exported = await transfer.ExportAsync(
            template,
            nasha.Value.Environment.ToString().ToLowerInvariant(),
            cancellationToken
        );
        if (exported.IsFailure)
        {
            return exported.Error;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        FileStreamOptions streamOptions = new()
        {
            Mode = FileMode.Create,
            Access = FileAccess.Write,
            Share = FileShare.None,
        };
        if (!OperatingSystem.IsWindows())
        {
            // Owner-only from the first byte for a new file; an existing one is
            // tightened below.
            streamOptions.UnixCreateMode =
                UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        await using (FileStream stream = new(target, streamOptions))
        {
            await stream.WriteAsync(
                _utf8.GetBytes(exported.Value.Text),
                cancellationToken
            );
        }

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(
                target,
                UnixFileMode.UserRead | UnixFileMode.UserWrite
            );
        }

        await console.Out.WriteLineAsync(
            $"Wrote {target}: {exported.Value.Exported} settings ({(template ? "catalog defaults" : "current values")})."
        );
        await console.Out.WriteLineAsync(
            $"Skipped {exported.Value.Skipped} rows that cannot be set here (facts, actions, links, coming soon, read-only)."
        );
        await console.Out.WriteLineAsync(
            "The file holds personal data (locations, emails): keep it in .nasha-data/ (git-ignored) or outside the repository."
        );
        return Result.Success();
    }
}

internal sealed class SettingsImportCommand(
    SettingsTransfer transfer,
    INashaConsole console,
    IOptions<NashaOptions> nasha,
    IOptions<ProductionGuardOptions> guard
)
{
    private const int ShownValueLength = 60;

    public async Task<Result> RunAsync(
        SettingsImportRequest request,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        string path = CliPaths.Expand(request.Path);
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

        ParsedSettingsFile parsed = transfer.Parse(
            await File.ReadAllBytesAsync(path, cancellationToken)
        );
        Result<SettingsImportPlan> planned = await transfer.PlanAsync(
            parsed,
            cancellationToken
        );
        if (planned.IsFailure)
        {
            return planned.Error;
        }

        SettingsImportPlan plan = planned.Value;
        if (plan.Problems.Count > 0)
        {
            foreach (SettingsFileProblem problem in plan.Problems)
            {
                await console.Out.WriteLineAsync(
                    problem.Key.Length == 0
                        ? $"  problem  {problem.Reason}"
                        : $"  problem  {problem.Key}: {problem.Reason}"
                );
            }

            await WriteTotalsAsync(plan);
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
            await console.Out.WriteLineAsync(Describe(entry));
        }

        await WriteTotalsAsync(plan);
        string? mismatch = EnvironmentMismatch(
            parsed.ExportedFrom,
            nasha.Value.Environment
        );
        if (mismatch is not null)
        {
            await console.Out.WriteLineAsync($"warning  {mismatch}");
        }

        if (!request.Apply)
        {
            await console.Out.WriteLineAsync(
                "Dry run: nothing was written. Add --apply to save these changes."
                    + (
                        plan.NeedingConfirmation > 0
                            ? " Lines marked \"loosens\" lower an alarm or privacy protection; --apply saves them too."
                            : string.Empty
                    )
            );
            return Result.Success();
        }

        Result<SettingsApplyOutcome> applied = await transfer.ApplyAsync(
            plan,
            new SettingsApplyOptions(
                SettingsCommands.ActorFor(nasha.Value, guard.Value)
            ),
            cancellationToken
        );
        if (applied.IsFailure)
        {
            return applied.Error;
        }

        SettingsApplyOutcome outcome = applied.Value;
        await console.Out.WriteLineAsync(
            $"Applied {outcome.Written.Count} change(s)."
        );
        if (outcome.Failure is null)
        {
            return Result.Success();
        }

        // A partial write is never quiet: say what was saved and what was not.
        await console.Out.WriteLineAsync(
            $"Written: {(outcome.Written.Count == 0 ? "none" : string.Join(", ", outcome.Written))}."
        );
        await console.Out.WriteLineAsync(
            $"Not written: {string.Join(", ", outcome.NotWritten)}."
        );
        return outcome.Failure;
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

    private Task WriteTotalsAsync(SettingsImportPlan plan) =>
        console.Out.WriteLineAsync(
            $"Totals: {plan.Changed} changed, {plan.Unchanged} unchanged, {plan.NeedingConfirmation} loosening, {plan.Problems.Count} invalid."
        );
}
