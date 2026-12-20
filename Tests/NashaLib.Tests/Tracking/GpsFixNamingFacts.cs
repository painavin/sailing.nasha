/*
 * Module Name
 *
 *      GpsFixNamingFacts.cs
 *
 * Abstract
 *
 *      Tests: GPS fix naming.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// Facts about the word "fix": a position report is always a "GPS fix" (GpsFix,
// gps-fix), never a bare "fix", so it is not confused with a bug fix. The
// allow-list below is every line that keeps the bare word on purpose (the
// bug-fix sense, the browser's own "cached fix", other tools).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace NashaLib.Tests;

public sealed partial class GpsFixNamingFacts
{
    private static readonly string[] _skipDirectories =
    [
        ".git",
        "node_modules",
        "Build",
        "dist",
        ".nasha-data",
        ".astro",
        "bin",
        "obj",
        "test-results",
        "playwright-report",
        ".claude/worktrees",
        ".claude/progress",
        ".playwright-mcp",
        ".vscode",
    ];

    // CLAUDE.md is Navin's; the lockfile holds hashes.
    private static readonly string[] _skipFiles =
    [
        ".claude/CLAUDE.md",
        "Webs/NashaSite/pnpm-lock.yaml",
        "docs/instructions/open-items.md",
        "docs/instructions/closed-items.md",
        "Tests/NashaLib.Tests/Tracking/GpsFixNamingFacts.cs",
        "Tests/NashaLib.Tests/Tracking/GpsFixRenameFacts.cs",
    ];

    private static readonly string[] _extensions =
    [
        ".cs",
        ".ts",
        ".tsx",
        ".md",
        ".astro",
        ".bicep",
        ".sh",
        ".json",
        ".yml",
        ".yaml",
        ".toml",
        ".css",
        ".targets",
    ];

    // A line is allowed when it holds one of these, each the bug-fix sense or a
    // name that is not ours.
    private static readonly string[] _allowedText =
    [
        "fix the doc in the same change",
        "fix the sheet or pass",
        "Fix the étoile hatch",
        "Fix the hatch latch",
        "Fix \\\"the\\\" hatch",
        "Fix \"the\" hatch",
        "To fix what the checks report",
        "make the content that fixes it",
        "Cause and fix",
        "| Symptom | Fix |",
        "Fix the cause",
        "top and fix",
        "Fix it before pushing",
        "fix the property name",
        "so you can fix the wording",
        "a reason a person must fix",
        "Fix the label; no code change",
        "Fixes, upgrades and lessons",
        "need fixing before",
        "cached fix",
        "clean-orphans is the fix",
        "Facts for the review fixes",
        "limiter fixes its permit",
        "; fix and rerun",
        "Small code fix",
        "Small fixes:",
        "Static Web Apps fixes roles",
        "two fixes found on the way",
        "; fix or delete the blob",
        "list`, fix `githubRepository`",
        "and fix a column name",
        "source.fixAll.eslint",
        "One more fix is uncommitted",
        "after fixing a track",
        "confused with a bug fix",
        "unused `fixes` table",
        "unused old `fixes` table",
        "(`fixes`)",
        "TheFixNotACrash",
        "Failed, then fixed",
    ];

    [GeneratedRegex(
        @"(?<![A-Za-z])(?<!GPS )(?<!GPS-)(?<!gps-)(?<!gps_)(?<!GPS_)(fix|fixes)(?![A-Za-z])",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex BareWord();

    [GeneratedRegex(
        @"(?<=[A-Za-z0-9_])(?<![Gg]ps)Fix(?!ed|ture|up)|(?<![A-Za-z])fix(?=[A-Z_])"
    )]
    private static partial Regex InIdentifier();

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

        throw new InvalidOperationException(
            "The repository root (global.json and docs) is not above the test assembly."
        );
    }

    private static IEnumerable<string> Files(string root, string directory)
    {
        foreach (string file in Directory.EnumerateFiles(directory))
        {
            if (
                _extensions.Contains(
                    Path.GetExtension(file),
                    StringComparer.Ordinal
                )
            )
            {
                yield return file;
            }
        }

        foreach (string child in Directory.EnumerateDirectories(directory))
        {
            string relative = Path.GetRelativePath(root, child)
                .Replace('\\', '/');
            if (
                !_skipDirectories.Any(skip =>
                    relative == skip
                    || relative.EndsWith("/" + skip, StringComparison.Ordinal)
                    || relative.StartsWith(skip + "/", StringComparison.Ordinal)
                )
            )
            {
                foreach (string file in Files(root, child))
                {
                    yield return file;
                }
            }
        }
    }

    [Fact]
    public void NoGpsFixIsCalledJustAFixAnywhereInTheRepository()
    {
        string root = RepoRoot();
        List<string> found = new();
        foreach (string file in Files(root, root))
        {
            string relative = Path.GetRelativePath(root, file)
                .Replace('\\', '/');
            if (
                _skipFiles.Contains(relative, StringComparer.Ordinal)
                || relative.StartsWith(
                    "Webs/NashaSite/src/api/",
                    StringComparison.Ordinal
                )
            )
            {
                continue;
            }

            string[] lines = File.ReadAllLines(file);
            for (int lineIdx = 0; lineIdx < lines.Length; lineIdx++)
            {
                string line = lines[lineIdx];
                if (
                    (!BareWord().IsMatch(line) && !InIdentifier().IsMatch(line))
                    || _allowedText.Any(text =>
                        line.Contains(text, StringComparison.Ordinal)
                    )
                )
                {
                    continue;
                }

                found.Add(
                    $"{relative}:{lineIdx + 1}: {line.Trim()[..Math.Min(line.Trim().Length, 120)]}"
                );
            }
        }

        Assert.True(
            found.Count == 0,
            "Say \"GPS fix\" (GpsFix, gps-fix), not a bare \"fix\", or add the line to the allow-list with its reason:\n"
                + string.Join("\n", found)
        );
    }
}
