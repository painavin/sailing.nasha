// Facts about the settings service: saves, the ETag conflict, resets, confirmations, audit entries, role filtering,
// the 30-second cache and the IOptionsMonitor source.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

using NashaLib.Common;
using NashaLib.Settings;
using NashaLib.Tracking;

using Xunit;


namespace NashaLib.Tests;

public sealed class SettingsServiceFacts
{
    private static readonly IReadOnlySet<Role> _owner = new HashSet<Role> { Role.Owner };

    private static readonly IReadOnlySet<Role> _editor = new HashSet<Role> { Role.Editor };

    private readonly InMemorySettingsStore _store = new();

    private readonly InMemoryAuditLog _audit = new();

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero));

    private readonly SettingsReader _reader;

    private readonly SettingsService _service;

    public SettingsServiceFacts()
    {
        _reader = new SettingsReader(_store, _time);
        _service = new SettingsService(_store, _reader, _audit, [], [new FakeTilesSource(["tiles-20261209.pmtiles", "tiles-20261101.pmtiles"])], _time, WiredAlarmCatalog);
    }

    // The alarm rows are Coming soon in the real catalog until something reads them; these facts test their confirm and audit path
    // as they will behave once an alarm state machine reads them and the catalog flips them to wired.
    internal static readonly IReadOnlyList<SettingDefinition> WiredAlarmCatalog =
        [.. SettingsCatalog.All.Select(definition => definition.Confirmation == SettingConfirmation.Always ? definition with { Wired = true } : definition)];

    private IEnumerable<AuditEntry> Applied => _audit.Entries.Where(entry => entry.Action is not (AuditActions.SettingIntent or AuditActions.SettingAborted));

    private static SettingsEdit Edit(string key, string? etag, IReadOnlySet<Role>? roles = null, bool confirm = false) =>
        new("actor-1", roles ?? _owner, key, etag) { Confirm = confirm };

    private async Task<string> ETagAsync(string key) => (await _service.GetAsync(_owner, key, CancellationToken.None)).Value.ETag;

    private async Task<SettingState> SaveAsync(string key, JsonNode? value, bool confirm = false)
    {
        var saved = await _service.SaveAsync(Edit(key, await ETagAsync(key), confirm: confirm), value, CancellationToken.None);
        Assert.True(saved.IsSuccess, saved.ToString());
        return saved.Value;
    }

    private static JsonObject Zone(string name, double lat, double lon, decimal radius = 25m) =>
        new() { ["name"] = name, ["lat"] = lat, ["lon"] = lon, ["radiusNm"] = radius };

    [Fact]
    public async Task AnUnsetSettingReadsItsCatalogDefaultWithTheDefaultETag()
    {
        var state = (await _service.GetAsync(_owner, SettingKeys.PublicDelayMinutes, CancellationToken.None)).Value;
        Assert.True(state.IsDefault);
        Assert.Equal(1440, state.Value!.GetValue<int>());
        Assert.Equal(SettingsCodec.DefaultETag, state.ETag);
    }

    [Fact]
    public async Task ASaveStoresTheValueChangesTheETagAndIsAudited()
    {
        var first = await ETagAsync(SettingKeys.PublicDelayMinutes);
        var saved = await SaveAsync(SettingKeys.PublicDelayMinutes, JsonValue.Create(1800));

        Assert.False(saved.IsDefault);
        Assert.Equal(1800, saved.Value!.GetValue<int>());
        Assert.NotEqual(first, saved.ETag);
        Assert.Equal([AuditActions.SettingIntent, AuditActions.SettingUpdate], _audit.Entries.Select(entry => entry.Action).ToArray());
        var entry = Applied.Single();
        Assert.Equal("actor-1", entry.Actor);
        Assert.Equal(SettingKeys.PublicDelayMinutes, entry.TargetId);
        Assert.Equal([SettingKeys.PublicDelayMinutes, "applied", "before: 1440", "after: 1800"], entry.ChangedFields);
        Assert.Equal([SettingKeys.PublicDelayMinutes, "intent: setting.update", "before: 1440", "after: 1800"], _audit.Entries[0].ChangedFields);
        Assert.Equal(1800, (await _service.GetAsync(_owner, SettingKeys.PublicDelayMinutes, CancellationToken.None)).Value.Value!.GetValue<int>());
    }

    [Fact]
    public async Task AStaleETagIsAConflictThatCarriesTheCurrentValueAndWritesNothing()
    {
        var stale = await ETagAsync(SettingKeys.PublicDelayMinutes);
        await SaveAsync(SettingKeys.PublicDelayMinutes, JsonValue.Create(1800));
        var auditBaseline = _audit.Entries.Count;

        var result = await _service.SaveAsync(Edit(SettingKeys.PublicDelayMinutes, stale), JsonValue.Create(2160), CancellationToken.None);

        Assert.Equal(ErrorKind.Conflict, result.Error!.Kind);
        var current = Assert.IsType<SettingState>(result.Error.Details);
        Assert.Equal(1800, current.Value!.GetValue<int>());
        Assert.Equal(auditBaseline, _audit.Entries.Count);
        Assert.Equal(1800, (await _service.GetAsync(_owner, SettingKeys.PublicDelayMinutes, CancellationToken.None)).Value.Value!.GetValue<int>());
    }

    [Fact]
    public async Task SavingOneSettingNeverStalesTheETagOfAnother()
    {
        var delayETag = await ETagAsync(SettingKeys.PublicDelayMinutes);
        await SaveAsync(SettingKeys.PublicHoldBackNm, Num(30m));

        var saved = await _service.SaveAsync(Edit(SettingKeys.PublicDelayMinutes, delayETag), JsonValue.Create(2160), CancellationToken.None);
        Assert.True(saved.IsSuccess);
    }

    private static JsonNode Num(decimal value) => JsonValue.Create(value);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("*")]
    public async Task AMissingOrWildcardIfMatchIsRefused(string? ifMatch)
    {
        var result = await _service.SaveAsync(Edit(SettingKeys.PublicDelayMinutes, ifMatch), JsonValue.Create(1800), CancellationToken.None);
        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
    }

    [Fact]
    public async Task AnInvalidValueAndAComingSoonSettingAreRefusedBeforeAnyWrite()
    {
        var tooBig = await _service.SaveAsync(Edit(SettingKeys.PublicDelayMinutes, SettingsCodec.DefaultETag), JsonValue.Create(4321), CancellationToken.None);
        Assert.Equal(ErrorKind.Validation, tooBig.Error!.Kind);

        var soon = await _service.SaveAsync(Edit("Nasha:General:BoatName", SettingsCodec.DefaultETag), JsonValue.Create("Other"), CancellationToken.None);
        Assert.Equal(ErrorKind.Validation, soon.Error!.Kind);
        Assert.Contains("coming soon", soon.Error.Message, StringComparison.OrdinalIgnoreCase);

        var fact = await _service.SaveAsync(Edit("Nasha:About:Version", SettingsCodec.DefaultETag), JsonValue.Create("9"), CancellationToken.None);
        Assert.Equal(ErrorKind.Validation, fact.Error!.Kind);

        var unknown = await _service.SaveAsync(Edit("Nasha:No:Such", SettingsCodec.DefaultETag), JsonValue.Create(1), CancellationToken.None);
        Assert.Equal(ErrorKind.NotFound, unknown.Error!.Kind);
        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task ResetRemovesTheStoredValueSoTheDefaultAppliesAgainAndIsAudited()
    {
        await SaveAsync(SettingKeys.PublicDelayMinutes, JsonValue.Create(1800));
        var auditBaseline = _audit.Entries.Count;

        // Back to the default 24 is a lowering, so it needs confirm like any other.
        var refused = await _service.ResetAsync(Edit(SettingKeys.PublicDelayMinutes, await ETagAsync(SettingKeys.PublicDelayMinutes)), CancellationToken.None);
        Assert.Equal(ErrorKind.Validation, refused.Error!.Kind);
        var reset = await _service.ResetAsync(Edit(SettingKeys.PublicDelayMinutes, await ETagAsync(SettingKeys.PublicDelayMinutes), confirm: true), CancellationToken.None);

        Assert.True(reset.Value.IsDefault);
        Assert.Equal(1440, reset.Value.Value!.GetValue<int>());
        Assert.Equal(SettingsCodec.DefaultETag, reset.Value.ETag);
        Assert.Equal(AuditActions.SettingReset, _audit.Entries.Last().Action);
        Assert.Equal(auditBaseline + 2, _audit.Entries.Count);
        Assert.False((await _reader.RefreshAsync(CancellationToken.None)).IsSet(SettingKeys.PublicDelayMinutes));
    }

    [Fact]
    public async Task ResettingWhatIsAlreadyTheDefaultChangesAndAuditsNothing()
    {
        var reset = await _service.ResetAsync(Edit(SettingKeys.PublicDelayMinutes, SettingsCodec.DefaultETag), CancellationToken.None);
        Assert.True(reset.IsSuccess);
        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task ARoleBelowOwnerCannotReadOrWriteAndTheListIsFilteredToWhatTheyCanRead()
    {
        var listed = await _service.ListAsync(_editor, CancellationToken.None);
        Assert.Equal(["Nasha:People:Roles", "Nasha:People:RoleList", "Nasha:People:SignupWindow"], listed.Value.Select(state => state.Definition.Key).ToArray());

        var read = await _service.GetAsync(_editor, SettingKeys.PublicPrivacyZones, CancellationToken.None);
        Assert.Equal(ErrorKind.Forbidden, read.Error!.Kind);

        var write = await _service.SaveAsync(Edit(SettingKeys.PublicDelayMinutes, SettingsCodec.DefaultETag, _editor), JsonValue.Create(1), CancellationToken.None);
        Assert.Equal(ErrorKind.Forbidden, write.Error!.Kind);

        var changes = await _service.ChangesAsync(_editor, CancellationToken.None);
        Assert.Empty(changes.Value);

        Assert.True((await _service.ListAsync(_owner, CancellationToken.None)).Value.Count >= 105);
    }

    [Fact]
    public async Task AnAlarmSettingNeedsConfirmAndTheAuditEntryIsTheStrongerOne()
    {
        var etag = await ETagAsync(SettingKeys.AlertWindKnots);
        var refused = await _service.SaveAsync(Edit(SettingKeys.AlertWindKnots, etag), Num(35m), CancellationToken.None);
        Assert.Equal(ErrorKind.Validation, refused.Error!.Kind);
        Assert.Equal("confirm", refused.Error.FieldErrors!.Keys.Single());
        Assert.Empty(_audit.Entries);

        var saved = await _service.SaveAsync(Edit(SettingKeys.AlertWindKnots, etag, confirm: true), Num(35m), CancellationToken.None);
        Assert.True(saved.IsSuccess);
        Assert.Equal([AuditActions.SettingIntent, AuditActions.SettingAlarmUpdate], _audit.Entries.Select(entry => entry.Action).ToArray());
        var entry = Applied.Single();
        Assert.Contains("confirmed", entry.ChangedFields);

        // The numbers are not secret: what it was and what it became are in the trail and in the change list.
        Assert.Contains("before: 30", entry.ChangedFields);
        Assert.Contains("after: 35", entry.ChangedFields);
        Assert.Equal("30 knots to 35 knots", (await _service.ChangesAsync(_owner, CancellationToken.None)).Value[0].Summary);
    }

    [Theory]
    [InlineData(5, true)]
    [InlineData(4.99, false)]
    [InlineData(80, true)]
    [InlineData(80.01, false)]
    public async Task AnAlarmThresholdRightOnItsLimitIsAcceptedAndJustOutsideIsNot(double knots, bool accepted)
    {
        var result = await _service.SaveAsync(Edit(SettingKeys.AlertWindKnots, SettingsCodec.DefaultETag, confirm: true), JsonValue.Create((decimal)knots), CancellationToken.None);
        Assert.Equal(accepted, result.IsSuccess);
    }

    [Fact]
    public async Task AnAlarmResetNeedsConfirmToo()
    {
        await SaveAsync(SettingKeys.AlertSilentMinutes, JsonValue.Create(45), confirm: true);
        var etag = await ETagAsync(SettingKeys.AlertSilentMinutes);

        var refused = await _service.ResetAsync(Edit(SettingKeys.AlertSilentMinutes, etag), CancellationToken.None);
        Assert.Equal(ErrorKind.Validation, refused.Error!.Kind);

        var done = await _service.ResetAsync(Edit(SettingKeys.AlertSilentMinutes, etag, confirm: true), CancellationToken.None);
        Assert.True(done.IsSuccess);
        Assert.Equal(AuditActions.SettingAlarmReset, _audit.Entries.Last().Action);
    }

    [Fact]
    public async Task AddingAZoneNeedsNoConfirmButRemovingOrShrinkingOneDoes()
    {
        var two = new JsonArray(Zone("Test one", 10, 20), Zone("Test two", 11, 21, 10m));
        await SaveAsync(SettingKeys.PublicPrivacyZones, two);

        var removed = await _service.SaveAsync(Edit(SettingKeys.PublicPrivacyZones, await ETagAsync(SettingKeys.PublicPrivacyZones)), new JsonArray(Zone("Test one", 10, 20)), CancellationToken.None);
        Assert.Equal(ErrorKind.Validation, removed.Error!.Kind);

        var shrunk = await _service.SaveAsync(Edit(SettingKeys.PublicPrivacyZones, await ETagAsync(SettingKeys.PublicPrivacyZones)), new JsonArray(Zone("Test one", 10, 20, 5m), Zone("Test two", 11, 21, 10m)), CancellationToken.None);
        Assert.Equal(ErrorKind.Validation, shrunk.Error!.Kind);

        var grown = await _service.SaveAsync(Edit(SettingKeys.PublicPrivacyZones, await ETagAsync(SettingKeys.PublicPrivacyZones)), new JsonArray(Zone("Test one", 10, 20, 30m), Zone("Test two", 11, 21, 10m), Zone("Test three", 12, 22)), CancellationToken.None);
        Assert.True(grown.IsSuccess);

        var confirmedRemoval = await _service.SaveAsync(Edit(SettingKeys.PublicPrivacyZones, await ETagAsync(SettingKeys.PublicPrivacyZones), confirm: true), new JsonArray(Zone("Test one", 10, 20, 30m)), CancellationToken.None);
        Assert.True(confirmedRemoval.IsSuccess);
    }

    [Fact]
    public async Task ZoneAuditEntriesNameTheZoneAndNeverACoordinate()
    {
        await SaveAsync(SettingKeys.PublicPrivacyZones, new JsonArray(Zone("Test one", 12.3456, 65.4321, 12.5m)));
        await SaveAsync(SettingKeys.PublicPrivacyZones, new JsonArray(Zone("Test one", 12.3456, 65.4321, 30m)));
        await SaveAsync(SettingKeys.PublicPrivacyZones, new JsonArray(), confirm: true);

        Assert.All(Applied, entry => Assert.Equal(AuditActions.SettingZoneUpdate, entry.Action));
        var fields = _audit.Entries.SelectMany(entry => entry.ChangedFields).ToList();
        Assert.Contains("zone added: Test one", fields);
        Assert.Contains("zone changed: Test one", fields);
        Assert.Contains("zone removed: Test one", fields);
        Assert.DoesNotContain(fields, field => field.Contains("12.3", StringComparison.Ordinal) || field.Contains("65.4", StringComparison.Ordinal));

        var changes = (await _service.ChangesAsync(_owner, CancellationToken.None)).Value;
        Assert.All(changes, change => Assert.DoesNotContain("12.3", change.Summary, StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheChangesListHoldsTheNewestTwentyWithPlainSummaries()
    {
        for (var changeIdx = 0; changeIdx < 25; changeIdx++)
        {
            await SaveAsync(SettingKeys.PublicDelayMinutes, JsonValue.Create(changeIdx % 2 == 0 ? 1800 : 2160), confirm: true);
            _time.Advance(TimeSpan.FromMinutes(1));
        }

        var changes = (await _service.ChangesAsync(_owner, CancellationToken.None)).Value;
        Assert.Equal(SettingsService.MaxChanges, changes.Count);
        Assert.Equal("36:00 to 30:00", changes[0].Summary);
        Assert.True(changes[0].At > changes[1].At);

        await SaveAsync(SettingKeys.AlertWindKnots, Num(40m), confirm: true);
        Assert.Equal("30 knots to 40 knots", (await _service.ChangesAsync(_owner, CancellationToken.None)).Value[0].Summary);
    }

    [Fact]
    public async Task ABasemapFileMustBeOneOfTheFilesListedAtRunTime()
    {
        var etag = await ETagAsync(SettingKeys.BasemapTilesFile);
        Assert.True((await _service.SaveAsync(Edit(SettingKeys.BasemapTilesFile, etag), JsonValue.Create("tiles-20261209.pmtiles"), CancellationToken.None)).IsSuccess);
        Assert.Equal(ErrorKind.Validation, (await _service.SaveAsync(Edit(SettingKeys.BasemapTilesFile, await ETagAsync(SettingKeys.BasemapTilesFile)), JsonValue.Create("tiles-19990101.pmtiles"), CancellationToken.None)).Error!.Kind);
        Assert.Contains("tiles-20261101.pmtiles", await _service.ChoicesAsync(SettingsCatalog.All.Single(setting => setting.Key == SettingKeys.BasemapTilesFile), CancellationToken.None));
    }

    [Fact]
    public async Task TheStatsStartIsStoredAsEpochMillisecondsAndReadBackAsIso()
    {
        await SaveAsync(SettingKeys.StatsSince, JsonValue.Create("2025-03-01T00:00:00Z"));

        var body = (await _store.ReadAsync(Vessels.Nasha, SettingDocuments.IdOf("map"), CancellationToken.None)).Value!;
        Assert.Equal(new DateTimeOffset(2025, 3, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds(), body["values"]![SettingKeys.StatsSince]!.GetValue<long>());
        Assert.Equal("2025-03-01T00:00:00Z", (await _service.GetAsync(_owner, SettingKeys.StatsSince, CancellationToken.None)).Value.Value!.GetValue<string>());
    }

    [Fact]
    public async Task TheReaderCachesForThirtySecondsAndASaveInThisProcessRefreshesIt()
    {
        Assert.Equal(1440, (await _reader.GetAsync(CancellationToken.None)).Get<int>(SettingKeys.PublicDelayMinutes));

        // Another process writes straight to the store: this reader doesn't see it until its cache lapses.
        await _store.UpdateAsync(Vessels.Nasha, SettingDocuments.IdOf("public"), body =>
        {
            body["values"] = new JsonObject { [SettingKeys.PublicDelayMinutes] = 2160 };
            return Result.Success();
        }, CancellationToken.None);
        _time.Advance(TimeSpan.FromSeconds(29));
        Assert.Equal(1440, (await _reader.GetAsync(CancellationToken.None)).Get<int>(SettingKeys.PublicDelayMinutes));
        _time.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(2160, (await _reader.GetAsync(CancellationToken.None)).Get<int>(SettingKeys.PublicDelayMinutes));

        // A save here is seen at once.
        await SaveAsync(SettingKeys.PublicDelayMinutes, JsonValue.Create(2880));
        Assert.Equal(2880, _reader.Current.Get<int>(SettingKeys.PublicDelayMinutes));
    }

    [Fact]
    public async Task AClockThatJumpsBackCountsAsStaleSoABadClockCannotPinAnOldAnswer()
    {
        var clock = new SettableTime(_time.GetUtcNow());
        var reader = new SettingsReader(_store, clock);
        await reader.GetAsync(CancellationToken.None);
        await _store.UpdateAsync(Vessels.Nasha, SettingDocuments.IdOf("public"), body =>
        {
            body["values"] = new JsonObject { [SettingKeys.PublicDelayMinutes] = 2880 };
            return Result.Success();
        }, CancellationToken.None);
        clock.Now -= TimeSpan.FromHours(1);

        Assert.Equal(2880, (await reader.GetAsync(CancellationToken.None)).Get<int>(SettingKeys.PublicDelayMinutes));
    }

    [Fact]
    public async Task AKeyThisBuildDoesNotKnowIsLeftAloneNotAnError()
    {
        await _store.UpdateAsync(Vessels.Nasha, SettingDocuments.IdOf("public"), body =>
        {
            body["values"] = new JsonObject { ["Nasha:Public:FromANewerBuild"] = 1, [SettingKeys.PublicDelayMinutes] = 2880 };
            return Result.Success();
        }, CancellationToken.None);

        var snapshot = await _reader.RefreshAsync(CancellationToken.None);
        Assert.Equal(2880, snapshot.Get<int>(SettingKeys.PublicDelayMinutes));
        Assert.Throws<KeyNotFoundException>(() => snapshot.Get<int>("Nasha:No:Such"));
    }

    [Fact]
    public async Task AWiredSettingReplacesTheAppsettingsValueForAnIOptionsMonitorConsumerWithoutItChanging()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Nasha:Environment"] = "Local",
            ["Nasha:Public:DelayMinutes"] = "2880",
        }).Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton<TimeProvider>(_time);
        services.AddSingleton<ISettingsStore>(_store);
        services.AddSingleton<IAuditLog>(_audit);
        services.AddNashaLib(configuration);
        using var provider = services.BuildServiceProvider();
        var monitor = provider.GetRequiredService<IOptionsMonitor<PublicTrackingOptions>>();
        var settings = provider.GetRequiredService<SettingsService>();
        var reader = provider.GetRequiredService<ISettingsReader>();
        await reader.RefreshAsync(CancellationToken.None);

        Assert.Equal(2880, monitor.CurrentValue.DelayMinutes);

        var seen = new List<int>();
        using var subscription = monitor.OnChange(options => seen.Add(options.DelayMinutes));
        var etag = (await settings.GetAsync(_owner, SettingKeys.PublicDelayMinutes, CancellationToken.None)).Value.ETag;
        var saved = await settings.SaveAsync(Edit(SettingKeys.PublicDelayMinutes, etag, confirm: true), JsonValue.Create(1800), CancellationToken.None);

        Assert.True(saved.IsSuccess, saved.ToString());
        Assert.Equal(1800, monitor.CurrentValue.DelayMinutes);
        Assert.Equal([1800], seen);

        var reset = await settings.ResetAsync(Edit(SettingKeys.PublicDelayMinutes, saved.Value.ETag, confirm: true), CancellationToken.None);
        Assert.True(reset.IsSuccess);
        Assert.Equal(2880, monitor.CurrentValue.DelayMinutes);
    }

    [Fact]
    public async Task TheOptionsValidatorsAlsoCheckAValueBeforeItIsStored()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Nasha:Environment"] = "Local" }).Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton<TimeProvider>(_time);
        services.AddNashaLib(configuration);
        using var provider = services.BuildServiceProvider();
        var check = provider.GetServices<ISettingsOptionsCheck>().Single(candidate => candidate.SectionName == PublicTrackingOptions.SectionName);

        Assert.True(check.Check(new Dictionary<string, JsonNode?> { [SettingKeys.PublicDelayMinutes] = JsonValue.Create(PublicTrackingOptions.MaxDelayMinutes) }).IsSuccess);
        var refused = check.Check(new Dictionary<string, JsonNode?> { [SettingKeys.PublicDelayMinutes] = JsonValue.Create(PublicTrackingOptions.MaxDelayMinutes + 1) });
        Assert.Equal(ErrorKind.Validation, refused.Error!.Kind);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task TheStoreOnlyTouchesTheAreaDocumentOfTheSetting()
    {
        await SaveAsync(SettingKeys.PublicDelayMinutes, JsonValue.Create(1800));

        Assert.NotNull((await _store.ReadAsync(Vessels.Nasha, SettingDocuments.IdOf("public"), CancellationToken.None)).Value);
        Assert.Null((await _store.ReadAsync(Vessels.Nasha, SettingDocuments.IdOf("map"), CancellationToken.None)).Value);
        Assert.Equal(ErrorKind.NotFound, (await _store.ReadAsync("nope", SettingDocuments.IdOf("map"), CancellationToken.None)).Error!.Kind);
    }

    private sealed class SettableTime(DateTimeOffset start) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = start;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class FakeTilesSource(string[] files) : ISettingChoiceSource
    {
        public string Name => SettingsCatalog.BasemapTilesChoiceSource;

        public Task<IReadOnlyList<string>> ListAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<string>>(files);
    }
}
