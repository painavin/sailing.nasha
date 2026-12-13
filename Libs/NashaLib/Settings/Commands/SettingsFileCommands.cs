/*
 * Module Name
 *
 *      SettingsFileCommands.cs
 *
 * Abstract
 *
 *      "settings export" and "settings import" (decision #101): a dry run unless --apply, no sensitive value printed, and no file
 *      read or written inside the repository except in its .nasha-data/ folder (git-ignored). Prod needs the typed word and the owner sign-in, for reads too.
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

        Option<string?> file = new("--file") { Description = "Where to write it. Default: <repo>/.nasha-data/settings-<env>.json. Nowhere else inside the repository." };
        Option<bool> template = new("--template") { Description = "Write the catalog defaults instead of the current values." };

        Command export = new(ExportName, "Write every setting that can be changed to one JSON file (it holds personal data).") { file, template };

        // writes: true makes the production guard run the owner sign-in check; an export of real values is a sensitive read (decision #101).
        cli.SetVerbAction<SettingsExportCommand>(export, (command, parse, token) => command.RunAsync(parse.GetValue(file), parse.GetValue(template), token), writes: _ => true);
        return export;
    }

    public static Command BuildImport(NashaCli cli)
    {
        ArgumentNullException.ThrowIfNull(cli);

        Option<string> file = new("--file") { Description = "The file to read, as written by settings export. Never inside the repository, except .nasha-data/.", Required = true };
        Option<bool> apply = new("--apply") { Description = "Save the changes. Without it nothing is written: it prints the diff." };
        Option<bool> confirm = new("--confirm") { Description = "Confirm the changes that need it (alarm settings, lowering the public delay, removing or shrinking a privacy zone, --replace, a file exported from another environment)." };
        Option<bool> replace = new("--replace") { Description = "Reset every setting that is not in the file to its default (needs --confirm). Alarm and privacy settings are never reset by being left out." };

        Command import = new(ImportName, "Read a settings file and apply it (dry run unless --apply).") { file, apply, confirm, replace };
        cli.SetVerbAction<SettingsImportCommand>(
            import,
            (command, parse, token) => command.RunAsync(new SettingsImportRequest(parse.GetValue(file)!) { Apply = parse.GetValue(apply), Confirm = parse.GetValue(confirm), Replace = parse.GetValue(replace) }, token),
            writes: _ => true);
        return import;
    }
}

internal sealed class SettingsImportRequest(string path)
{
    public string Path { get; } = path;

    public bool Apply { get; init; }

    public bool Confirm { get; init; }

    public bool Replace { get; init; }
}

// The path rules shared by both verbs: personal data stays out of the working tree.
internal static class SettingsFilePaths
{
    // Null when no repository is found above the working folder or the app's folder.
    public static string? DefaultExportPath(NashaEnvironment environment) =>
        NashaDataFolder.FindRepositoryRoot() is { } root
            ? Path.Combine(root, NashaDataFolder.Name, $"settings-{environment.ToString().ToLowerInvariant()}.json")
            : null;

    // True when the path, after following every link in it (a linked folder, a linked or dangling file), lies under the repository,
    // except under <repo root>/.nasha-data/ (git-ignored, decision #121); a path that cannot be resolved counts as inside, so it fails closed.
    public static bool IsInRepository(string path)
    {
        string full = Path.GetFullPath(path);
        try
        {
            // The unnormalised path goes to RealPath: a ".." after a link means the link target's parent, not the link's.
            string absolute = Path.IsPathRooted(path) ? path : Path.Combine(Directory.GetCurrentDirectory(), path);
            string real = RealPath(absolute, 0);
            return (InsideRepository(full) || InsideRepository(real)) && !IsInDataFolder(full, real);
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    private const int MaxLinkDepth = 40;

    private static string RealPath(string full, int depth)
    {
        if (depth > MaxLinkDepth)
        {
            throw new IOException("Too many links.");
        }

        string root = Path.GetPathRoot(full)!;
        string current = root;
        foreach (string part in full[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == ".")
            {
                continue;
            }

            if (part == "..")
            {
                current = Path.GetDirectoryName(current) ?? root;
                continue;
            }

            current = Path.Combine(current, part);
            FileInfo info = new(current);
            if (info.LinkTarget is not null)
            {
                current = RealPath(info.ResolveLinkTarget(true)?.FullName ?? throw new IOException("A link could not be followed."), depth + 1);
            }
        }

        return current;
    }

    public const string InRepositoryMessage = "That path is inside the repository. A settings file holds personal data: keep it in .nasha-data/ at the repository root, or outside the repository.";

    private static bool InsideRepository(string full) => RepositoryRootOf(full) is not null;

    private static string? RepositoryRootOf(string full)
    {
        for (DirectoryInfo? directory = new FileInfo(full).Directory; directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "global.json")) && (Directory.Exists(Path.Combine(directory.FullName, ".git")) || File.Exists(Path.Combine(directory.FullName, ".git"))))
            {
                return directory.FullName;
            }
        }

        return null;
    }

    // The one allowed spot: the typed path and its real path are both under that repository's .nasha-data/, which is not itself a link.
    // A sibling like .nasha-data-x, a link out or in, or a ".." climb is judged as before; a case difference fails closed.
    private static bool IsInDataFolder(string full, string real)
    {
        string? root = RepositoryRootOf(full);
        if (root is null)
        {
            return false;
        }

        string realRoot = RealPath(root, 0);
        string dataFolder = Path.Combine(root, NashaDataFolder.Name);
        string realDataFolder = Path.Combine(realRoot, NashaDataFolder.Name);
        return RepositoryRootOf(real) == realRoot
            && IsUnder(full, dataFolder)
            && IsUnder(real, realDataFolder)
            && RealPath(dataFolder, 0) == realDataFolder;
    }

    private static bool IsUnder(string path, string folder) =>
        path.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.Ordinal);
}

internal sealed class SettingsExportCommand(
    SettingsTransfer transfer,
    INashaConsole console,
    IOptions<NashaOptions> nasha)
{
    private static readonly UTF8Encoding _utf8 = new(false);

    public async Task<Result> RunAsync(string? path, bool template, CancellationToken cancellationToken)
    {
        string? chosen = path ?? SettingsFilePaths.DefaultExportPath(nasha.Value.Environment);
        if (chosen is null)
        {
            return Error.Validation("Can't find the repository to place the default file in; pass --file.");
        }

        string target = CliPaths.Expand(chosen);
        if (SettingsFilePaths.IsInRepository(target))
        {
            return Error.Validation(SettingsFilePaths.InRepositoryMessage);
        }

        Result<SettingsExport> exported = await transfer.ExportAsync(template, nasha.Value.Environment.ToString().ToLowerInvariant(), cancellationToken);
        if (exported.IsFailure)
        {
            return exported.Error;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        FileStreamOptions streamOptions = new() { Mode = FileMode.Create, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows())
        {
            // Owner-only from the first byte for a new file; an existing one is tightened below.
            streamOptions.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        await using (FileStream stream = new(target, streamOptions))
        {
            await stream.WriteAsync(_utf8.GetBytes(exported.Value.Text), cancellationToken);
        }

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(target, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        await console.Out.WriteLineAsync($"Wrote {target}: {exported.Value.Exported} settings ({(template ? "catalog defaults" : "current values")}).");
        await console.Out.WriteLineAsync($"Skipped {exported.Value.Skipped} rows that cannot be set here (facts, actions, links, coming soon, read-only).");
        await console.Out.WriteLineAsync("The file holds personal data (locations, emails): keep it in .nasha-data/ or outside the repository.");
        return Result.Success();
    }
}

internal sealed class SettingsImportCommand(
    SettingsTransfer transfer,
    INashaConsole console,
    IOptions<NashaOptions> nasha,
    IOptions<ProductionGuardOptions> guard)
{
    private const int ShownValueLength = 60;

    public async Task<Result> RunAsync(SettingsImportRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        string path = CliPaths.Expand(request.Path);
        if (SettingsFilePaths.IsInRepository(path))
        {
            return Error.Validation(SettingsFilePaths.InRepositoryMessage);
        }

        FileInfo file = new(path);
        if (!file.Exists)
        {
            return Error.NotFound("The settings file does not exist.");
        }

        if (file.Length > SettingsFile.MaxImportBytes)
        {
            return Error.Validation($"The file is larger than {SettingsFile.MaxImportBytes / 1024} KiB; it was not read.");
        }

        ParsedSettingsFile parsed = transfer.Parse(await File.ReadAllBytesAsync(path, cancellationToken));
        Result<SettingsImportPlan> planned = await transfer.PlanAsync(parsed, request.Replace, cancellationToken);
        if (planned.IsFailure)
        {
            return planned.Error;
        }

        SettingsImportPlan plan = planned.Value;
        if (plan.Problems.Count > 0)
        {
            foreach (SettingsFileProblem problem in plan.Problems)
            {
                await console.Out.WriteLineAsync(problem.Key.Length == 0 ? $"  problem  {problem.Reason}" : $"  problem  {problem.Key}: {problem.Reason}");
            }

            await WriteTotalsAsync(plan);
            return Error.Validation($"The file was refused with {plan.Problems.Count} problem(s); nothing was written.");
        }

        foreach (PlannedEntry entry in plan.Entries.Where(entry => entry.Action != ImportAction.Unchanged))
        {
            await console.Out.WriteLineAsync(Describe(entry));
        }

        await WriteTotalsAsync(plan);
        if (plan.Replace && plan.Kept > 0)
        {
            await console.Out.WriteLineAsync($"--replace keeps the {plan.Kept} alarm and privacy settings listed as \"kept\": leaving one out never resets it; only naming it in the file changes it.");
        }

        string? mismatch = EnvironmentMismatch(parsed.ExportedFrom, nasha.Value.Environment);
        if (mismatch is not null)
        {
            await console.Out.WriteLineAsync($"warning  {mismatch}");
        }

        if (!request.Apply)
        {
            await console.Out.WriteLineAsync("Dry run: nothing was written. Add --apply to save these changes."
                + (plan.Replace ? " --replace also needs --confirm." : string.Empty)
                + (plan.NeedingConfirmation > 0 ? " Changes marked \"confirmation needed\" also need --confirm." : string.Empty)
                + (mismatch is not null ? " This file needs --confirm because of the environment warning." : string.Empty));
            return Result.Success();
        }

        if (mismatch is not null && !request.Confirm)
        {
            return Error.Validation("confirm", $"{mismatch} --apply is refused unless --confirm is given; nothing was written.");
        }

        Result<SettingsApplyOutcome> applied = await transfer.ApplyAsync(plan, new SettingsApplyOptions(SettingsCommands.ActorFor(nasha.Value, guard.Value)) { Confirm = request.Confirm }, cancellationToken);
        if (applied.IsFailure)
        {
            return applied.Error;
        }

        SettingsApplyOutcome outcome = applied.Value;
        await console.Out.WriteLineAsync($"Applied {outcome.Written.Count} change(s).");
        if (outcome.Failure is null)
        {
            return Result.Success();
        }

        // A partial write is never quiet: say what was saved and what was not.
        await console.Out.WriteLineAsync($"Written: {(outcome.Written.Count == 0 ? "none" : string.Join(", ", outcome.Written))}.");
        await console.Out.WriteLineAsync($"Not written: {string.Join(", ", outcome.NotWritten)}.");
        return outcome.Failure;
    }

    // Null when the file is for this environment or does not say (the short form); otherwise the warning that --apply needs --confirm.
    internal static string? EnvironmentMismatch(string? exportedFrom, NashaEnvironment environment)
    {
        string current = environment.ToString().ToLowerInvariant();
        return exportedFrom is null || string.Equals(exportedFrom.Trim(), current, StringComparison.OrdinalIgnoreCase)
            ? null
            : $"The file was exported from \"{SettingsFile.Clip(exportedFrom)}\" but this run is --env {current}.";
    }

    // Sensitive settings (recipients, zones, anything marked sensitive) show the kind of change and counts, never a value.
    internal static string Describe(PlannedEntry entry)
    {
        SettingDefinition definition = entry.Definition;
        string flag = entry.NeedsConfirmation ? ", confirmation needed" : string.Empty;
        return entry.Action switch
        {
            ImportAction.Kept => $"  kept     {definition.Key}: alarm or privacy setting, --replace never resets it",
            ImportAction.Reset => $"  reset    {definition.Key}: {Show(definition, entry.Before)} -> default{flag}",
            _ => $"  change   {definition.Key}: {Show(definition, entry.Before)} -> {Show(definition, entry.After)}{flag}",
        };
    }

    private static string Show(SettingDefinition definition, JsonNode? value)
    {
        if (definition.Sensitive)
        {
            return value is JsonArray list ? $"{list.Count} entries" : "(hidden)";
        }

        string text = value?.ToJsonString() ?? "(none)";
        return text.Length <= ShownValueLength ? text : text[..ShownValueLength] + "...";
    }

    private Task WriteTotalsAsync(SettingsImportPlan plan) =>
        console.Out.WriteLineAsync($"Totals: {plan.Changed} changed, {plan.Unchanged} unchanged, {plan.Kept} kept, {plan.NeedingConfirmation} needing confirmation, {plan.Problems.Count} invalid.");
}
