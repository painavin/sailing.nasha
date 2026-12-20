/*
 * Module Name
 *
 *      ReprocessNameFacts.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-processing.md section 5.4
 *
 * Abstract
 *
 *      The run that reads every GPS fix again is called Reprocess (Navin,
 *      2026-12-19), in code, wire names, settings, docs and site. The old
 *      name stays only for other meanings (a site rebuild, rebuilding from
 *      nothing) listed below, and in the two item lists.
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
using System.Text.RegularExpressions;
using Xunit;

namespace NashaLib.Tests;

public sealed class ReprocessNameFacts
{
    private static readonly string[] _history =
    [
        "open-items.md",
        "closed-items.md",
        "ReprocessNameFacts.cs",
        "pnpm-lock.yaml",
    ];

    // Other meanings of the word, and the one note of the rename.
    private static readonly string[] _otherMeanings =
    [
        "site rebuild",
        "rebuilding the site",
        "Astro rebuild",
        "Rebuild on publish",
        "rebuilds the static",
        "No rebuild",
        "rebuilding from nothing",
        "Rebuilding from nothing",
        "Deploying and rebuilding",
        "rebuilding the sign-in",
        "Rebuilding the sign-in",
        "rebuilding-the-sign-in",
        "for rebuilding it",
        "Rebuild NashaWeb",
        "the project rebuilds at each",
        "data is rebuilt after every",
        "so a rebuild shows",
        "the publish flow and the rebuild",
        "Rebuilds the TIFF",
        "rebuilt on write",
        "The map is rebuilt",
        "a theme change rebuilds",
        "rebuild dropped",
        "read what is stored now, rebuild the",
        "TestAlarmRecord?> rebuild",
        "rebuild(current)",
        "Rebuild it with section",
        "Renamed Rebuild to Reprocess",
        "It was called Rebuild",
        "how to rebuild: public/fonts",
        "Rebuilding after the words change",
        "unicode-range",
        "(Swiper is rebuilt)",
    ];

    private static readonly Regex _oldName = new("[Rr]ebuil|REBUIL");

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

    private static IEnumerable<string> Files(string root)
    {
        string[] folders =
        [
            "Libs",
            "Apps",
            "Webs",
            "Tests",
            "docs",
            "scripts",
            "Infra",
            ".github",
        ];
        string[] kinds =
        [
            ".cs",
            ".md",
            ".ts",
            ".tsx",
            ".astro",
            ".json",
            ".bicep",
            ".ps1",
            ".sh",
            ".yml",
            ".csproj",
            ".targets",
            ".css",
        ];
        string[] skipped =
        [
            "node_modules",
            "/obj/",
            "/bin/",
            "/Build/",
            "/dist/",
            "/.astro/",
            "/test-results/",
            "/playwright-report/",
        ];
        foreach (string folder in folders)
        {
            string path = Path.Combine(root, folder);
            if (!Directory.Exists(path))
            {
                continue;
            }

            foreach (
                string file in Directory.EnumerateFiles(
                    path,
                    "*",
                    SearchOption.AllDirectories
                )
            )
            {
                string slashed = file.Replace('\\', '/');
                if (
                    kinds.Any(kind =>
                        file.EndsWith(kind, StringComparison.Ordinal)
                    )
                    && !skipped.Any(skip =>
                        slashed.Contains(skip, StringComparison.Ordinal)
                    )
                )
                {
                    yield return file;
                }
            }
        }

        yield return Path.Combine(root, "README.md");
        yield return Path.Combine(root, ".claude", "CLAUDE.md");
    }

    [Fact]
    public void NoPlaceNamesTheRunRebuildAnyMore()
    {
        string root = RepoRoot();
        List<string> found = [];
        foreach (
            string file in Files(root)
                .Where(file =>
                    File.Exists(file)
                    && !_history.Any(name =>
                        file.EndsWith(name, StringComparison.Ordinal)
                    )
                )
        )
        {
            string[] lines = File.ReadAllLines(file);
            for (int lineIdx = 0; lineIdx < lines.Length; lineIdx++)
            {
                string line = lines[lineIdx];
                if (
                    _oldName.IsMatch(line)
                    && !_otherMeanings.Any(other =>
                        line.Contains(other, StringComparison.Ordinal)
                    )
                )
                {
                    found.Add(
                        $"{Path.GetRelativePath(root, file)}:{lineIdx + 1}"
                    );
                }
            }
        }

        Assert.True(
            found.Count == 0,
            "The run is called Reprocess; these lines still say Rebuild: "
                + string.Join(", ", found)
        );
    }

    [Fact]
    public void NoFileOrFolderNameSaysRebuildEither()
    {
        string root = RepoRoot();
        string[] folders = ["Libs", "Apps", "Webs", "Tests", "docs", "scripts"];
        string[] names =
        [
            .. folders
                .Select(folder => Path.Combine(root, folder))
                .Where(Directory.Exists)
                .SelectMany(folder =>
                    Directory.EnumerateFileSystemEntries(
                        folder,
                        "*",
                        SearchOption.AllDirectories
                    )
                )
                .Where(path =>
                    !path.Contains("node_modules", StringComparison.Ordinal)
                    && !path.Contains("/Build/", StringComparison.Ordinal)
                    && _oldName.IsMatch(Path.GetFileName(path))
                ),
        ];

        Assert.Empty(names);
    }
}
