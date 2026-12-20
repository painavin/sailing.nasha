/*
 * Module Name
 *
 *      SettingsReferenceFacts.cs
 *
 * Abstract
 *
 *      Tests: settings reference.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// Facts about docs/guides/settings-reference.md: it is exactly what the catalog
// renders, every setting is in it once, and the verb checks it.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Settings;
using Xunit;

namespace NashaLib.Tests;

public sealed partial class SettingsReferenceFacts
{
    private const string UpdateVariable = "NASHA_UPDATE_SETTINGS_DOCS";

    private static CancellationToken None => CancellationToken.None;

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

    private static string ReferencePath() =>
        Path.Combine(RepoRoot(), "docs", "guides", "settings-reference.md");

    private static string Rendered() =>
        SettingsReference.Render(
            SettingsCatalog.All,
            FixedLimits.Discover(FixedLimits.DefaultAssemblies())
        );

    [Fact]
    public void EveryFixedLimitHasAUniqueNameAMeaningAndTheValueOfItsConstant()
    {
        IReadOnlyList<FixedLimitRow> limits = FixedLimits.Discover(
            FixedLimits.DefaultAssemblies()
        );

        Assert.NotEmpty(limits);
        Assert.Equal(
            limits.Count,
            limits
                .Select(limit => limit.Name)
                .Distinct(StringComparer.Ordinal)
                .Count()
        );
        Assert.All(limits, limit =>
            Assert.False(string.IsNullOrWhiteSpace(limit.Meaning))
        );
        Assert.Contains(limits, limit =>
            limit.Name == "PublicPassagesBuilder.ZoneSegmentMarginNm"
            && limit.Value == "0.2 nm"
        );
        Assert.Contains(limits, limit =>
            limit.Name == "SettingsReader.CacheLifetime"
            && limit.Value == "30 seconds"
        );
    }

    [Fact]
    public void TheFixedLimitsSectionStatesThatTheyAreNotSettings()
    {
        string text = Rendered();

        Assert.Contains(
            "## Constants (not settings)",
            text,
            StringComparison.Ordinal
        );
        Assert.Contains("not settings", text, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "## Constants (not settings)",
            SettingsReference.Render(SettingsCatalog.All),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task TheCommittedFileIsWhatTheCatalogRenders()
    {
        string path = ReferencePath();
        if (Environment.GetEnvironmentVariable(UpdateVariable) == "1")
        {
            await File.WriteAllTextAsync(path, Rendered(), None);
            return;
        }

        Assert.True(
            File.Exists(path),
            $"No settings reference at {path}. Run `NashaApp settings docs` and commit the file."
        );
        Assert.True(
            string.Equals(
                await File.ReadAllTextAsync(path, None),
                Rendered(),
                StringComparison.Ordinal
            ),
            "docs/guides/settings-reference.md is out of date. Run `NashaApp settings docs` and commit the file."
        );
    }

    [Fact]
    public void EverySettingAppearsExactlyOnceWithItsOwnAnchor()
    {
        string text = Rendered();
        foreach (SettingDefinition setting in SettingsCatalog.All)
        {
            Assert.Single(
                Regex.Matches(text, $"`{Regex.Escape(setting.Key)}`")
            );
            Assert.Single(
                Regex.Matches(
                    text,
                    $"<a id=\"{Regex.Escape(SettingsReference.Anchor(setting.Key))}\"></a>"
                )
            );
        }

        List<string> anchors = SettingsCatalog
            .All.Select(setting => SettingsReference.Anchor(setting.Key))
            .ToList();
        Assert.Equal(
            anchors.Count,
            anchors.Distinct(StringComparer.Ordinal).Count()
        );
        Assert.Equal(
            "nasha-public-holdbacknm",
            SettingsReference.Anchor(SettingKeys.PublicHoldBackNm)
        );
        Assert.Equal(
            SettingsCatalog.All.Count,
            AnchorTag()
                .Matches(text)
                .Count(match =>
                    !match.Value.StartsWith(
                        "<a id=\"area-",
                        StringComparison.Ordinal
                    )
                    && !match.Value.StartsWith(
                        "<a id=\"constants-",
                        StringComparison.Ordinal
                    )
                )
        );
    }

    [Fact]
    public void TheClockDelayShowsAsHoursAndMinutes()
    {
        string row = Rendered()
            .Split('\n')
            .Single(line =>
                line.Contains(
                    "`Nasha:Public:DelayMinutes`",
                    StringComparison.Ordinal
                )
            );
        Assert.Contains("24:00 (1440 minutes)", row, StringComparison.Ordinal);
        Assert.Contains("00:00 to 72:00", row, StringComparison.Ordinal);
    }

    [Fact]
    public void TwoKeysWithTheSameAnchorAreRefused()
    {
        SettingDefinition first = SettingsCatalog.All[0] with
        {
            Key = "Nasha:A:B",
        };
        SettingDefinition second = first with { Key = "Nasha:A-B" };
        Assert.Throws<InvalidOperationException>(() =>
            SettingsReference.Render([first, second])
        );
    }

    [Fact]
    public void TheFileHasNoTrailingSpacesTabsOrCarriageReturns()
    {
        string text = Rendered();
        Assert.DoesNotContain('\r', text);
        Assert.DoesNotContain('\t', text);
        Assert.All(text.Split('\n'), line =>
            Assert.Equal(line.TrimEnd(), line)
        );
        Assert.EndsWith("|\n", text, StringComparison.Ordinal);
        Assert.False(text.EndsWith("\n\n", StringComparison.Ordinal));
    }

    [Fact]
    public void TwoRunsGiveTheSameBytes()
    {
        Assert.Equal(Rendered(), Rendered());
    }

    [Fact]
    public void APipeInATextStaysInsideItsCell()
    {
        SettingDefinition setting = SettingsCatalog.All[0] with
        {
            Key = "Nasha:Test:Pipe",
            Label = "A | B",
            Help = "one | two",
        };
        string row = SettingsReference
            .Render([setting])
            .Split('\n')
            .Single(line =>
                line.Contains("Nasha:Test:Pipe", StringComparison.Ordinal)
            );

        Assert.Contains("A \\| B", row, StringComparison.Ordinal);
        Assert.Contains("one \\| two", row, StringComparison.Ordinal);
        Assert.Equal(13, Regex.Matches(row, @"(?<!\\)\|").Count);
    }

    [Fact]
    public void NoDefaultIsAPlaceOrASecret()
    {
        Assert.True(
            SettingsCatalog.TryGet(
                SettingKeys.PublicPrivacyZones,
                out SettingDefinition? zones
            )
        );
        Assert.Empty(Assert.IsType<JsonArray>(zones.Default));
        Assert.Contains(
            "none (set on the settings page)",
            Rendered(),
            StringComparison.Ordinal
        );

        // A sensitive list with an entry would put it in the file: the renderer
        // refuses instead.
        SettingDefinition filled = zones with
        {
            Default = new JsonArray(
                new JsonObject
                {
                    ["name"] = "x",
                    ["lat"] = 1,
                    ["lon"] = 2,
                    ["radiusNm"] = 3,
                }
            ),
        };
        Assert.Throws<InvalidOperationException>(() =>
            SettingsReference.Render([filled])
        );

        Assert.DoesNotMatch(@"-?\d{1,3}\.\d{3,}", Rendered());
        Assert.All(
            SettingsCatalog.All.Where(setting => setting.Sensitive),
            setting =>
                Assert.True(
                    setting.Default
                        is null
                            or JsonArray { Count: 0 }
                            or JsonValue,
                    setting.Key
                )
        );
        Assert.Contains("| none |", Rendered(), StringComparison.Ordinal);
    }

    [Fact]
    public void ADefaultIsShownTheWayTheCatalogHoldsIt()
    {
        string text = Rendered();
        Assert.Contains(
            "| 25 nautical miles |",
            text,
            StringComparison.Ordinal
        );
        Assert.Contains("| on |", text, StringComparison.Ordinal);
        Assert.Contains("| off |", text, StringComparison.Ordinal);
        Assert.Contains("| 30 days |", text, StringComparison.Ordinal);
        Assert.Contains("| 30 knots |", text, StringComparison.Ordinal);

        // A sensitive text default (an address) would be hidden, never printed.
        SettingDefinition address = SettingsCatalog.All.Single(setting =>
            setting.Key == "Nasha:General:ContactForwardTo"
        ) with
        {
            Default = JsonValue.Create("someone@example.test"),
        };
        Assert.DoesNotContain(
            "someone@example.test",
            SettingsReference.Render([address]),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void EveryLinkToTheReferenceInTheDocsPointsAtARealAnchor()
    {
        HashSet<string> anchors = SettingsCatalog
            .All.Select(setting => SettingsReference.Anchor(setting.Key))
            .ToHashSet(StringComparer.Ordinal);
        string docs = Path.Combine(RepoRoot(), "docs");
        foreach (
            string file in Directory.EnumerateFiles(
                docs,
                "*.md",
                SearchOption.AllDirectories
            )
        )
        {
            foreach (
                Match link in ReferenceLink()
                    .Matches(File.ReadAllText(file))
                    .Cast<Match>()
            )
            {
                string anchor = link.Groups[1].Value;
                Assert.True(
                    anchor.StartsWith("area-", StringComparison.Ordinal)
                        || anchor == "constants-not-settings"
                        || anchors.Contains(anchor),
                    $"{file} links to settings-reference.md#{anchor}, which does not exist."
                );
            }
        }
    }

    [Fact]
    public async Task TheCheckVerbFailsOnAStaleOrMissingFileAndPassesOnACurrentOne()
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory(
            "settings-docs"
        );
        try
        {
            FileInfo file = new(
                Path.Combine(directory.FullName, "reference.md")
            );
            SettingsDocsCommand verb = new(new FakeConsole(false));

            Result missing = await verb.RunAsync(check: true, file, None);
            Assert.Equal(ErrorKind.Conflict, missing.Error!.Kind);
            Assert.False(File.Exists(file.FullName));

            Assert.True(
                (await verb.RunAsync(check: false, file, None)).IsSuccess
            );
            Assert.Equal(
                Rendered(),
                await File.ReadAllTextAsync(file.FullName, None)
            );
            Assert.True(
                (await verb.RunAsync(check: true, file, None)).IsSuccess
            );

            await File.AppendAllTextAsync(file.FullName, "drift\n", None);
            Result stale = await verb.RunAsync(check: true, file, None);
            Assert.Equal(ErrorKind.Conflict, stale.Error!.Kind);
            Assert.Contains(
                "NashaApp settings docs",
                stale.Error.Message,
                StringComparison.Ordinal
            );
            Assert.EndsWith(
                "drift\n",
                await File.ReadAllTextAsync(file.FullName, None),
                StringComparison.Ordinal
            );
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Fact]
    public void TheVerbFindsTheRepositoryFromAnyFolderBelowIt()
    {
        Assert.Equal(
            ReferencePath(),
            SettingsDocsCommand.FindDefaultPath(AppContext.BaseDirectory)
        );
    }

    [GeneratedRegex("<a id=\"[^\"]+\"></a>")]
    private static partial Regex AnchorTag();

    [GeneratedRegex(@"settings-reference\.md#([a-z0-9-]+)")]
    private static partial Regex ReferenceLink();
}
