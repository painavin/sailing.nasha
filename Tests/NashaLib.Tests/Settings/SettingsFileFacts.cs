// Facts about settings export and import (decision #101): the file format, the dry run, the safety rules and the path guard.
using System;
using System.Collections.Generic;
using System.CommandLine;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

using NashaLib.Common;
using NashaLib.Settings;
using NashaLib.Tracking;

using Xunit;


namespace NashaLib.Tests;

public sealed class SettingsFileFacts
{
    private const string Recipients = SettingKeys.AlertRecipients;

    // A wired, ordinary setting (an int from 1 to 100).
    private const string Page = "Nasha:Logbook:PlannedPageSize";

    // A wired, ordinary setting outside the alarm and privacy groups (an int from 2 to 20).
    private const string OtherKey = SegmentOptions.SectionName + ":MinLegGpsFixes";

    private static CancellationToken None => CancellationToken.None;

    // Appends to the real log, but throws on the entries the test names, like an audit store that fails mid-edit.
    private sealed class FlakyAudit(InMemoryAuditLog inner) : IAuditLog
    {
        public Func<AuditEntry, bool> FailOn { get; set; } = _ => false;

        public Task AppendAsync(AuditEntry entry, CancellationToken cancellationToken) =>
            FailOn(entry) ? throw new InvalidOperationException("audit store down") : inner.AppendAsync(entry, cancellationToken);
    }

