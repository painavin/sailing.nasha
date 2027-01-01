/*
 * Module Name
 *
 *      LocalSplitterGuardFacts.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-processing.md section 5.3
 *
 * Abstract
 *
 *      Facts that keep the local splitter analyzer local: nothing that is
 *      deployed names it, and the guards stay in the routes. Reads source files
 *      only.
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

public sealed class LocalSplitterGuardFacts
{
    // Words only the analyzer's code carries.
    private static readonly string[] _analyzerWords =
    [
        "NashaWeb.Local",
        "LocalSplitter",
        "local/splitter",
        "SplitterReplay",
        "SplitterWindows",
        "LocalDatabase",
        "SplitterAnalyzer",
        "Splitter analyzer",
        "splitter-analyzer",
    ];

    private static string RepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (
            dir is not null
            && !File.Exists(Path.Combine(dir.FullName, "global.json"))
        )
        {
            dir = dir.Parent;
        }

        return dir?.FullName
            ?? throw new InvalidOperationException(
                "global.json not found above the test output."
            );
    }

    private static IEnumerable<string> SourceFiles(string folder) =>
        Directory
            .EnumerateFiles(
                Path.Combine(RepoRoot(), folder),
                "*",
                SearchOption.AllDirectories
            )
            .Where(file =>
                file.EndsWith(".cs", StringComparison.Ordinal)
                || file.EndsWith(".csproj", StringComparison.Ordinal)
                || file.EndsWith(".bicep", StringComparison.Ordinal)
                || file.EndsWith(".json", StringComparison.Ordinal)
            )
            .Where(file =>
                !file.Split(Path.DirectorySeparatorChar)
                    .Any(part => part is "bin" or "obj" or "node_modules")
            );

    [Theory]
    [InlineData("Webs/NashaFn")]
    [InlineData("Libs/NashaApi")]
    [InlineData("Libs/NashaLib")]
    [InlineData("Infra")]
    public void NothingDeployedNamesTheAnalyzerOrReferencesNashaWeb(
        string folder
    )
    {
        List<string> files = [.. SourceFiles(folder)];
        Assert.NotEmpty(files);

        foreach (string file in files)
        {
            string text = File.ReadAllText(file);
            Assert.All(_analyzerWords, word =>
                Assert.False(
                    text.Contains(word, StringComparison.Ordinal),
                    $"{Path.GetRelativePath(RepoRoot(), file)} names '{word}'"
                )
            );
            if (file.EndsWith(".csproj", StringComparison.Ordinal))
            {
                Assert.False(
                    text.Contains("NashaWeb", StringComparison.Ordinal),
                    $"{Path.GetRelativePath(RepoRoot(), file)} references NashaWeb"
                );
            }
        }
    }

    [Fact]
    public void OnlyTheHostsStartupRegistersTheAnalyzerAndOnlyBehindTheGuard()
    {
        string appsRoot = Path.Combine(RepoRoot(), "Apps");
        List<string> registering =
        [
            .. Directory
                .EnumerateFiles(appsRoot, "*.cs", SearchOption.AllDirectories)
                .Where(file =>
                    !file.Contains(
                        $"{Path.DirectorySeparatorChar}Local{Path.DirectorySeparatorChar}",
                        StringComparison.Ordinal
                    )
                )
                .Where(file =>
                    !file.Split(Path.DirectorySeparatorChar)
                        .Any(part => part is "bin" or "obj")
                )
                .Where(file =>
                    File.ReadAllText(file)
                        .Contains("MapLocalSplitter", StringComparison.Ordinal)
                    || File.ReadAllText(file)
                        .Contains("AddLocalSplitter", StringComparison.Ordinal)
                )
                .Select(file =>
                    Path.GetRelativePath(RepoRoot(), file).Replace('\\', '/')
                ),
        ];

        Assert.Equal(["Apps/NashaWeb/Program.cs"], registering);
        string program = File.ReadAllText(
            Path.Combine(RepoRoot(), "Apps/NashaWeb/Program.cs")
        );
        Assert.Contains(
            "LocalSplitterEndpoints.IsEnabled(builder.Environment,isLocal)",
            string.Concat(
                program.Where(character => !char.IsWhiteSpace(character))
            ),
            StringComparison.Ordinal
        );
        Assert.Contains(
            "if (splitterAnalyzer)",
            program,
            StringComparison.Ordinal
        );
        Assert.Equal(2, program.Split("if (splitterAnalyzer)").Length - 1);
    }

    [Fact]
    public void EveryRouteOfTheAnalyzerIsInOneGroupWithTheLoopbackFilter()
    {
        string endpoints = File.ReadAllText(
            Path.Combine(
                RepoRoot(),
                "Apps/NashaWeb/Local/LocalSplitterEndpoints.cs"
            )
        );

        Assert.Equal(1, endpoints.Split("MapGroup(").Length - 1);
        Assert.Contains(
            "group.AddEndpointFilter",
            endpoints,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "IsLoopbackRequest(context)",
            endpoints,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            "endpoints.Map",
            endpoints.Replace(
                "endpoints.MapGroup(Prefix)",
                string.Empty,
                StringComparison.Ordinal
            ),
            StringComparison.Ordinal
        );
        Assert.DoesNotContain("MapPost", endpoints, StringComparison.Ordinal);
        Assert.DoesNotContain("MapPut", endpoints, StringComparison.Ordinal);
        Assert.DoesNotContain("MapDelete", endpoints, StringComparison.Ordinal);
    }

    [Fact]
    public void TheUnknownStateIsNeverCalledPendingInTheAnalyzerOrItsDocs()
    {
        // The architecture page has unrelated uses (PositionsPending, the stats
        // value), so only the phrases for this state are banned there.
        string[] everywhere =
        [
            "pending change",
            "pending label",
            "pending hysteresis",
        ];
        string[] analyzerOnly = [.. everywhere, "pending (", "unconfirmed"];
        List<string> analyzerFiles =
        [
            Path.Combine(
                RepoRoot(),
                "Libs/NashaLib/Tracking/Domain/SplitTrace.cs"
            ),
            Path.Combine(RepoRoot(), "docs/guides/splitter-analyzer.md"),
            .. (
                Directory.Exists(
                    Path.Combine(RepoRoot(), "Apps/NashaWeb/Local/ui/src")
                )
                    ? Directory.EnumerateFiles(
                        Path.Combine(RepoRoot(), "Apps/NashaWeb/Local/ui/src")
                    )
                    : []
            ).Where(file =>
                file.EndsWith(".ts", StringComparison.Ordinal)
                || file.EndsWith(".tsx", StringComparison.Ordinal)
            ),
        ];

        foreach (
            (string file, string[] words) in analyzerFiles
                .Select(file => (file, analyzerOnly))
                .Append(
                    (
                        Path.Combine(
                            RepoRoot(),
                            "docs/architecture/tracking/gps-fix-processing.md"
                        ),
                        everywhere
                    )
                )
        )
        {
            if (!File.Exists(file))
            {
                continue;
            }

            string text = File.ReadAllText(file);
            Assert.All(words, word =>
                Assert.False(
                    text.Contains(word, StringComparison.OrdinalIgnoreCase),
                    $"{Path.GetRelativePath(RepoRoot(), file)} says '{word}': say Unknown"
                )
            );
        }
    }

    [Fact]
    public void TheAnalyzerNeverCallsAWriteMethodOfAnyStoreOrStartsARun()
    {
        string[] writes =
        [
            "WriteAsync",
            "UpsertAsync",
            "DeleteAsync",
            "DeleteVesselAsync",
            "SetPublicVisibleAsync",
            "SetStayKindAsync",
            "SetOwnerEndAsync",
            "ProcessRunner",
            "ISettingsStore",
            "SettingsService",
            "IProcessQueue",
            "ExecuteNonQuery",
            "SqliteConnection",
        ];
        List<string> files =
        [
            .. Directory.EnumerateFiles(
                Path.Combine(RepoRoot(), "Apps/NashaWeb/Local"),
                "*.cs"
            ),
        ];
        Assert.NotEmpty(files);

        foreach (string file in files)
        {
            string code = File.ReadAllText(file);
            Assert.All(writes, word =>
                Assert.False(
                    code.Contains(word, StringComparison.Ordinal),
                    $"{Path.GetFileName(file)} names '{word}'"
                )
            );
        }
    }

    [Fact]
    public void TheSitesOwnPackagesHoldNothingOfTheAnalyzerUi()
    {
        foreach (
            string file in new[]
            {
                "Webs/NashaSite/package.json",
                "Webs/NashaSite/pnpm-lock.yaml",
                "Webs/NashaSite/pnpm-workspace.yaml",
            }
        )
        {
            string text = File.ReadAllText(Path.Combine(RepoRoot(), file));
            Assert.DoesNotContain(
                "uplot",
                text,
                StringComparison.OrdinalIgnoreCase
            );
            Assert.DoesNotContain(
                "NashaWeb/Local",
                text,
                StringComparison.Ordinal
            );
        }
    }

    [Fact]
    public void CiAndTheCheckScriptNeitherInstallNorBuildTheAnalyzerUi()
    {
        List<string> files =
        [
            .. Directory.EnumerateFiles(
                Path.Combine(RepoRoot(), ".github"),
                "*",
                SearchOption.AllDirectories
            ),
            Path.Combine(RepoRoot(), "scripts/check.sh"),
        ];
        Assert.NotEmpty(files);

        foreach (string file in files)
        {
            string text = File.ReadAllText(file);
            Assert.All(
                new[] { "NashaWeb/Local", "splitter-analyzer", "uplot" },
                word =>
                    Assert.False(
                        text.Contains(word, StringComparison.Ordinal),
                        $"{Path.GetRelativePath(RepoRoot(), file)} names '{word}'"
                    )
            );
        }
    }

    [Fact]
    public void TheAnalyzerUiIsItsOwnPnpmRootWithItsOwnLockfile()
    {
        string ui = Path.Combine(RepoRoot(), "Apps/NashaWeb/Local/ui");
        if (!Directory.Exists(ui))
        {
            return;
        }

        Assert.True(File.Exists(Path.Combine(ui, "package.json")));
        Assert.True(
            File.Exists(Path.Combine(ui, "pnpm-workspace.yaml")),
            "ui/ must be its own pnpm workspace root, so the site's pnpm never picks it up"
        );
        Assert.True(File.Exists(Path.Combine(ui, "pnpm-lock.yaml")));
    }
}
