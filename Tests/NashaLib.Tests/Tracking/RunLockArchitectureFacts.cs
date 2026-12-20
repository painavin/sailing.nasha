/*
 * Module Name
 *
 *      RunLockArchitectureFacts.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-processing.md section 3.2
 *
 * Abstract
 *
 *      Safe by default: every write route in the tracking and settings
 *      areas, and every setting key, is either guarded by the run lock or on
 *      a short allow-list that says why. A route or key added later fails
 *      here until it is classified.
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
using System.Reflection;
using System.Text.RegularExpressions;
using NashaLib.Settings;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public sealed class RunLockArchitectureFacts
{
    // Route -> the source file that must call the guard, or null with a reason
    // on the allow-list.
    private static readonly Dictionary<string, string> _guardedRoutes = new(
        StringComparer.Ordinal
    )
    {
        ["PUT PassageVisibilityRoutes.Visibility"] =
            "Libs/NashaApi/Tracking/PassageVisibilityApi.cs",
        ["PUT StayKindRoutes.Kind"] = "Libs/NashaApi/Tracking/StayKindApi.cs",
        ["PUT SettingsFnRoutes.One"] =
            "Libs/NashaLib/Settings/SettingsService.cs",
        ["DELETE SettingsFnRoutes.One"] =
            "Libs/NashaLib/Settings/SettingsService.cs",
        ["PUT SettingsRoutes.One"] =
            "Libs/NashaLib/Settings/SettingsService.cs",
        ["DELETE SettingsRoutes.One"] =
            "Libs/NashaLib/Settings/SettingsService.cs",
    };

    private static readonly Dictionary<string, string> _allowedRoutes = new(
        StringComparer.Ordinal
    )
    {
        ["POST ProcessRoutes.Process"] =
            "The Process and Reprocess buttons: the run lock already answers "
            + "already running and queues the press.",
        ["POST ProcessRoutes.Acknowledge"] =
            "Clears the shown Reprocess failure on the run record; it changes "
            + "no segment.",
    };

    // Keys not read by a run, by prefix, each with its reason.
    private static readonly Dictionary<string, string> _allowedKeyPrefixes =
        new(StringComparer.Ordinal)
        {
            ["Nasha:Public:"] =
                "Navin decided 2026-12-19: not read by a run; they trim the "
                + "public answer at request time and refusing a privacy change "
                + "while a run is going would delay a protection.",
            ["Nasha:Basemap:"] = "The site map choice; no run reads it.",
            ["Nasha:Tracking:Segments:Api"] =
                "Read limits of the segments API; a run does not read them.",
            ["Nasha:Tracking:Process:DelayMinutes"] =
                "The queue delay; it does not change how segments are made.",
            ["Nasha:Alerts:"] = "Alarms; no run reads them.",
            ["Nasha:Logbook:"] = "The logbook; no run reads it.",
            ["Nasha:Media:"] = "Photos and files; no run reads them.",
            ["Nasha:PublicFiles:"] = "Public file links; no run reads them.",
            ["Nasha:People:"] = "Roles and people; no run reads them.",
            ["Nasha:Site:"] = "The public site; no run reads it.",
            ["Nasha:General:"] = "General text; no run reads it.",
            ["Nasha:About:"] = "Read-only information.",
            ["Nasha:Pushover:"] = "Alarm delivery; no run reads it.",
            ["Nasha:Places:"] = "Place data other than the chosen file.",
            ["Nasha:Visits:"] = "Visit totals; no run reads them.",
            ["Nasha:Content:"] = "Site content; no run reads it.",
            ["Nasha:Share:"] = "Coming soon, not wired; no run reads it.",
            ["Nasha:Cameras:"] = "Coming soon, not wired; no run reads it.",
            ["Nasha:Maintenance:"] = "Coming soon, not wired; no run reads it.",
            ["Nasha:Map:"] = "Coming soon, not wired; no run reads it.",
            ["Nasha:Data:"] =
                "Coming soon, not wired; a reset that touches segments must call "
                + "the guard when it is built.",
            ["Nasha:Tracking:ProcessNow"] =
                "The Process and Reprocess button row; the run lock answers it.",
            ["Nasha:Tracking:PollMinutes"] = "Coming soon, not wired.",
            ["Nasha:Tracking:FastStoreDays"] = "Coming soon, not wired.",
        };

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

    private static IEnumerable<string> WriteRoutes()
    {
        string root = RepoRoot();
        string[] folders =
        [
            "Webs/NashaFn/Apis/Http/Tracking",
            "Webs/NashaFn/Apis/Http/Settings",
            "Apps/NashaWeb/Apis/Tracking",
            "Apps/NashaWeb/Apis/Settings",
        ];
        Regex trigger = new(
            "\"(?<verb>post|put|delete|patch)\",\\s*Route = (?<route>\\w+\\.\\w+)"
        );
        Regex map = new(
            "\\.Map(?<verb>Post|Put|Delete|Patch)\\(\\s*(?<route>\\w+\\.\\w+)"
        );
        foreach (string folder in folders)
        {
            foreach (
                string file in Directory.EnumerateFiles(
                    Path.Combine(root, folder),
                    "*.cs"
                )
            )
            {
                string text = File.ReadAllText(file);
                foreach (
                    Match found in trigger
                        .Matches(text)
                        .Concat(map.Matches(text))
                )
                {
                    yield return found.Groups["verb"].Value.ToUpperInvariant()
                        + " "
                        + found.Groups["route"].Value;
                }
            }
        }
    }

    [Fact]
    public void EveryWriteRouteOfTheTrackingAndSettingsAreasIsGuardedOrAllowed()
    {
        List<string> routes = [.. WriteRoutes().Distinct()];

        Assert.NotEmpty(routes);
        List<string> unclassified =
        [
            .. routes.Where(route =>
                !_guardedRoutes.ContainsKey(route)
                && !_allowedRoutes.ContainsKey(route)
            ),
        ];
        Assert.True(
            unclassified.Count == 0,
            "Take the run lock (RunLock.EditAsync) in these routes or put them on the allow-list "
                + "with a reason: "
                + string.Join(", ", unclassified)
        );
        Assert.All(_allowedRoutes.Values, reason =>
            Assert.False(string.IsNullOrWhiteSpace(reason))
        );
    }

    [Fact]
    public void EveryGuardedRouteSourceCallsTheGuard()
    {
        string root = RepoRoot();

        foreach ((string route, string file) in _guardedRoutes)
        {
            string text = File.ReadAllText(Path.Combine(root, file));
            Assert.True(
                text.Contains("runLock.Edit", StringComparison.Ordinal),
                route + " does not take the run lock in " + file
            );
        }
    }

    [Fact]
    public void EverySettingKeyIsGuardedBecauseARunReadsItOrIsOnTheAllowList()
    {
        List<string> unclassified =
        [
            .. SettingsCatalog
                .All.Select(setting => setting.Key)
                .Where(key =>
                    !SettingsCatalog.IsReadByRun(key)
                    && !_allowedKeyPrefixes.Keys.Any(prefix =>
                        key.StartsWith(prefix, StringComparison.Ordinal)
                    )
                ),
        ];

        Assert.True(
            unclassified.Count == 0,
            "Add these keys to SettingsCatalog.RunReadKeys or to the allow-"
                + "list with a reason: "
                + string.Join(", ", unclassified)
        );
        Assert.All(_allowedKeyPrefixes.Values, reason =>
            Assert.False(string.IsNullOrWhiteSpace(reason))
        );
    }

    [Fact]
    public void EveryGuardedKeyIsInTheCatalog()
    {
        HashSet<string> keys = SettingsCatalog
            .All.Select(setting => setting.Key)
            .ToHashSet(StringComparer.Ordinal);

        Assert.All(SettingsCatalog.RunReadKeys, key =>
            Assert.Contains(key, keys)
        );
    }

    [Theory]
    [InlineData(typeof(SegmentOptions), "Nasha:Tracking:Segments")]
    [InlineData(typeof(ProcessOptions), "Nasha:Tracking:Process")]
    [InlineData(typeof(LifetimeStatsOptions), "Nasha:Stats")]
    public void EveryOptionARunReadsIsClassified(Type options, string section)
    {
        foreach (
            PropertyInfo property in options
                .GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(property => property.CanWrite)
        )
        {
            string key = section + ":" + property.Name;
            Assert.True(
                SettingsCatalog.IsReadByRun(key)
                    || _allowedKeyPrefixes.Keys.Any(prefix =>
                        key.StartsWith(prefix, StringComparison.Ordinal)
                    ),
                key + " is neither guarded nor on the allow-list"
            );
        }
    }
}
