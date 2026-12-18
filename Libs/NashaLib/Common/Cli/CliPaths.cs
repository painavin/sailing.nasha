/*
 * Module Name
 *
 *      CliPaths.cs
 *
 * Abstract
 *
 *      Turns a file path typed on the command line into an absolute one: ~,
 *      $VAR and ${VAR} expanded, then made absolute against the current
 *      directory. Every verb that takes a file path calls this before touching
 *      the file.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.IO;
using System.Text.RegularExpressions;

namespace NashaLib.Common;

public static partial class CliPaths
{
    public static string Expand(string path) =>
        Expand(
            path,
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.GetEnvironmentVariable
        );

    // An unset variable is left as typed, so the "not found" message shows what
    // was looked for.
    public static string Expand(
        string path,
        string homeFolder,
        Func<string, string?> getVariable
    )
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(homeFolder);
        ArgumentNullException.ThrowIfNull(getVariable);

        string expanded = path;
        if (
            expanded == "~"
            || expanded.StartsWith("~/", StringComparison.Ordinal)
        )
        {
            expanded = homeFolder + expanded[1..];
        }

        expanded = VariablePattern()
            .Replace(expanded, match =>
                getVariable(
                    match.Groups[1].Success
                        ? match.Groups[1].Value
                        : match.Groups[2].Value
                ) ?? match.Value
            );
        return Path.GetFullPath(expanded);
    }

    [GeneratedRegex(@"\$\{(\w+)\}|\$(\w+)")]
    private static partial Regex VariablePattern();
}
