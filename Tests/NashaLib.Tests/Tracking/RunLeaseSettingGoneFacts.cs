/*
 * Module Name
 *
 *      RunLeaseSettingGoneFacts.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-processing.md section 3.2
 *
 * Abstract
 *
 *      The run lock's lease is a 60 second constant renewed by its holder,
 *      so the minutes setting and the wording of the long lease are gone
 *      from the code and the docs (the review reports and the item lists
 *      keep their history).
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
using Xunit;

namespace NashaLib.Tests;

public sealed class RunLeaseSettingGoneFacts
{
    private static readonly string[] _gone =
    [
        "RunLeaseMinutes",
        "MinRunLeaseMinutes",
        "12-minute",
        "12 minute",
        "run lease is longer",
        "lease must be longer",
        "lease is set longer",
    ];

    private static readonly string[] _history =
    [
        "full-review-report.md",
        "change-review-report.md",
        "open-items.md",
        "closed-items.md",
        "RunLeaseSettingGoneFacts.cs",
    ];

    private static string RepoRoot()
    {
        for (
            DirectoryInfo? directory = new(AppContext.BaseDirectory);
            directory is not null;
            directory = directory.Parent
        )
        {
            if (
                File.Exists(Path.Combine(directory.FullName, "global.json"))
                && Directory.Exists(Path.Combine(directory.FullName, "docs"))
            )
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("The repository root is missing.");
    }

    [Fact]
    public void NoCodeOrDocMentionsTheRemovedLeaseSetting()
    {
        string root = RepoRoot();
        string[] folders = ["Libs", "Apps", "Webs", "Tests", "docs"];
        string[] kinds = [".cs", ".md", ".ts", ".tsx", ".json"];
        List<string> found = [];
        foreach (string folder in folders)
        {
            foreach (
                string file in Directory
                    .EnumerateFiles(
                        Path.Combine(root, folder),
                        "*",
                        SearchOption.AllDirectories
                    )
                    .Where(file =>
                        kinds.Any(kind =>
                            file.EndsWith(kind, StringComparison.Ordinal)
                        )
                        && !file.Contains(
                            "node_modules",
                            StringComparison.Ordinal
                        )
                        && !file.Contains("/obj/", StringComparison.Ordinal)
                        && !file.Contains("/bin/", StringComparison.Ordinal)
                        && !file.Contains("/Build/", StringComparison.Ordinal)
                        && !_history.Any(name =>
                            file.EndsWith(name, StringComparison.Ordinal)
                        )
                    )
            )
            {
                string text = File.ReadAllText(file);
                found.AddRange(
                    _gone
                        .Where(word =>
                            text.Contains(word, StringComparison.Ordinal)
                        )
                        .Select(word =>
                            Path.GetRelativePath(root, file) + ": " + word
                        )
                );
            }
        }

        Assert.True(
            found.Count == 0,
            "These were removed with the lease setting: "
                + string.Join(", ", found)
        );
    }
}
