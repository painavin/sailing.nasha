/*
 * Module Name
 *
 *      RunBudgetGoneFacts.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-processing.md section 3.5
 *
 * Abstract
 *
 *      A run goes to the end, so the time budget, the stop margin and the
 *      stop-between-chunks are gone from the code and the docs (the review
 *      report and the item lists keep their history).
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

public sealed class RunBudgetGoneFacts
{
    private static readonly string[] _gone =
    [
        "RunBudget",
        "StopMargin",
        "StopAtFromNow",
        "StoppedMessage",
        "Stopped part way",
        "Not started: the time budget",
        "longer than the whole time budget",
    ];

    private static readonly string[] _history =
    [
        "full-review-report.md",
        "open-items.md",
        "closed-items.md",
        "RunBudgetGoneFacts.cs",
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
    public void NoCodeOrDocMentionsTheRemovedTimeBudget()
    {
        string root = RepoRoot();
        string[] folders = ["Libs", "Apps", "Webs", "Tests", "docs"];
        string[] kinds = [".cs", ".md", ".ts", ".tsx"];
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
            "These were removed with the time budget: "
                + string.Join(", ", found)
        );
    }
}
