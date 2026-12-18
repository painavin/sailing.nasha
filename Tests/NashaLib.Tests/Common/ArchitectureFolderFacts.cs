/*
 * Module Name
 *
 *      ArchitectureFolderFacts.cs
 *
 * Abstract
 *
 *      Guards the layout of docs/architecture: one sub-folder per top-level
 *      folder of Libs/NashaLib, plus site.
 *
 * Author
 *
 *      Navin Pai
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace NashaLib.Tests;

public sealed class ArchitectureFolderFacts
{
    private static readonly string[] _notCodeAreas = ["obj", "bin"];

    // The website has no folder in NashaLib; its documents are the only ones
    // allowed beside the code areas.
    private const string SiteFolder = "site";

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

    private static HashSet<string> CodeAreas(string root) =>
        Directory
            .EnumerateDirectories(Path.Combine(root, "Libs", "NashaLib"))
            .Select(path => Path.GetFileName(path))
            .Where(name =>
                !_notCodeAreas.Contains(name, StringComparer.Ordinal)
            )
            .Select(name => name.ToLowerInvariant())
            .ToHashSet(StringComparer.Ordinal);

    [Fact]
    public void EveryCodeAreaHasAnArchitectureFolderWithADocument()
    {
        string root = RepoRoot();
        List<string> missing = new();
        foreach (string area in CodeAreas(root).Order(StringComparer.Ordinal))
        {
            string folder = Path.Combine(root, "docs", "architecture", area);
            if (
                !Directory.Exists(folder)
                || !Directory.EnumerateFiles(folder, "*.md").Any()
            )
            {
                missing.Add(
                    $"docs/architecture/{area}/ (no .md document) for Libs/NashaLib/{area}"
                );
            }
        }

        Assert.True(
            missing.Count == 0,
            "Every top-level folder of Libs/NashaLib needs a docs/architecture/<lowercase name>/ folder with at least one document:\n"
                + string.Join("\n", missing)
        );
    }

    [Fact]
    public void EveryArchitectureFolderIsACodeAreaOrSite()
    {
        string root = RepoRoot();
        HashSet<string> allowed = CodeAreas(root);
        allowed.Add(SiteFolder);
        List<string> stray = Directory
            .EnumerateDirectories(Path.Combine(root, "docs", "architecture"))
            .Select(path => Path.GetFileName(path))
            .Where(name => !allowed.Contains(name))
            .Select(name =>
                $"docs/architecture/{name}/ (no Libs/NashaLib/{name} folder, and not {SiteFolder})"
            )
            .ToList();

        Assert.True(
            stray.Count == 0,
            "Name each docs/architecture sub-folder for the Libs/NashaLib folder it describes, or use site for the website:\n"
                + string.Join("\n", stray)
        );
    }
}