    private sealed class Rig
    {
        public Rig(bool alarmsWired = true, NashaEnvironment environment = NashaEnvironment.Local, string? owner = null)
        {
            // The alert settings are not wired yet, so the alarm rules are exercised on a catalog where they are.
            Catalog = alarmsWired
                ? [.. SettingsCatalog.All.Select(setting => setting.Category == SettingCategory.AlertsAndDevices && setting.Kind == SettingKind.Value ? setting with { Wired = true } : setting)]
                : SettingsCatalog.All;
            FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero));
            Service = new SettingsService(Store, new SettingsReader(Store, time), Flaky, [], [], time, Catalog);
            Transfer = new SettingsTransfer(Service, Catalog);
            NashaOptions = Options.Create(new NashaOptions { Environment = environment });
            Guard = Options.Create(new ProductionGuardOptions { OwnerObjectId = owner });
        }

        public InMemorySettingsStore Store { get; } = new();

        public InMemoryAuditLog Audit { get; } = new();

        public FlakyAudit Flaky => _flaky ??= new FlakyAudit(Audit);

        private FlakyAudit? _flaky;

        public FakeConsole Console { get; } = new(false);

        public IReadOnlyList<SettingDefinition> Catalog { get; }

        public SettingsService Service { get; }

        public SettingsTransfer Transfer { get; }

        public IOptions<NashaOptions> NashaOptions { get; }

        public IOptions<ProductionGuardOptions> Guard { get; }

        public SettingsImportCommand ImportCommand => new(Transfer, Console, NashaOptions, Guard);

        public SettingsExportCommand ExportCommand => new(Transfer, Console, NashaOptions);

        public async Task SaveAsync(string key, JsonNode value)
        {
            Result<SettingState> state = await Service.GetAsync(SettingsCommands.OwnerRoles, key, None);
            Result<SettingState> saved = await Service.SaveAsync(new SettingsEdit("test", SettingsCommands.OwnerRoles, key, state.Value.ETag) { Confirm = true }, value, None);
            Assert.True(saved.IsSuccess, saved.ToString());
            Mark();
        }

        public async Task<string> ExportTextAsync(bool template = false)
        {
            Result<SettingsExport> exported = await Transfer.ExportAsync(template, "local", None);
            Assert.True(exported.IsSuccess, exported.ToString());
            return exported.Value.Text;
        }

        public async Task<SettingsImportPlan> PlanAsync(string text, bool replace = false)
        {
            Result<SettingsImportPlan> plan = await Transfer.PlanAsync(Transfer.Parse(Encoding.UTF8.GetBytes(text)), replace, None);
            Assert.True(plan.IsSuccess, plan.ToString());
            return plan.Value;
        }

        public async Task<JsonNode?> ValueAsync(string key) => (await Service.GetAsync(SettingsCommands.OwnerRoles, key, None)).Value.Value;

        private int _baseline;

        // The audit entries written since the last Mark (setting up a state writes some too).
        public IEnumerable<AuditEntry> NewEntries => Audit.Entries.Skip(_baseline);

        public void Mark() => _baseline = Audit.Entries.Count;

        public int Applied => NewEntries.Count(entry => entry.Action is AuditActions.SettingUpdate or AuditActions.SettingReset or AuditActions.SettingAlarmUpdate or AuditActions.SettingAlarmReset or AuditActions.SettingZoneUpdate);

        public async Task<Result<SettingsApplyOutcome>> ApplyAsync(SettingsImportPlan plan, bool confirm) =>
            await Transfer.ApplyAsync(plan, new SettingsApplyOptions("test") { Confirm = confirm }, None);
    }

    // Sets "value" of one key (object form), or replaces the entry with the bare value (short form); adds the entry where the catalog puts it.
    private static string With(string text, string key, JsonNode? value, bool shortForm = false)
    {
        JsonObject root = JsonNode.Parse(text)!.AsObject();
        SettingsCatalog.TryGet(key, out SettingDefinition? definition);
        string areaName = definition?.Area ?? "general";
        string sectionName = definition?.Section ?? "The boat";
        JsonObject areas = root["areas"]!.AsObject();
        JsonObject area = areas[areaName] as JsonObject ?? new JsonObject();
        areas[areaName] = area;
        JsonObject section = area[sectionName] as JsonObject ?? new JsonObject();
        area[sectionName] = section;
        if (shortForm)
        {
            section[key] = value;
        }
        else
        {
            JsonObject entry = section[key] as JsonObject ?? new JsonObject();
            entry["value"] = value;
            section[key] = entry;
        }

        return root.ToJsonString();
    }

    private static string Without(string text, string key)
    {
        JsonObject root = JsonNode.Parse(text)!.AsObject();
        foreach (JsonObject section in root["areas"]!.AsObject().SelectMany(area => area.Value!.AsObject().Select(pair => pair.Value!.AsObject())))
        {
            section.Remove(key);
        }

        return root.ToJsonString();
    }

    private static string InWrongSection(string text)
    {
        JsonObject root = JsonNode.Parse(text)!.AsObject();
        JsonObject area = root["areas"]!["public"]!.AsObject();
        string other = area.Select(pair => pair.Key).First(name => name != "When places become public");
        area[other]!.AsObject()[SettingKeys.PublicDelayMinutes] = 2160;
        area["When places become public"]!.AsObject().Remove(SettingKeys.PublicDelayMinutes);
        return root.ToJsonString();
    }

    // A typo inside an entry must not turn into "no value in the file".
    private static string WithTypo(string text)
    {
        JsonNode root = JsonNode.Parse(text)!;
        root["areas"]!["public"]!["When places become public"]![SettingKeys.PublicDelayMinutes]!.AsObject()["valeu"] = 2160;
        return root.ToJsonString();
    }

    private static JsonNode Json(string text) => JsonNode.Parse(text)!;

    private static string Output(Rig rig) => rig.Console.OutWriter.ToString();

    // ---- The file

    [Fact]
    public async Task TheFileIsIndentedOrderedLfWithNoBomAndEndsWithOneNewline()
    {
        Rig rig = new();
        string path = Path.Combine(Path.GetTempPath(), $"nasha-{Guid.NewGuid():N}.json");
        try
        {
            Result written = await rig.ExportCommand.RunAsync(path, template: false, None);
            Assert.True(written.IsSuccess, written.ToString());

            byte[] bytes = await File.ReadAllBytesAsync(path, None);
            Assert.False(bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble));
            string text = Encoding.UTF8.GetString(bytes);
            Assert.DoesNotContain('\r', text);
            Assert.EndsWith("}\n", text, StringComparison.Ordinal);
            Assert.StartsWith("{\n  \"format\": \"nasha-settings\",\n  \"version\": 1,\n  \"exportedFrom\": \"local\",\n  \"areas\": {\n", text, StringComparison.Ordinal);
            Assert.All(text.Split('\n').Where(line => line.Length > 0), line => Assert.Equal(0, (line.Length - line.TrimStart(' ').Length) % 2));

            // Re-writing the parsed document with the same options gives the identical text: indented, ordered, nothing else.
            JsonSerializerOptions options = new() { WriteIndented = true, IndentSize = 2, NewLine = "\n", Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
            Assert.Equal(text, Json(text).ToJsonString(options) + "\n");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task TheAreasSectionsAndKeysAreWhatTheReferencePrintsForTheSettingsThatCanBeChanged()
    {
        Rig rig = new(alarmsWired: false);
        JsonObject areas = Json(await rig.ExportTextAsync())["areas"]!.AsObject();
        List<(string Area, string Section, string Key)> exported = [.. areas.SelectMany(area => area.Value!.AsObject().SelectMany(section => section.Value!.AsObject().Select(entry => (area.Key, section.Key, entry.Key))))];

        // The reference prints "## <area label>", "### <section>" and one row per key, in the order the file uses.
        List<(string Area, string Section, string Key)> reference = new();
        string areaLabel = string.Empty;
        string sectionName = string.Empty;
        foreach (string line in SettingsReference.Render(SettingsCatalog.All).Split('\n'))
        {
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                areaLabel = line[3..];
            }
            else if (line.StartsWith("### ", StringComparison.Ordinal))
            {
                sectionName = line[4..];
            }
            else if (line.StartsWith("| <a id=", StringComparison.Ordinal) && line.Split('`') is [_, string key, ..] && SettingsCatalog.TryGet(key, out SettingDefinition? definition) && definition.IsEditable)
            {
                reference.Add((Enum.GetValues<SettingCategory>().Single(category => category.Label() == areaLabel).ToSlug(), sectionName, key));
            }
        }

        Assert.NotEmpty(exported);
        Assert.Equal(reference, exported);
        Assert.Equal(SettingsCatalog.All.Count(setting => setting.IsEditable), exported.Count);
    }

    [Fact]
    public async Task ARowThatIsNotWiredOrNotAValueIsSkippedAndCounted()
    {
        Rig rig = new(alarmsWired: false);
        Result<SettingsExport> exported = await rig.Transfer.ExportAsync(false, "local", None);

        Assert.Equal(SettingsCatalog.All.Count, exported.Value.Exported + exported.Value.Skipped);
        Assert.True(exported.Value.Skipped > 0);
        // The wind threshold is still Coming soon; recipients and the escalation time are wired now (open item 40).
        Assert.DoesNotContain(SettingKeys.AlertWindKnots, exported.Value.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ATemplateHoldsTheDefaultsAndACurrentExportHoldsTheStoredValues()
    {
        Rig rig = new();
        await rig.SaveAsync(SettingKeys.PublicDelayMinutes, JsonValue.Create(2160)!);

        JsonNode current = Json(await rig.ExportTextAsync())["areas"]!["public"]!["When places become public"]![SettingKeys.PublicDelayMinutes]!;
        JsonNode template = Json(await rig.ExportTextAsync(template: true))["areas"]!["public"]!["When places become public"]![SettingKeys.PublicDelayMinutes]!;

        Assert.Equal(2160, current["value"]!.GetValue<int>());
        Assert.Equal(1440, template["value"]!.GetValue<int>());
        Assert.Equal(1440, current["default"]!.GetValue<int>());
    }

    [Fact]
    public async Task ExportThenImportIsNoChangeForTheWholeCatalogEmptyOrFilled()
    {
        Rig rig = new();
        SettingsImportPlan fresh = await rig.PlanAsync(await rig.ExportTextAsync());
        Assert.Empty(fresh.Problems);
        Assert.Equal(0, fresh.Changed);

        await rig.SaveAsync(SettingKeys.PublicDelayMinutes, JsonValue.Create(2160)!);
        await rig.SaveAsync(SettingKeys.PublicPrivacyZones, Json("[{\"name\":\"Test zone\",\"lat\":10.0,\"lon\":20.0,\"radiusNm\":5}]"));
        await rig.SaveAsync(Recipients, Json("[\"00000000-0000-4000-8000-000000000001\",\"00000000-0000-4000-8000-000000000002\"]"));
        SettingsImportPlan filled = await rig.PlanAsync(await rig.ExportTextAsync());
        Assert.Empty(filled.Problems);
        Assert.Equal(0, filled.Changed);
        Assert.Equal(0, filled.NeedingConfirmation);

        // And a template of the defaults is "no change" on an empty store.
        Assert.Equal(0, (await new Rig().PlanAsync(await new Rig().ExportTextAsync(template: true))).Changed);
    }

    [Fact]
    public async Task TheShortAndTheObjectFormBothImport()
    {
        Rig rig = new();
        string text = await rig.ExportTextAsync();
        text = With(text, SettingKeys.PublicDelayMinutes, JsonValue.Create(2160));
        text = With(text, Page, JsonValue.Create(55), shortForm: true);

        SettingsImportPlan plan = await rig.PlanAsync(text);

        Assert.Empty(plan.Problems);
        Assert.Equal(2, plan.Changed);
        Assert.Equal(0, plan.NeedingConfirmation);
    }

    // ---- Refusals: each leaves the store and the audit log untouched

    public static TheoryData<string> BadFiles() => new()
    {
        "unknown key",
        "wrong section",
        "version 2",
        "not json",
        "oversize",
        "coming soon",
        "read only",
        "fact",
        "wrong type",
        "out of range",
        "unknown area",
        "unknown property",
        "duplicate",
        "unknown top level",
    };

    [Theory]
    [MemberData(nameof(BadFiles))]
    public async Task AnInvalidFileIsRefusedWholeAndNothingIsWritten(string kind)
    {
        Rig rig = new(alarmsWired: false);
        string good = await rig.ExportTextAsync();
        string text = kind switch
        {
            "unknown key" => With(good, "Nasha:Logbook:NoSuchSetting", JsonValue.Create(1), shortForm: true),
            "wrong section" => InWrongSection(good),
            "version 2" => good.Replace("\"version\": 1", "\"version\": 2", StringComparison.Ordinal),
            "not json" => "this is not json {",
            "oversize" => good + new string(' ', SettingsFile.MaxImportBytes),
            "coming soon" => With(good, SettingsCatalog.All.First(setting => setting.Kind == SettingKind.Value && !setting.Wired && !setting.ReadOnly).Key, JsonValue.Create(1)),
            "read only" => With(good, SettingsCatalog.All.First(setting => setting.ReadOnly).Key, JsonValue.Create("x")),
            "fact" => With(good, SettingsCatalog.All.First(setting => setting.Kind == SettingKind.Fact).Key, JsonValue.Create("x")),
            "wrong type" => With(good, SettingKeys.PublicDelayMinutes, JsonValue.Create("soon")),
            "out of range" => With(good, SettingKeys.PublicHoldBackNm, JsonValue.Create(100000)),
            "unknown area" => good.Replace("\"public\":", "\"nowhere\":", StringComparison.Ordinal),
            "unknown property" => WithTypo(good),
            "duplicate" => "{\"format\":\"nasha-settings\",\"version\":1,\"areas\":{},\"areas\":{}}",
            _ => good.Replace("\"exportedFrom\"", "\"exportedFrm\"", StringComparison.Ordinal),
        };
        SettingsImportPlan plan = await rig.PlanAsync(text);

        Assert.NotEmpty(plan.Problems);
        Result<SettingsApplyOutcome> applied = await rig.ApplyAsync(plan, confirm: true);
        Assert.True(applied.IsFailure);
        Assert.Empty(rig.NewEntries);
        Assert.Equal(1440, (await rig.ValueAsync(SettingKeys.PublicDelayMinutes))!.GetValue<int>());
    }

    [Fact]
    public async Task OneBadEntryRefusesTheGoodOnesToo()
    {
        Rig rig = new();
        string text = With(await rig.ExportTextAsync(), Page, JsonValue.Create(55));
        text = With(text, SettingKeys.PublicHoldBackNm, JsonValue.Create(-1));

        Result run = await RunImportAsync(rig, text, apply: true, confirm: true);

        Assert.True(run.IsFailure);
        Assert.NotEqual(55, (await rig.ValueAsync(Page))!.GetValue<int>());
        Assert.Empty(rig.NewEntries);
    }

    [Fact]
    public async Task AValueIsNeverEchoedInAProblem()
    {
        Rig rig = new();
        string text = With(await rig.ExportTextAsync(), SettingKeys.PublicHoldBackNm, JsonValue.Create("secret-123-value"));

        await RunImportAsync(rig, text, apply: false, confirm: false);

        Assert.DoesNotContain("secret-123", Output(rig), StringComparison.Ordinal);
        Assert.Contains(SettingKeys.PublicHoldBackNm, Output(rig), StringComparison.Ordinal);
    }

    // ---- Confirmation: the same rules as "set"

    [Fact]
    public async Task AnAlarmChangeNeedsConfirmAndConfirmLetsItThrough()
    {
        Rig rig = new();
        string text = With(await rig.ExportTextAsync(), SettingKeys.AlertWindKnots, JsonValue.Create(35));
        SettingsImportPlan plan = await rig.PlanAsync(text);

        Assert.Equal(1, plan.NeedingConfirmation);
        Assert.True((await rig.ApplyAsync(plan, confirm: false)).IsFailure);
        Assert.Empty(rig.NewEntries);

        Assert.True((await rig.ApplyAsync(plan, confirm: true)).IsSuccess);
        Assert.Equal(35, (await rig.ValueAsync(SettingKeys.AlertWindKnots))!.GetValue<decimal>());
        Assert.Contains(rig.NewEntries, entry => entry.Action == AuditActions.SettingAlarmUpdate);
    }

    [Fact]
    public async Task LoweringTheDelayAndSettingItToZeroNeedConfirmButRaisingItDoesNot()
    {
        Rig rig = new();
        await rig.SaveAsync(SettingKeys.PublicDelayMinutes, JsonValue.Create(2160)!);
        string good = await rig.ExportTextAsync();

        Assert.Equal(0, (await rig.PlanAsync(With(good, SettingKeys.PublicDelayMinutes, JsonValue.Create(2880)))).NeedingConfirmation);
        Assert.Equal(1, (await rig.PlanAsync(With(good, SettingKeys.PublicDelayMinutes, JsonValue.Create(1500)))).NeedingConfirmation);
        SettingsImportPlan zero = await rig.PlanAsync(With(good, SettingKeys.PublicDelayMinutes, JsonValue.Create(0)));
        Assert.Equal(1, zero.NeedingConfirmation);
        Assert.True((await rig.ApplyAsync(zero, confirm: false)).IsFailure);
        Assert.True((await rig.ApplyAsync(zero, confirm: true)).IsSuccess);
        Assert.Equal(0, (await rig.ValueAsync(SettingKeys.PublicDelayMinutes))!.GetValue<int>());
    }

    [Fact]
    public async Task SettingTheHoldBackToZeroNeedsConfirm()
    {
        Rig rig = new();
        SettingsImportPlan plan = await rig.PlanAsync(With(await rig.ExportTextAsync(), SettingKeys.PublicHoldBackNm, JsonValue.Create(0)));

        Assert.Equal(1, plan.NeedingConfirmation);
        Assert.True((await rig.ApplyAsync(plan, confirm: false)).IsFailure);
    }

    [Fact]
    public async Task ShrinkingOrRemovingAZoneNeedsConfirmAndAddingOneDoesNot()
    {
        Rig rig = new();
        await rig.SaveAsync(SettingKeys.PublicPrivacyZones, Json("[{\"name\":\"Test zone\",\"lat\":10.0,\"lon\":20.0,\"radiusNm\":25}]"));
        string good = await rig.ExportTextAsync();

        SettingsImportPlan shrink = await rig.PlanAsync(With(good, SettingKeys.PublicPrivacyZones, Json("[{\"name\":\"Test zone\",\"lat\":10.0,\"lon\":20.0,\"radiusNm\":10}]")));
        SettingsImportPlan remove = await rig.PlanAsync(With(good, SettingKeys.PublicPrivacyZones, Json("[]")));
        SettingsImportPlan add = await rig.PlanAsync(With(good, SettingKeys.PublicPrivacyZones, Json("[{\"name\":\"Test zone\",\"lat\":10.0,\"lon\":20.0,\"radiusNm\":25},{\"name\":\"Other\",\"lat\":11.0,\"lon\":21.0,\"radiusNm\":5}]")));

        Assert.Equal(1, shrink.NeedingConfirmation);
        Assert.Equal(1, remove.NeedingConfirmation);
        Assert.Equal(0, add.NeedingConfirmation);
        Assert.True((await rig.ApplyAsync(shrink, confirm: false)).IsFailure);
        Assert.True((await rig.ApplyAsync(shrink, confirm: true)).IsSuccess);
    }

    // ---- Alarm recipients

    [Fact]
    public async Task ChangingRecipientsNeedsConfirmAnEmptyListIsRefusedAndAnUnsetListRoundTrips()
    {
        Rig rig = new();
        string unset = await rig.ExportTextAsync();
        Assert.Equal(0, (await rig.PlanAsync(unset)).Changed);

        SettingsImportPlan set = await rig.PlanAsync(With(unset, Recipients, Json("[\"00000000-0000-4000-8000-000000000001\"]")));
        Assert.Equal(1, set.NeedingConfirmation);
        Assert.True((await rig.ApplyAsync(set, confirm: false)).IsFailure);
        Assert.True((await rig.ApplyAsync(set, confirm: true)).IsSuccess);

        SettingsImportPlan empty = await rig.PlanAsync(With(await rig.ExportTextAsync(), Recipients, Json("[]")));
        Assert.Contains(empty.Problems, problem => problem.Key == Recipients);
        Assert.Equal("00000000-0000-4000-8000-000000000001", (await rig.ValueAsync(Recipients))![0]!.GetValue<string>());

        SettingsImportPlan invalid = await rig.PlanAsync(With(await rig.ExportTextAsync(), Recipients, Json("[\"not an address\"]")));
        Assert.Contains(invalid.Problems, problem => problem.Key == Recipients);
    }

    [Fact]
    public async Task ReplaceNeverResetsAnAlarmOrAlertSettingAndListsItAsKept()
    {
        Rig rig = new();
        await rig.SaveAsync(Recipients, Json("[\"00000000-0000-4000-8000-000000000001\"]"));
        await rig.SaveAsync(SettingKeys.AlertWindKnots, JsonValue.Create(35)!);
        await rig.SaveAsync("Nasha:Alerts:QuietHours", JsonValue.Create(false)!);
        string text = Without(Without(Without(await rig.ExportTextAsync(), Recipients), SettingKeys.AlertWindKnots), "Nasha:Alerts:QuietHours");

        SettingsImportPlan plan = await rig.PlanAsync(text, replace: true);

        Assert.Equal(3, plan.Entries.Count(entry => entry.Action == ImportAction.Kept && entry.Definition.Category == SettingCategory.AlertsAndDevices));
        Assert.DoesNotContain(plan.Entries, entry => entry.Action == ImportAction.Reset && entry.Definition.Category == SettingCategory.AlertsAndDevices);
        Assert.True((await rig.ApplyAsync(plan, confirm: true)).IsSuccess);
        Assert.Equal(35, (await rig.ValueAsync(SettingKeys.AlertWindKnots))!.GetValue<decimal>());
        Assert.Equal("00000000-0000-4000-8000-000000000001", (await rig.ValueAsync(Recipients))![0]!.GetValue<string>());
        Assert.False((await rig.ValueAsync("Nasha:Alerts:QuietHours"))!.GetValue<bool>());
    }

    [Fact]
    public async Task ReplaceResetsTheOtherAbsentKeysAndNeedsConfirm()
    {
        Rig rig = new();
        await rig.SaveAsync(Page, JsonValue.Create(55)!);
        await rig.SaveAsync(OtherKey, JsonValue.Create(5)!);
        string text = Without(Without(await rig.ExportTextAsync(), Page), OtherKey);

        SettingsImportPlan keep = await rig.PlanAsync(text);
        Assert.Equal(0, keep.Changed);

        SettingsImportPlan plan = await rig.PlanAsync(text, replace: true);
        Assert.Equal(2, plan.Changed);
        Assert.Equal(2, plan.Entries.Count(entry => entry.Action == ImportAction.Reset));
        Assert.True((await rig.ApplyAsync(plan, confirm: false)).IsFailure);
        Assert.Equal(55, (await rig.ValueAsync(Page))!.GetValue<int>());

        Assert.True((await rig.ApplyAsync(plan, confirm: true)).IsSuccess);
        Assert.Equal(SettingsCatalog.All.Single(setting => setting.Key == Page).Default!.GetValue<int>(), (await rig.ValueAsync(Page))!.GetValue<int>());
        Assert.Equal(SegmentOptions.DefaultMinLegGpsFixes, (await rig.ValueAsync(OtherKey))!.GetValue<int>());
    }

    // ---- --replace keeps the privacy settings (#52)

    private const string Skeleton = "{\"format\":\"nasha-settings\",\"version\":1,\"exportedFrom\":\"local\",\"areas\":{}}";

    private const string ZoneA = "[{\"name\":\"Test zone\",\"lat\":10.0,\"lon\":20.0,\"radiusNm\":25}]";

    private static async Task<Rig> PrivacyRigAsync()
    {
        Rig rig = new();
        await rig.SaveAsync(SettingKeys.PublicPrivacyZones, Json(ZoneA));
        await rig.SaveAsync(SettingKeys.PublicDelayMinutes, JsonValue.Create(2160)!);
        await rig.SaveAsync(SettingKeys.PublicHoldBackNm, JsonValue.Create(40)!);
        return rig;
    }

    [Fact]
    public async Task ReplaceWithAFileOfOneUnrelatedKeyKeepsTheZonesTheDelayAndTheHoldBack()
    {
        Rig rig = await PrivacyRigAsync();

        SettingsImportPlan plan = await rig.PlanAsync(With(Skeleton, Page, JsonValue.Create(55)), replace: true);

        foreach (string key in new[] { SettingKeys.PublicPrivacyZones, SettingKeys.PublicDelayMinutes, SettingKeys.PublicHoldBackNm })
        {
            Assert.Equal(ImportAction.Kept, plan.Entries.Single(entry => entry.Definition.Key == key).Action);
        }

        Assert.DoesNotContain(plan.Entries, entry => entry.Action == ImportAction.Reset && entry.Definition.Category == SettingCategory.PublicAndPrivacy);
        Assert.True((await rig.ApplyAsync(plan, confirm: true)).IsSuccess);
        Assert.Single((JsonArray)(await rig.ValueAsync(SettingKeys.PublicPrivacyZones))!);
        Assert.Equal(2160, (await rig.ValueAsync(SettingKeys.PublicDelayMinutes))!.GetValue<int>());
        Assert.Equal(40, (await rig.ValueAsync(SettingKeys.PublicHoldBackNm))!.GetValue<decimal>());
        Assert.Equal(55, (await rig.ValueAsync(Page))!.GetValue<int>());
    }

    [Fact]
    public async Task ReplaceChangesAPrivacyKeyOnlyWhenTheFileNamesIt()
    {
        Rig rig = await PrivacyRigAsync();
        string text = With(With(Skeleton, SettingKeys.PublicDelayMinutes, JsonValue.Create(3000)), SettingKeys.PublicPrivacyZones, Json("[]"));

        SettingsImportPlan plan = await rig.PlanAsync(text, replace: true);

        Assert.Equal(ImportAction.Change, plan.Entries.Single(entry => entry.Definition.Key == SettingKeys.PublicDelayMinutes).Action);
        PlannedEntry zones = plan.Entries.Single(entry => entry.Definition.Key == SettingKeys.PublicPrivacyZones);
        Assert.Equal(ImportAction.Change, zones.Action);
        Assert.True(zones.NeedsConfirmation);
        Assert.Equal(ImportAction.Kept, plan.Entries.Single(entry => entry.Definition.Key == SettingKeys.PublicHoldBackNm).Action);
        Assert.True((await rig.ApplyAsync(plan, confirm: false)).IsFailure);
        Assert.True((await rig.ApplyAsync(plan, confirm: true)).IsSuccess);
        Assert.Equal(3000, (await rig.ValueAsync(SettingKeys.PublicDelayMinutes))!.GetValue<int>());
        Assert.Empty((JsonArray)(await rig.ValueAsync(SettingKeys.PublicPrivacyZones))!);
        Assert.Equal(40, (await rig.ValueAsync(SettingKeys.PublicHoldBackNm))!.GetValue<decimal>());
    }

    [Fact]
    public async Task ANamedPrivacyKeyAtItsDefaultIsAChangeAndAnOmittedOneAtItsDefaultIsStillKept()
    {
        Rig rig = await PrivacyRigAsync();
        JsonNode? delayDefault = SettingsCatalog.All.Single(setting => setting.Key == SettingKeys.PublicDelayMinutes).Default;

        SettingsImportPlan named = await rig.PlanAsync(With(Skeleton, SettingKeys.PublicDelayMinutes, delayDefault!.DeepClone()), replace: true);
        PlannedEntry delay = named.Entries.Single(entry => entry.Definition.Key == SettingKeys.PublicDelayMinutes);
        Assert.Equal(ImportAction.Change, delay.Action);

        Rig fresh = new();
        SettingsImportPlan omitted = await fresh.PlanAsync(Skeleton, replace: true);
        Assert.Equal(ImportAction.Kept, omitted.Entries.Single(entry => entry.Definition.Key == SettingKeys.PublicDelayMinutes).Action);
        Assert.Equal(0, omitted.Changed);
    }

    [Fact]
    public async Task NamingTheDelayAtZeroStillNeedsConfirmUnderReplaceToo()
    {
        Rig rig = await PrivacyRigAsync();

        SettingsImportPlan plan = await rig.PlanAsync(With(Skeleton, SettingKeys.PublicDelayMinutes, JsonValue.Create(0)), replace: true);

        Assert.True(plan.Entries.Single(entry => entry.Definition.Key == SettingKeys.PublicDelayMinutes).NeedsConfirmation);
        Assert.Equal(1, plan.NeedingConfirmation);
        Assert.True((await rig.ApplyAsync(plan, confirm: false)).IsFailure);
        Assert.Equal(2160, (await rig.ValueAsync(SettingKeys.PublicDelayMinutes))!.GetValue<int>());

        // Without --replace the same rule holds, and nothing else is touched.
        SettingsImportPlan alone = await rig.PlanAsync(With(Skeleton, SettingKeys.PublicDelayMinutes, JsonValue.Create(0)));
        Assert.Equal(1, alone.NeedingConfirmation);
        Assert.True((await rig.ApplyAsync(alone, confirm: false)).IsFailure);
    }

    [Fact]
    public async Task TheDryRunNamesTheKeysReplaceKeepsAndWhy()
    {
        Rig rig = await PrivacyRigAsync();

        Result dry = await RunImportAsync(rig, With(Skeleton, Page, JsonValue.Create(55)), apply: false, confirm: false, replace: true);

        Assert.True(dry.IsSuccess, dry.ToString());
        Assert.Contains($"kept     {SettingKeys.PublicDelayMinutes}: alarm or privacy setting", Output(rig), StringComparison.Ordinal);
        Assert.Contains($"kept     {SettingKeys.PublicPrivacyZones}: ", Output(rig), StringComparison.Ordinal);
        Assert.Contains($"kept     {SettingKeys.PublicHoldBackNm}: ", Output(rig), StringComparison.Ordinal);
        Assert.Contains("--replace keeps the ", Output(rig), StringComparison.Ordinal);
        Assert.Contains("only naming it in the file changes it", Output(rig), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnEntryNamedWithoutAValueIsRefusedAndNeverResetUnderReplace()
    {
        Rig rig = new();
        await rig.SaveAsync(Page, JsonValue.Create(55)!);
        JsonObject root = JsonNode.Parse(With(Skeleton, Page, JsonValue.Create(10)))!.AsObject();
        SettingDefinition page = SettingsCatalog.All.Single(setting => setting.Key == Page);
        JsonObject entry = root["areas"]![page.Area]![page.Section]![Page]!.AsObject();
        entry.Remove("value");
        entry["label"] = "Planned page size";

        SettingsImportPlan plan = await rig.PlanAsync(root.ToJsonString(), replace: true);

        Assert.Contains(plan.Problems, problem => problem.Key == Page);
        Assert.True((await rig.ApplyAsync(plan, confirm: true)).IsFailure);
        Assert.Equal(55, (await rig.ValueAsync(Page))!.GetValue<int>());
    }

    // ---- Write order (#53 item 3)

    [Fact]
    public async Task ApplyWritesTheTighteningChangesBeforeTheLooseningOnes()
    {
        Rig rig = await PrivacyRigAsync();
        string text = With(Skeleton, SettingKeys.PublicDelayMinutes, JsonValue.Create(1500));
        text = With(text, SettingKeys.PublicPrivacyZones, Json("[{\"name\":\"Test zone\",\"lat\":10.0,\"lon\":20.0,\"radiusNm\":25},{\"name\":\"Other\",\"lat\":11.0,\"lon\":21.0,\"radiusNm\":5}]"));
        text = With(text, SettingKeys.PublicHoldBackNm, JsonValue.Create(60));
        text = With(text, Page, JsonValue.Create(55));
        SettingsImportPlan plan = await rig.PlanAsync(text);
        rig.Mark();

        Assert.True((await rig.ApplyAsync(plan, confirm: true)).IsSuccess);

        List<string> order = [.. rig.NewEntries.Where(entry => entry.Action == AuditActions.SettingIntent).Select(entry => entry.TargetId)];
        Assert.Equal(4, order.Count);
        int zones = order.FindIndex(key => key.EndsWith(SettingKeys.PublicPrivacyZones, StringComparison.Ordinal));
        int holdBack = order.FindIndex(key => key.EndsWith(SettingKeys.PublicHoldBackNm, StringComparison.Ordinal));
        int delay = order.FindIndex(key => key.EndsWith(SettingKeys.PublicDelayMinutes, StringComparison.Ordinal));
        int page = order.FindIndex(key => key.EndsWith(Page, StringComparison.Ordinal));
        Assert.True(Math.Max(zones, holdBack) < Math.Min(delay, page), string.Join(", ", order));
    }

    [Fact]
    public async Task OnlyAStricterPrivacyChangeCountsAsTightening()
    {
        Rig rig = await PrivacyRigAsync();
        string longer = With(Skeleton, SettingKeys.PublicDelayMinutes, JsonValue.Create(3000));
        string shorter = With(Skeleton, SettingKeys.PublicDelayMinutes, JsonValue.Create(1500));
        string shrunk = With(Skeleton, SettingKeys.PublicPrivacyZones, Json("[{\"name\":\"Test zone\",\"lat\":10.0,\"lon\":20.0,\"radiusNm\":5}]"));
        string grown = With(Skeleton, SettingKeys.PublicPrivacyZones, Json("[{\"name\":\"Test zone\",\"lat\":10.0,\"lon\":20.0,\"radiusNm\":30}]"));
        string alarm = With(Skeleton, Recipients, Json("[\"00000000-0000-4000-8000-000000000001\"]"));

        Assert.True(SettingsTransfer.IsTightening((await rig.PlanAsync(longer)).Entries.Single(entry => entry.Action == ImportAction.Change)));
        Assert.False(SettingsTransfer.IsTightening((await rig.PlanAsync(shorter)).Entries.Single(entry => entry.Action == ImportAction.Change)));
        Assert.False(SettingsTransfer.IsTightening((await rig.PlanAsync(shrunk)).Entries.Single(entry => entry.Action == ImportAction.Change)));
        Assert.True(SettingsTransfer.IsTightening((await rig.PlanAsync(grown)).Entries.Single(entry => entry.Action == ImportAction.Change)));
        Assert.False(SettingsTransfer.IsTightening((await rig.PlanAsync(alarm)).Entries.Single(entry => entry.Action == ImportAction.Change)));
        Assert.False(SettingsTransfer.IsTightening((await rig.PlanAsync(With(Skeleton, Page, JsonValue.Create(55)))).Entries.Single(entry => entry.Action == ImportAction.Change)));
    }

    [Fact]
    public async Task ANonZeroHoldBackDecreaseIsLooseningAndIsWrittenAfterAnAddedZone()
    {
        Rig rig = await PrivacyRigAsync();
        string text = With(Skeleton, SettingKeys.PublicHoldBackNm, JsonValue.Create(10));
        text = With(text, SettingKeys.PublicPrivacyZones, Json("[{\"name\":\"Test zone\",\"lat\":10.0,\"lon\":20.0,\"radiusNm\":25},{\"name\":\"Other\",\"lat\":11.0,\"lon\":21.0,\"radiusNm\":5}]"));
        SettingsImportPlan plan = await rig.PlanAsync(text);
        PlannedEntry holdBack = plan.Entries.Single(entry => entry.Definition.Key == SettingKeys.PublicHoldBackNm);
        Assert.False(holdBack.NeedsConfirmation);
        Assert.False(SettingsTransfer.IsTightening(holdBack));
        rig.Mark();

        Assert.True((await rig.ApplyAsync(plan, confirm: false)).IsSuccess);

        List<string> order = [.. rig.NewEntries.Where(entry => entry.Action == AuditActions.SettingIntent).Select(entry => entry.TargetId)];
        Assert.EndsWith(SettingKeys.PublicPrivacyZones, order[0], StringComparison.Ordinal);
        Assert.EndsWith(SettingKeys.PublicHoldBackNm, order[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task AHoldBackIncreaseIsTighteningAndAnEqualValueIsNotWritten()
    {
        Rig rig = await PrivacyRigAsync();

        SettingsImportPlan up = await rig.PlanAsync(With(Skeleton, SettingKeys.PublicHoldBackNm, JsonValue.Create(60)));
        SettingsImportPlan same = await rig.PlanAsync(With(Skeleton, SettingKeys.PublicHoldBackNm, JsonValue.Create(40)));

        Assert.True(SettingsTransfer.IsTightening(up.Entries.Single(entry => entry.Action == ImportAction.Change)));
        Assert.Equal(0, same.Changed);
    }

    // ---- A failure after the store write

    [Fact]
    public async Task AnAuditFailureAfterTheStoreWriteIsReportedAsWrittenWithTheFailureNeverAsNotWritten()
    {
        Rig rig = new();
        string text = With(With(Skeleton, Page, JsonValue.Create(55)), OtherKey, JsonValue.Create(5));
        SettingsImportPlan plan = await rig.PlanAsync(text);
        rig.Flaky.FailOn = entry => entry.Action == AuditActions.SettingUpdate;

        Result<SettingsApplyOutcome> applied = await rig.ApplyAsync(plan, confirm: false);

        Assert.True(applied.IsSuccess);
        SettingsApplyOutcome outcome = applied.Value;
        Assert.NotNull(outcome.Failure);
        Assert.Single(outcome.Written);
        Assert.Contains("IS stored", outcome.Failure.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(outcome.Written[0], outcome.NotWritten);
        Assert.Single(outcome.NotWritten);
        PlannedEntry written = plan.Entries.Single(entry => entry.Definition.Key == outcome.Written[0]);
        Assert.True(SettingsCodec.SameValue(written.After, (await rig.Service.ReadStoredAsync(written.Definition, None)).Value));
    }

    // ---- Environment mismatch (#53 item 2)

    private static string WithOrigin(string text, string? origin)
    {
        JsonObject root = JsonNode.Parse(text)!.AsObject();
        root.Remove("exportedFrom");
        if (origin is not null)
        {
            root["exportedFrom"] = origin;
        }

        return root.ToJsonString();
    }

    [Fact]
    public async Task AFileFromAnotherEnvironmentWarnsInTheDryRunAndIsRefusedOnApplyWithoutConfirm()
    {
        Rig rig = new();
        string text = WithOrigin(With(await rig.ExportTextAsync(), Page, JsonValue.Create(55)), "prod");

        Result dry = await RunImportAsync(rig, text, apply: false, confirm: false);
        Assert.True(dry.IsSuccess, dry.ToString());
        Assert.Contains("warning  The file was exported from \"prod\" but this run is --env local.", Output(rig), StringComparison.Ordinal);
        Assert.Contains("needs --confirm because of the environment warning", Output(rig), StringComparison.Ordinal);

        Result refused = await RunImportAsync(rig, text, apply: true, confirm: false);
        Assert.Equal(ErrorKind.Validation, refused.Error!.Kind);
        Assert.Contains("--apply is refused unless --confirm is given", refused.Error.Message, StringComparison.Ordinal);
        Assert.NotEqual(55, (await rig.ValueAsync(Page))!.GetValue<int>());

        Assert.True((await RunImportAsync(rig, text, apply: true, confirm: true)).IsSuccess);
        Assert.Equal(55, (await rig.ValueAsync(Page))!.GetValue<int>());
    }

    [Fact]
    public async Task AProdRunRefusesALocalFileUnlessConfirmed()
    {
        Rig prod = new(environment: NashaEnvironment.Prod, owner: "00000000-0000-4000-8000-00000000d001");
        string text = WithOrigin(With(await prod.ExportTextAsync(), Page, JsonValue.Create(55)), "local");

        Result refused = await RunImportAsync(prod, text, apply: true, confirm: false);

        Assert.Equal(ErrorKind.Validation, refused.Error!.Kind);
        Assert.Empty(prod.NewEntries);
        Assert.True((await RunImportAsync(prod, text, apply: true, confirm: true)).IsSuccess);
    }

    [Theory]
    [InlineData("local")]
    [InlineData(" LOCAL ")]
    [InlineData(null)]
    public async Task AFileFromThisEnvironmentOrWithNoOriginNeedsNoConfirm(string? origin)
    {
        Rig rig = new();
        string text = WithOrigin(With(await rig.ExportTextAsync(), Page, JsonValue.Create(55)), origin);

        Result applied = await RunImportAsync(rig, text, apply: true, confirm: false);

        Assert.True(applied.IsSuccess, applied.ToString());
        Assert.DoesNotContain("warning", Output(rig), StringComparison.Ordinal);
        Assert.Equal(55, (await rig.ValueAsync(Page))!.GetValue<int>());
    }

    // ---- Links (#53 item 1)

    private static string TempFolder()
    {
        string folder = Path.Combine(Path.GetTempPath(), $"nasha-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        return folder;
    }

    [Fact]
    public async Task AFolderThatLinksIntoTheRepositoryIsRefusedForExportAndImport()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Rig rig = new();
        string folder = TempFolder();
        string repoRoot = FindRepositoryRoot();
        string link = Path.Combine(folder, "linked");
        try
        {
            Directory.CreateSymbolicLink(link, repoRoot);
            string viaLink = Path.Combine(link, "settings-test-must-not-exist.json");

            Assert.True(SettingsFilePaths.IsInRepository(viaLink));
            Result export = await rig.ExportCommand.RunAsync(viaLink, template: true, None);
            Assert.Equal(ErrorKind.Validation, export.Error!.Kind);
            Assert.False(File.Exists(Path.Combine(repoRoot, "settings-test-must-not-exist.json")));

            Result import = await rig.ImportCommand.RunAsync(new SettingsImportRequest(Path.Combine(link, "global.json")), None);
            Assert.Equal(ErrorKind.Validation, import.Error!.Kind);
            Assert.Contains(".nasha-data/", import.Error.Message, StringComparison.Ordinal);

            // ".." after a link steps out of the link's target (the repository), not out of the link's folder.
            Assert.True(SettingsFilePaths.IsInRepository(Path.Combine(link, "Libs", "..", "x.json")));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public async Task ADanglingLinkIntoTheRepositoryIsRefusedAndNothingIsWritten()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Rig rig = new();
        string folder = TempFolder();
        string repoRoot = FindRepositoryRoot();
        string missing = Path.Combine(repoRoot, "settings-test-dangling-must-not-exist.json");
        string link = Path.Combine(folder, "settings.json");
        try
        {
            File.CreateSymbolicLink(link, missing);

            Result export = await rig.ExportCommand.RunAsync(link, template: true, None);

            Assert.Equal(ErrorKind.Validation, export.Error!.Kind);
            Assert.False(File.Exists(missing));
            Assert.True(SettingsFilePaths.IsInRepository(link));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void ALinkToAFolderOutsideTheRepositoryIsAllowed()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string folder = TempFolder();
        string target = TempFolder();
        try
        {
            Directory.CreateSymbolicLink(Path.Combine(folder, "linked"), target);

            Assert.False(SettingsFilePaths.IsInRepository(Path.Combine(folder, "linked", "settings.json")));
        }
        finally
        {
            Directory.Delete(folder, true);
            Directory.Delete(target, true);
        }
    }

    // ---- Output and audit never hold a sensitive value

    [Fact]
    public async Task SensitiveValuesAreCountedNeverShownInTheDiffTheAuditOrTheFile()
    {
        Rig rig = new();
        string text = With(await rig.ExportTextAsync(), Recipients, Json("[\"00000000-0000-4000-8000-000000000001\",\"00000000-0000-4000-8000-000000000003\"]"));
        text = With(text, SettingKeys.PublicPrivacyZones, Json("[{\"name\":\"Test Cove\",\"lat\":10.123456,\"lon\":20.654321,\"radiusNm\":5}]"));
        string path = Path.Combine(Path.GetTempPath(), $"nasha-{Guid.NewGuid():N}.json");
        try
        {
            await File.WriteAllTextAsync(path, text, None);

            Result dry = await rig.ImportCommand.RunAsync(new SettingsImportRequest(path), None);
            Result applied = await rig.ImportCommand.RunAsync(new SettingsImportRequest(path) { Apply = true, Confirm = true }, None);

            Assert.True(dry.IsSuccess, dry.ToString());
            Assert.True(applied.IsSuccess, applied.ToString());
            Assert.Contains("0 entries -> 2 entries, confirmation needed", Output(rig), StringComparison.Ordinal);
            Assert.Contains("0 entries -> 1 entries", Output(rig), StringComparison.Ordinal);
            string everything = Output(rig) + string.Join('\n', rig.NewEntries.SelectMany(entry => entry.ChangedFields.Append(entry.TargetId)));
            foreach (string secret in new[] { "00000000-0000-4000-8000-00000000000", "00000000-0000-4000-8000-00000000000", "10.123456", "20.654321" })
            {
                Assert.DoesNotContain(secret, everything, StringComparison.Ordinal);
            }

            // The audit names a zone by its existing rule; the diff does not.
            Assert.DoesNotContain("Test Cove", Output(rig), StringComparison.Ordinal);

            // Counts only: the same output states the totals.
            Assert.Contains("Totals: 2 changed, ", Output(rig), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task OneAppliedAuditEntryPerRealChangeAndNothingForAnUnchangedKey()
    {
        Rig rig = new();
        string text = With(await rig.ExportTextAsync(), Page, JsonValue.Create(55));
        text = With(text, SettingKeys.PublicHoldBackNm, JsonValue.Create(30));
        SettingsImportPlan plan = await rig.PlanAsync(text);

        Assert.True((await rig.ApplyAsync(plan, confirm: false)).IsSuccess);

        Assert.Equal(2, rig.Applied);
        Assert.Equal(2, rig.NewEntries.Count(entry => entry.Action == AuditActions.SettingIntent));
        Assert.All(rig.NewEntries, entry => Assert.Equal("test", entry.Actor));

        // The same file again changes nothing.
        rig.Mark();
        SettingsImportPlan again = await rig.PlanAsync(text);
        Assert.Equal(0, again.Changed);
        Assert.True((await rig.ApplyAsync(again, confirm: false)).IsSuccess);
        Assert.Empty(rig.NewEntries);
    }

    // ---- Concurrency and partial failure

    [Fact]
    public async Task AKeyChangedSinceThePlanIsRefusedAndTheReportSaysWhatWasAndWasNotWritten()
    {
        Rig rig = new();
        string text = With(await rig.ExportTextAsync(), Page, JsonValue.Create(55));
        text = With(text, SettingKeys.PublicHoldBackNm, JsonValue.Create(30));
        SettingsImportPlan plan = await rig.PlanAsync(text);

        // Someone saves the page size (written after the hold-back, in catalog order) once the plan was made.
        await rig.SaveAsync(Page, JsonValue.Create(40)!);
        Result<SettingsApplyOutcome> applied = await rig.ApplyAsync(plan, confirm: false);

        Assert.True(applied.IsSuccess);
        Assert.Equal([SettingKeys.PublicHoldBackNm], applied.Value.Written);
        Assert.Equal([Page], applied.Value.NotWritten);
        Assert.Equal(ErrorKind.Conflict, applied.Value.Failure!.Kind);
        Assert.Contains("dry run again", applied.Value.Failure.Message, StringComparison.Ordinal);
        Assert.Equal(40, (await rig.ValueAsync(Page))!.GetValue<int>());
        Assert.Equal(30, (await rig.ValueAsync(SettingKeys.PublicHoldBackNm))!.GetValue<decimal>());
    }

    // ---- Paths, permissions and the guard

    [Fact]
    public async Task AFileInsideTheRepositoryIsNeitherWrittenNorRead()
    {
        Rig rig = new();
        string repoRoot = FindRepositoryRoot();
        string inside = Path.Combine(repoRoot, "settings-test-must-not-exist.json");

        Result export = await rig.ExportCommand.RunAsync(inside, template: true, None);
        Assert.Equal(ErrorKind.Validation, export.Error!.Kind);
        Assert.Contains(".nasha-data/", export.Error.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(inside));

        string readable = Path.Combine(repoRoot, "global.json");
        Result import = await rig.ImportCommand.RunAsync(new SettingsImportRequest(readable), None);
        Assert.Equal(ErrorKind.Validation, import.Error!.Kind);
        Assert.Contains(".nasha-data/", import.Error.Message, StringComparison.Ordinal);

        Assert.False(SettingsFilePaths.IsInRepository(Path.Combine(Path.GetTempPath(), "outside.json")));
    }

    [Fact]
    public async Task AnOversizeFileIsRefusedUnread()
    {
        Rig rig = new();
        string path = Path.Combine(Path.GetTempPath(), $"nasha-{Guid.NewGuid():N}.json");
        try
        {
            await File.WriteAllTextAsync(path, new string(' ', SettingsFile.MaxImportBytes + 1), None);

            Result import = await rig.ImportCommand.RunAsync(new SettingsImportRequest(path), None);

            Assert.Equal(ErrorKind.Validation, import.Error!.Kind);
            Assert.Contains("256 KiB", import.Error.Message, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task AnExportIsCreatedForTheOwnerOnlyWhereTheSystemSupportsIt()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Rig rig = new();
        string path = Path.Combine(Path.GetTempPath(), $"nasha-{Guid.NewGuid():N}.json");
        try
        {
            Assert.True((await rig.ExportCommand.RunAsync(path, template: false, None)).IsSuccess);

            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("settings export")]
    [InlineData("settings export --template")]
    [InlineData("settings import --file x.json")]
    [InlineData("settings import --file x.json --replace --confirm")]
    [InlineData("settings import --file x.json --apply")]
    public async Task EveryVerbOnProdNeedsTheOwnerSignInEvenForARead(string commandLine)
    {
        NashaCli cli = new(_ => throw new InvalidOperationException("not built in this test"));
        ParseResult parsed = cli.RootCommand.Parse(commandLine.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        Assert.Empty(parsed.Errors);
        GuardedVerbAction action = Assert.IsType<GuardedVerbAction>(parsed.CommandResult.Command.Action);
        Assert.True(action.WritesFor(parsed));

        // A signed-in identity that is not the owner is refused after the typed word, so nothing is read or written.
        const string owner = "00000000-0000-4000-8000-00000000d001";
        ProductionGuard denying = new(new FakeConsole(true, "prod"), new FakeTokenCredential("00000000-0000-4000-8000-00000000d002"), Options.Create(new ProductionGuardOptions { OwnerObjectId = owner }));
        Result denied = await denying.ConfirmAsync(NashaEnvironment.Prod, action.WritesFor(parsed), None);
        Assert.Equal(ErrorKind.Forbidden, denied.Error!.Kind);
        Assert.Null(denying.VerifiedObjectId);

        ProductionGuard allowing = new(new FakeConsole(true, "prod"), new FakeTokenCredential(owner), Options.Create(new ProductionGuardOptions { OwnerObjectId = owner }));
        Assert.True((await allowing.ConfirmAsync(NashaEnvironment.Prod, action.WritesFor(parsed), None)).IsSuccess);
        Assert.Equal(owner, allowing.VerifiedObjectId);
    }

    [Fact]
    public async Task AProdApplyUsesTheOwnersObjectIdAsTheActorAndFailsLoudlyWithoutOne()
    {
        Rig prod = new(environment: NashaEnvironment.Prod, owner: "00000000-0000-4000-8000-00000000d001");
        string text = WithOrigin(With(await prod.ExportTextAsync(), Page, JsonValue.Create(55)), "prod");
        string path = Path.Combine(Path.GetTempPath(), $"nasha-{Guid.NewGuid():N}.json");
        try
        {
            await File.WriteAllTextAsync(path, text, None);
            Assert.True((await prod.ImportCommand.RunAsync(new SettingsImportRequest(path) { Apply = true }, None)).IsSuccess);
            Assert.All(prod.NewEntries, entry => Assert.Equal("00000000-0000-4000-8000-00000000d001", entry.Actor));

            Rig noOwner = new(environment: NashaEnvironment.Prod, owner: null);
            await Assert.ThrowsAsync<InvalidOperationException>(() => noOwner.ImportCommand.RunAsync(new SettingsImportRequest(path) { Apply = true }, None));
            Assert.Empty(noOwner.NewEntries);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task ADryRunWritesNothing()
    {
        Rig rig = new();
        string path = Path.Combine(Path.GetTempPath(), $"nasha-{Guid.NewGuid():N}.json");
        try
        {
            await File.WriteAllTextAsync(path, With(await rig.ExportTextAsync(), Page, JsonValue.Create(55)), None);

            Assert.True((await rig.ImportCommand.RunAsync(new SettingsImportRequest(path), None)).IsSuccess);

            Assert.Empty(rig.NewEntries);
            Assert.NotEqual(55, (await rig.ValueAsync(Page))!.GetValue<int>());
            Assert.Contains("Nasha:Logbook:PlannedPageSize: ", Output(rig), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static async Task<Result> RunImportAsync(Rig rig, string text, bool apply, bool confirm, bool replace = false)
    {
        string path = Path.Combine(Path.GetTempPath(), $"nasha-{Guid.NewGuid():N}.json");
        try
        {
            await File.WriteAllTextAsync(path, text, None);
            return await rig.ImportCommand.RunAsync(new SettingsImportRequest(path) { Apply = apply, Confirm = confirm, Replace = replace }, None);
        }
        finally
        {
            File.Delete(path);
        }
    }

    // ---- The one allowed folder inside the repository: <repo root>/.nasha-data/ (decision #121)

    // A stand-in repository: global.json and a .git folder mark its root, as in the real one.
    private static string FakeRepository()
    {
        string root = TempFolder();
        File.WriteAllText(Path.Combine(root, "global.json"), "{}");
        Directory.CreateDirectory(Path.Combine(root, ".git"));
        Directory.CreateDirectory(Path.Combine(root, "docs"));
        Directory.CreateDirectory(Path.Combine(root, NashaDataFolder.Name));
        return root;
    }

    [Theory]
    [InlineData(".nasha-data/settings-prod.json")]
    [InlineData(".nasha-data/sub/folder/settings.json")]
    [InlineData(".nasha-data/not-yet-created/settings.json")]
    public void AFileUnderTheDataFolderIsAllowed(string relative)
    {
        string root = FakeRepository();
        try
        {
            Assert.False(SettingsFilePaths.IsInRepository(Path.Combine(root, relative)));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Theory]
    [InlineData("settings.json")]
    [InlineData("global.json")]
    [InlineData("docs/settings.json")]
    [InlineData(".git/settings.json")]
    [InlineData(".nasha-data-x/settings.json")]
    [InlineData(".nasha-datax")]
    [InlineData(".nasha-data")]
    [InlineData(".Nasha-Data/settings.json")]
    [InlineData(".nasha-data/../docs/settings.json")]
    [InlineData(".nasha-data/../settings.json")]
    [InlineData("docs/../settings.json")]
    [InlineData("docs/.nasha-data/settings.json")]
    public void EverythingElseInsideTheRepositoryIsStillRefused(string relative)
    {
        string root = FakeRepository();
        try
        {
            Assert.True(SettingsFilePaths.IsInRepository(Path.Combine(root, relative)));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void AFolderNextToTheRepositoryNamedLikeTheDataFolderIsOutsideIt()
    {
        string root = FakeRepository();
        try
        {
            Assert.False(SettingsFilePaths.IsInRepository(Path.Combine(Path.GetDirectoryName(root)!, NashaDataFolder.Name, "settings.json")));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void LinksAreJudgedByTheirRealPathAndNoneCanReachTheRestOfTheRepository()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string root = FakeRepository();
        string outside = TempFolder();
        try
        {
            string data = Path.Combine(root, NashaDataFolder.Name);
            string docs = Path.Combine(root, "docs");

            // A link inside the data folder that leads to the docs folder, or to a file there.
            Directory.CreateSymbolicLink(Path.Combine(data, "to-docs"), docs);
            File.CreateSymbolicLink(Path.Combine(data, "to-file.json"), Path.Combine(docs, "x.json"));
            Assert.True(SettingsFilePaths.IsInRepository(Path.Combine(data, "to-docs", "settings.json")));
            Assert.True(SettingsFilePaths.IsInRepository(Path.Combine(data, "to-docs", "..", "settings.json")));
            Assert.True(SettingsFilePaths.IsInRepository(Path.Combine(data, "to-file.json")));

            // A link in docs or outside the repository that leads into the data folder is not the data folder by name: refused.
            Directory.CreateSymbolicLink(Path.Combine(docs, "to-data"), data);
            Directory.CreateSymbolicLink(Path.Combine(outside, "to-data"), data);
            Assert.True(SettingsFilePaths.IsInRepository(Path.Combine(docs, "to-data", "settings.json")));
            Assert.True(SettingsFilePaths.IsInRepository(Path.Combine(outside, "to-data", "settings.json")));

            // A link inside the data folder that leaves the repository is refused too (fail closed).
            Directory.CreateSymbolicLink(Path.Combine(data, "to-outside"), outside);
            Assert.True(SettingsFilePaths.IsInRepository(Path.Combine(data, "to-outside", "settings.json")));

            // A link inside the data folder to another place in the data folder stays allowed.
            Directory.CreateDirectory(Path.Combine(data, "real"));
            Directory.CreateSymbolicLink(Path.Combine(data, "alias"), Path.Combine(data, "real"));
            Assert.False(SettingsFilePaths.IsInRepository(Path.Combine(data, "alias", "settings.json")));
        }
        finally
        {
            Directory.Delete(root, true);
            Directory.Delete(outside, true);
        }
    }

    [Theory]
    [InlineData("docs")]
    [InlineData("outside")]
    public void ADataFolderThatIsItselfALinkIsRefused(string target)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string root = Path.Combine(TempFolder(), "repo");
        Directory.CreateDirectory(Path.Combine(root, ".git"));
        Directory.CreateDirectory(Path.Combine(root, "docs"));
        File.WriteAllText(Path.Combine(root, "global.json"), "{}");
        string outside = TempFolder();
        try
        {
            Directory.CreateSymbolicLink(Path.Combine(root, NashaDataFolder.Name), target == "docs" ? Path.Combine(root, "docs") : outside);

            Assert.True(SettingsFilePaths.IsInRepository(Path.Combine(root, NashaDataFolder.Name, "settings.json")));
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(root)!, true);
            Directory.Delete(outside, true);
        }
    }

    [Fact]
    public async Task AnExportAndAnImportInTheDataFolderWorkAndOtherPlacesInTheRepositoryStayRefused()
    {
        Rig rig = new();
        string root = FakeRepository();
        try
        {
            string allowed = Path.Combine(root, NashaDataFolder.Name, "settings-test.json");
            string refused = Path.Combine(root, "docs", "settings-test.json");

            Result export = await rig.ExportCommand.RunAsync(allowed, template: true, None);
            Assert.True(export.IsSuccess, export.ToString());
            Assert.True(File.Exists(allowed));

            Result import = await rig.ImportCommand.RunAsync(new SettingsImportRequest(allowed), None);
            Assert.True(import.IsSuccess, import.ToString());

            Result refusedExport = await rig.ExportCommand.RunAsync(refused, template: true, None);
            Assert.Equal(ErrorKind.Validation, refusedExport.Error!.Kind);
            Assert.False(File.Exists(refused));
            File.Copy(allowed, refused);
            Result refusedImport = await rig.ImportCommand.RunAsync(new SettingsImportRequest(refused), None);
            Assert.Equal(ErrorKind.Validation, refusedImport.Error!.Kind);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void TheDefaultExportPathIsInTheDataFolderOfTheRepositoryAndTheDataFolderIsGitIgnored()
    {
        string repoRoot = FindRepositoryRoot();
        string? defaultPath = SettingsFilePaths.DefaultExportPath(NashaEnvironment.Prod);

        Assert.Equal(Path.Combine(repoRoot, NashaDataFolder.Name, "settings-prod.json"), defaultPath);
        Assert.False(SettingsFilePaths.IsInRepository(defaultPath!));
        // The allowance is safe only because git ignores the folder.
        Assert.Contains(File.ReadAllLines(Path.Combine(repoRoot, ".gitignore")), line => line.Trim() == NashaDataFolder.Name + "/");
    }

    private static string FindRepositoryRoot()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "global.json")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("The test must run inside the repository.");
    }
}
