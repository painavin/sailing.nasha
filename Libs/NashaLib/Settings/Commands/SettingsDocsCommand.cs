/*
 * Module Name
 *
 *      SettingsDocsCommand.cs
 *
 * Abstract
 *
 *      "NashaApp settings docs": writes docs/guides/settings-reference.md from
 *      the in-code catalog. --check writes nothing and fails when the committed
 *      file is stale. It reads no database, so --env makes no difference.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.CommandLine;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;

namespace NashaLib.Settings;

internal static class SettingsDocsCommands
{
    public const string Name = "docs";

    public static Command Build(NashaCli cli)
    {
        ArgumentNullException.ThrowIfNull(cli);

        Option<bool> check = new("--check")
        {
            Description =
                "Write nothing; fail if the committed file is not what the catalog produces.",
        };
        Option<FileInfo?> output = new("--output")
        {
            Description =
                $"Write here instead of {SettingsReference.RelativePath} in the repository.",
        };

        Command docs = new(
            Name,
            $"Write {SettingsReference.RelativePath} from the catalog."
        )
        {
            check,
            output,
        };
        cli.SetVerbAction<SettingsDocsCommand>(docs, (command, parse, token) =>
            command.RunAsync(
                parse.GetValue(check),
                parse.GetValue(output),
                token
            )
        );
        return docs;
    }
}

internal sealed class SettingsDocsCommand(INashaConsole console)
{
    private static readonly UTF8Encoding _utf8 = new(false);

    public async Task<Result> RunAsync(
        bool check,
        FileInfo? output,
        CancellationToken cancellationToken
    )
    {
        string? path = output?.FullName
            ?? FindDefaultPath(Environment.CurrentDirectory)
            ?? FindDefaultPath(AppContext.BaseDirectory);
        if (path is null)
        {
            return Error.NotFound(
                "Could not find the repository (a folder with global.json and docs/guides) above here; pass --output."
            );
        }

        string expected = SettingsReference.Render(
            SettingsCatalog.All,
            FixedLimits.Discover(FixedLimits.DefaultAssemblies())
        );
        string? committed = File.Exists(path)
            ? await File.ReadAllTextAsync(path, cancellationToken)
            : null;
        bool current = string.Equals(
            committed,
            expected,
            StringComparison.Ordinal
        );

        if (check)
        {
            if (current)
            {
                await console.Out.WriteLineAsync($"{path} is current.");
                return Result.Success();
            }

            return Error.Conflict(
                $"{path} is out of date. Run `NashaApp settings docs` and commit the file."
            );
        }

        if (current)
        {
            await console.Out.WriteLineAsync($"{path} is already current.");
            return Result.Success();
        }

        await File.WriteAllTextAsync(path, expected, _utf8, cancellationToken);
        await console.Out.WriteLineAsync($"Wrote {path}.");
        return Result.Success();
    }

    // Walks up to the folder that holds global.json and docs/guides, so it
    // works from any project folder.
    internal static string? FindDefaultPath(string start)
    {
        for (
            DirectoryInfo? directory = new(start);
            directory is not null;
            directory = directory.Parent
        )
        {
            if (
                File.Exists(Path.Combine(directory.FullName, "global.json"))
                && Directory.Exists(
                    Path.Combine(directory.FullName, "docs", "guides")
                )
            )
            {
                return Path.Combine(
                    directory.FullName,
                    "docs",
                    "guides",
                    "settings-reference.md"
                );
            }
        }

        return null;
    }
}
