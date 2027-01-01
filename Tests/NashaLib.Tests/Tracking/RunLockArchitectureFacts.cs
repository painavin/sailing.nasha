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
 *      Safe by default: every write route of both hosts, and every setting
 *      key, is either guarded by the run lock or on an exact allow-list that
 *      says why. A route or key added later fails here until classified.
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
using System.Text;
using System.Text.RegularExpressions;
using NashaLib.Settings;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public sealed class RunLockArchitectureFacts
{
    // Route -> the source file that must call the guard.
    private static readonly Dictionary<string, string> _guardedRoutes = new(
        StringComparer.Ordinal
    )
    {
        ["PUT PassageVisibilityRoutes.Visibility"] =
            "Libs/NashaApi/Tracking/PassageVisibilityApi.cs",
        ["PUT StayKindRoutes.Kind"] = "Libs/NashaApi/Tracking/StayKindApi.cs",
        ["PUT OwnerEndRoutes.OwnerEnd"] =
            "Libs/NashaApi/Tracking/OwnerEndApi.cs",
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

    // Whole route classes (or, for a route held in a variable, the file) of
    // areas that touch no segment and no run-read setting. The tracking and
    // settings classes are never listed here: each of their routes is
    // classified one by one above.
    private static readonly Dictionary<string, string> _allowedRouteOwners =
        new(StringComparer.Ordinal)
        {
            ["AlertsRoutes"] = "Alert people and Pushover; no segment.",
            ["TestAlarmRoutes"] = "The test alarm; no segment.",
            ["BoatTrialApi"] = "A trial echo; no segment.",
            ["ContentRoutes"] = "Journal posts and their media; no segment.",
            ["ReadingsRoutes"] = "Readings series and values; no segment.",
            ["McpHttpHandler"] =
                "The assistant connector: MCP calls; the ping tools change nothing.",
            ["ClientLogApi"] = "The browser's error log; no segment.",
            ["LogbookRoutes"] = "Projects, tasks, notes and attachments.",
            ["InventoryRoutes"] = "Spares and their counts; no segment.",
            ["RolesApi"] = "Asks for the caller's roles; writes nothing.",
            ["VisitsRoutes"] = "The visit beacon; no segment.",
            ["LocalMediaEndpoints.cs"] = "Local-only photo upload.",
        };

    // Exactly the keys no run reads, each with its reason. A catalog key that
    // is neither run-read nor listed here fails the test, so a new setting
    // that a run reads cannot hide under a broad prefix.
    private static readonly Dictionary<string, string> _allowedKeys =
        BuildAllowedKeys();

    private static Dictionary<string, string> BuildAllowedKeys()
    {
        Dictionary<string, string> allowed = new(StringComparer.Ordinal);

        void Allow(string reason, params string[] keys)
        {
            foreach (string key in keys)
            {
                allowed.Add(key, reason);
            }
        }

        Allow(
            "Read-only information.",
            "Nasha:About:AzureRegion",
            "Nasha:About:Build",
            "Nasha:About:CosmosThroughput",
            "Nasha:About:EgressAlert",
            "Nasha:About:Environment",
            "Nasha:About:FunctionsConcurrency",
            "Nasha:About:FunctionsMemory",
            "Nasha:About:MonthlyBudget",
            "Nasha:About:Version"
        );
        Allow(
            "Readings expiry and thinning; no run reads them.",
            "Nasha:Readings:HistoryIntervalMinutes",
            "Nasha:Readings:LatestIntervalSeconds",
            "Nasha:Readings:RetainDays"
        );
        Allow(
            "Alarms and their delivery; no run reads them.",
            "Nasha:Alerts:AnchorRadius",
            "Nasha:Alerts:BatteryLowPercent",
            "Nasha:Alerts:BilgeRunsPerHour",
            "Nasha:Alerts:ClearGapMinutes",
            "Nasha:Alerts:Delivery",
            "Nasha:Alerts:Devices",
            "Nasha:Alerts:EscalateMinutes",
            "Nasha:Alerts:FridgeMaxCelsius",
            "Nasha:Alerts:HeelDegrees",
            "Nasha:Alerts:OfflineOnPurposeHours",
            "Nasha:Alerts:PushoverSubscriptionUrl",
            "Nasha:Alerts:QuietFrom",
            "Nasha:Alerts:QuietHours",
            "Nasha:Alerts:QuietUntil",
            "Nasha:Alerts:Recipients",
            "Nasha:Alerts:SendTest",
            "Nasha:Alerts:SilentMinutes",
            "Nasha:Alerts:WeeklyTest",
            "Nasha:Alerts:WindKnots"
        );
        Allow(
            "The site map choice; no run reads it.",
            "Nasha:Basemap:GeoNamesPrivate",
            "Nasha:Basemap:GeoNamesPublic",
            "Nasha:Basemap:SeamapFile",
            "Nasha:Basemap:SeamapPrivate",
            "Nasha:Basemap:SeamapPublic",
            "Nasha:Basemap:TilesFile"
        );
        Allow(
            "Coming soon, not wired; no run reads it.",
            "Nasha:Cameras:DelayedSnapshots",
            "Nasha:Cameras:MaxPublicViewers",
            "Nasha:Cameras:MonthlyCapGb",
            "Nasha:Cameras:OnlyUnderway",
            "Nasha:Cameras:PublicResolution",
            "Nasha:Cameras:SnapshotMinutes",
            "Nasha:Cameras:YouTubeLive",
            "Nasha:Map:TimelapseOverlays",
            "Nasha:Tracking:FastStoreDays",
            "Nasha:Tracking:PollMinutes"
        );
        Allow(
            "Coming soon, not wired; a reset that touches segments must "
                + "take the run lock when it is built.",
            "Nasha:Data:Export",
            "Nasha:Data:Reset"
        );
        Allow(
            "General text; no run reads it.",
            "Nasha:General:ContactForwardTo",
            "Nasha:General:CruisingRegion",
            "Nasha:General:GeneralPlans"
        );
        Allow(
            "The logbook; no run reads it (the boat time zone is run-read "
                + "and guarded).",
            "Nasha:Logbook:AssignableRoles",
            "Nasha:Logbook:Categories",
            "Nasha:Logbook:CompletedPageSize",
            "Nasha:Logbook:LatestNotes",
            "Nasha:Logbook:MaxPageSize",
            "Nasha:Logbook:OpenSectionLimit",
            "Nasha:Logbook:PlannedPageSize",
            "Nasha:Maintenance:RemindDays"
        );
        Allow(
            "Photos and files; no run reads them.",
            "Nasha:Media:BlockSizeBytes",
            "Nasha:Media:MaxPdfMiB",
            "Nasha:Media:MaxPhotoBytes",
            "Nasha:Media:PhotoLongEdgePx",
            "Nasha:Media:ReadUrlMinutes",
            "Nasha:Media:StalePendingHours",
            "Nasha:Media:UploadUrlMinutes"
        );
        Allow(
            "Roles and people; no run reads them.",
            "Nasha:People:AuditLog",
            "Nasha:People:Invitations",
            "Nasha:People:RoleList",
            "Nasha:People:Roles",
            "Nasha:People:SignupWindow"
        );
        Allow(
            "Navin decided 2026-12-19: not read by a run; they trim the "
                + "public answer at request time and refusing a privacy "
                + "change while a run is going would delay a protection.",
            "Nasha:Public:AisReminder",
            "Nasha:Public:DelayMinutes",
            "Nasha:Public:HoldBackNm",
            "Nasha:Public:PassageVisibility",
            "Nasha:Public:PrivacyZones"
        );
        Allow(
            "Public file links; no run reads them.",
            "Nasha:PublicFiles:Containers:basemap:RateLimitPerMinute",
            "Nasha:PublicFiles:Containers:basemap:RenewalMarginMinutes",
            "Nasha:PublicFiles:Containers:basemap:TokenLifetimeMinutes",
            "Nasha:PublicFiles:Containers:site:RateLimitPerMinute",
            "Nasha:PublicFiles:Containers:site:RenewalMarginMinutes",
            "Nasha:PublicFiles:Containers:site:TokenLifetimeMinutes"
        );
        Allow(
            "The public site; no run reads it.",
            "Nasha:Site:PublicRateLimitPerMinute"
        );
        Allow(
            "The queue delay; it does not change how segments are made.",
            "Nasha:Tracking:Process:DelayMinutes"
        );
        Allow(
            "The Process and Reprocess button row; the run lock answers it.",
            "Nasha:Tracking:ProcessNow"
        );
        Allow(
            "Read limits of the segments API; a run does not read them.",
            "Nasha:Tracking:Segments:ApiMaxRangeDays",
            "Nasha:Tracking:Segments:ApiMaxSegments"
        );
        return allowed;
    }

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

    // The source with comments removed and, when asked, string contents
    // blanked, so a mention in a comment or a string is never taken for code.
    internal static string Strip(string text, bool blankStrings)
    {
        StringBuilder code = new();
        int pos = 0;
        while (pos < text.Length)
        {
            char current = text[pos];
            char next = pos + 1 < text.Length ? text[pos + 1] : '\0';
            if (current == '/' && next == '/')
            {
                while (pos < text.Length && text[pos] != '\n')
                {
                    pos++;
                }
            }
            else if (current == '/' && next == '*')
            {
                int end = text.IndexOf("*/", pos + 2, StringComparison.Ordinal);
                pos = end < 0 ? text.Length : end + 2;
                code.Append(' ');
            }
            else if (current == '\'')
            {
                Match literal = _charLiteral.Match(text, pos);
                int length = literal.Success ? literal.Length : 1;
                code.Append(text, pos, length);
                pos += length;
            }
            else if (TryReadString(text, pos, out int stringEnd))
            {
                code.Append(
                    blankStrings ? "\"\"" : text.Substring(pos, stringEnd - pos)
                );
                pos = stringEnd;
            }
            else
            {
                code.Append(current);
                pos++;
            }
        }

        return code.ToString();
    }

    private static readonly Regex _charLiteral = new(
        @"\G'(?:\\.[^']*|[^'\\])'",
        RegexOptions.Compiled
    );

    // A regular, verbatim, interpolated or raw string starting at start.
    private static bool TryReadString(string text, int start, out int end)
    {
        end = start;
        int quote = start;
        bool verbatim = false;
        while (quote < text.Length && (text[quote] is '$' or '@'))
        {
            verbatim |= text[quote] == '@';
            quote++;
        }

        if (quote >= text.Length || text[quote] != '"')
        {
            return false;
        }

        int run = 0;
        while (quote + run < text.Length && text[quote + run] == '"')
        {
            run++;
        }

        if (run >= 3)
        {
            int close = text.IndexOf(
                new string('"', run),
                quote + run,
                StringComparison.Ordinal
            );
            end = close < 0 ? text.Length : close + run;
            return true;
        }

        int pos = quote + 1;
        while (pos < text.Length)
        {
            if (text[pos] == '"')
            {
                if (verbatim && pos + 1 < text.Length && text[pos + 1] == '"')
                {
                    pos += 2;
                    continue;
                }

                end = pos + 1;
                return true;
            }

            pos += !verbatim && text[pos] == '\\' ? 2 : 1;
        }

        end = text.Length;
        return true;
    }

    // Matches a call, not a mention: runLock.EditAsync(...) in real code.
    private static readonly Regex _guardCall = new(
        @"\brunLock\s*\??\s*\.\s*Edit\w*\s*\(",
        RegexOptions.Compiled
    );

    internal static bool CallsTheGuard(string source) =>
        _guardCall.IsMatch(Strip(source, blankStrings: true));

    private static readonly Regex _trigger = new(
        @"HttpTrigger\((?<args>[^)]*)\)",
        RegexOptions.Compiled
    );

    private static readonly Regex _routeOf = new(
        @"Route\s*=\s*(?<route>""[^""]*""|[\w.]+)",
        RegexOptions.Compiled
    );

    private static readonly Regex _verbIn = new(
        @"""(?<verb>post|put|delete|patch)""",
        RegexOptions.Compiled | RegexOptions.IgnoreCase
    );

    private static readonly Regex _map = new(
        @"\.Map(?<verb>Post|Put|Delete|Patch)\(\s*(?<route>""[^""]*""|[\w.]+)",
        RegexOptions.Compiled
    );

    private static readonly Regex _mapMethods = new(
        @"\.MapMethods\(\s*(?<route>[^,]+),\s*(?<verbs>[^,]+),",
        RegexOptions.Compiled
    );

    // The key is "VERB route". A route held in a variable is keyed by the
    // file name, as there is nothing else to name it.
    internal static IEnumerable<(string Key, string Owner)> RoutesIn(
        string file,
        string source
    )
    {
        string text = Strip(source, blankStrings: false);
        string fileName = Path.GetFileName(file);
        List<(string Verb, string Route)> found = [];
        foreach (Match trigger in _trigger.Matches(text))
        {
            string args = trigger.Groups["args"].Value;
            Match route = _routeOf.Match(args);
            string head = route.Success ? args[..route.Index] : args;
            foreach (Match verb in _verbIn.Matches(head))
            {
                found.Add(
                    (verb.Groups["verb"].Value, route.Groups["route"].Value)
                );
            }
        }

        foreach (Match map in _map.Matches(text))
        {
            found.Add((map.Groups["verb"].Value, map.Groups["route"].Value));
        }

        foreach (Match methods in _mapMethods.Matches(text))
        {
            string verbs = methods.Groups["verbs"].Value.Trim();
            string route = methods.Groups["route"].Value.Trim();
            if (verbs == "_headAndGet")
            {
                continue;
            }

            MatchCollection written = _verbIn.Matches(verbs);
            if (written.Count == 0)
            {
                found.Add(("MAP-METHODS", route));
            }

            foreach (Match verb in written)
            {
                found.Add((verb.Groups["verb"].Value, route));
            }
        }

        foreach ((string verb, string route) in found)
        {
            bool literal = route.StartsWith('"');
            bool member = !literal && route.Contains('.');
            string name =
                member ? route
                : literal ? route
                : fileName + ":" + route;
            string owner = member ? route[..route.IndexOf('.')] : fileName;
            yield return (
                verb.ToUpperInvariant() + " " + name,
                literal ? "" : owner
            );
        }
    }

    private static IEnumerable<(string Key, string Owner)> WriteRoutes()
    {
        string root = RepoRoot();
        foreach (
            string folder in new[] { "Webs/NashaFn/Apis", "Apps/NashaWeb/Apis" }
        )
        {
            foreach (
                string file in Directory.EnumerateFiles(
                    Path.Combine(root, folder),
                    "*.cs",
                    SearchOption.AllDirectories
                )
            )
            {
                foreach (
                    (string, string) route in RoutesIn(
                        file,
                        File.ReadAllText(file)
                    )
                )
                {
                    yield return route;
                }
            }
        }
    }

    private static bool IsClassified((string Key, string Owner) route) =>
        _guardedRoutes.ContainsKey(route.Key)
        || _allowedRoutes.ContainsKey(route.Key)
        || (
            route.Owner.Length > 0
            && _allowedRouteOwners.ContainsKey(route.Owner)
        );

    [Fact]
    public void EveryWriteRouteOfBothHostsIsGuardedOrAllowed()
    {
        List<(string Key, string Owner)> routes = [.. WriteRoutes().Distinct()];

        Assert.NotEmpty(routes);
        List<string> unclassified =
        [
            .. routes.Where(route => !IsClassified(route)).Select(r => r.Key),
        ];
        Assert.True(
            unclassified.Count == 0,
            "Take the run lock (RunLock.EditAsync) in these routes or put them on the allow-list "
                + "with a reason: "
                + string.Join(", ", unclassified)
        );
        Assert.All(
            _allowedRoutes.Values.Concat(_allowedRouteOwners.Values),
            reason => Assert.False(string.IsNullOrWhiteSpace(reason))
        );
    }

    [Fact]
    public void NoGuardedOrAllowedRouteIsStale()
    {
        HashSet<string> keys = WriteRoutes()
            .Select(route => route.Key)
            .ToHashSet(StringComparer.Ordinal);

        Assert.All(_guardedRoutes.Keys.Concat(_allowedRoutes.Keys), route =>
            Assert.Contains(route, keys)
        );
    }

    [Fact]
    public void EveryGuardedRouteSourceCallsTheGuard()
    {
        string root = RepoRoot();

        foreach ((string route, string file) in _guardedRoutes)
        {
            Assert.True(
                CallsTheGuard(File.ReadAllText(Path.Combine(root, file))),
                route + " does not call runLock.Edit in " + file
            );
        }
    }

    [Fact]
    public void ACommentOrAStringNamingTheGuardIsNotACallToIt()
    {
        Assert.False(CallsTheGuard("// runLock.EditAsync(x)\nvar a = 1;"));
        Assert.False(CallsTheGuard("/* runLock.EditAsync(x) */"));
        Assert.False(CallsTheGuard("var s = \"runLock.EditAsync(x)\";"));
        Assert.False(CallsTheGuard("var s = @\"runLock.EditAsync(x)\";"));
        Assert.False(CallsTheGuard("var s = $\"{a} runLock.EditAsync(x)\";"));
        Assert.False(
            CallsTheGuard("var s = \"\"\"runLock.EditAsync(x)\"\"\";")
        );
        Assert.True(CallsTheGuard("await runLock.EditAsync(x, ct);"));
        Assert.True(CallsTheGuard("// c\nawait runLock\n.EditAsync(x);"));
    }

    [Fact]
    public void AScratchRouteInAnyFolderIsFoundAndLiteralRoutesCount()
    {
        string scratch = """
            [Function("Scratch")]
            public Task Run([HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "scratch/route")] HttpRequest r) => null;
            public Task Two([HttpTrigger(AuthorizationLevel.Anonymous, "get", "put", Route = ScratchRoutes.One)] HttpRequest r) => null;
            // [HttpTrigger(AuthorizationLevel.Anonymous, "delete", Route = Commented.Out)]
            api.MapPut(route, () => 1);
            """;

        List<string> keys =
        [
            .. RoutesIn("Scratch.cs", scratch).Select(route => route.Key),
        ];

        Assert.Equal(
            [
                "POST \"scratch/route\"",
                "PUT ScratchRoutes.One",
                "PUT Scratch.cs:route",
            ],
            keys
        );
    }

    [Fact]
    public void EverySettingKeyIsRunReadAndGuardedOrExactlyAllowed()
    {
        List<string> unclassified =
        [
            .. SettingsCatalog
                .All.Select(setting => setting.Key)
                .Where(key =>
                    !SettingsCatalog.IsReadByRun(key)
                    && !_allowedKeys.ContainsKey(key)
                ),
        ];

        Assert.True(
            unclassified.Count == 0,
            "Add these keys to SettingsCatalog.RunReadKeys or to the allow-"
                + "list with a reason: "
                + string.Join(", ", unclassified)
        );
        Assert.All(_allowedKeys.Values, reason =>
            Assert.False(string.IsNullOrWhiteSpace(reason))
        );
    }

    [Fact]
    public void NoAllowedKeyIsStaleOrRunRead()
    {
        HashSet<string> keys = SettingsCatalog
            .All.Select(setting => setting.Key)
            .ToHashSet(StringComparer.Ordinal);

        Assert.All(_allowedKeys.Keys, key => Assert.Contains(key, keys));
        Assert.All(_allowedKeys.Keys, key =>
            Assert.False(SettingsCatalog.IsReadByRun(key), key)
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

    private static readonly Regex _optionsUse = new(
        @"IOptions(?:Monitor|Snapshot)?<(?<type>\w+Options)>",
        RegexOptions.Compiled
    );

    // Every options class the tracking and mapping code of NashaLib takes, so a
    // new one is covered without anyone remembering to add it here.
    private static Dictionary<
        string,
        (Type Type, string Section)
    > OptionsRunsRead()
    {
        string root = RepoRoot();
        Assembly assembly = typeof(SegmentOptions).Assembly;
        Dictionary<string, (Type, string)> found = new(StringComparer.Ordinal);
        foreach (
            string folder in new[]
            {
                "Libs/NashaLib/Tracking",
                "Libs/NashaLib/Mapping",
            }
        )
        {
            foreach (
                string file in Directory.EnumerateFiles(
                    Path.Combine(root, folder),
                    "*.cs",
                    SearchOption.AllDirectories
                )
            )
            {
                string text = Strip(File.ReadAllText(file), blankStrings: true);
                foreach (Match use in _optionsUse.Matches(text))
                {
                    string name = use.Groups["type"].Value;
                    Type type = Assert.Single(assembly.GetTypes(), candidate =>
                        candidate.Name == name
                    );
                    FieldInfo? section = type.GetField(
                        "SectionName",
                        BindingFlags.Public | BindingFlags.Static
                    );
                    Assert.True(
                        section is not null,
                        name + " has no public SectionName constant"
                    );
                    found[name] = (
                        type,
                        (string)section!.GetRawConstantValue()!
                    );
                }
            }
        }

        return found;
    }

    [Fact]
    public void EveryOptionClassARunReadsIsClassified()
    {
        Dictionary<string, (Type Type, string Section)> options =
            OptionsRunsRead();

        Assert.Contains("SegmentOptions", options.Keys);
        Assert.Contains("ProcessOptions", options.Keys);
        Assert.Contains("LifetimeStatsOptions", options.Keys);
        foreach ((Type type, string section) in options.Values)
        {
            foreach (
                PropertyInfo property in type.GetProperties(
                        BindingFlags.Public | BindingFlags.Instance
                    )
                    .Where(property => property.CanWrite)
            )
            {
                string key = section + ":" + property.Name;
                // A property with no settings row cannot be edited at run time.
                Assert.True(
                    !SettingsCatalog.TryGet(key, out _)
                        || SettingsCatalog.IsReadByRun(key)
                        || _allowedKeys.ContainsKey(key),
                    key + " is neither guarded nor on the allow-list"
                );
            }
        }
    }

    [Fact]
    public void EveryRunReadKeyBelongsToAnOptionClassARunReads()
    {
        HashSet<string> sections = OptionsRunsRead()
            .Values.Select(option => option.Section)
            .ToHashSet(StringComparer.Ordinal);

        Assert.All(SettingsCatalog.RunReadKeys, key =>
            Assert.Contains(key[..key.LastIndexOf(':')], sections)
        );
    }
}
