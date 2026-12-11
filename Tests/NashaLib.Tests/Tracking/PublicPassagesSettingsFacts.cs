// Finding 1 of the settings review (decision #88): a process composed as NashaApp composes it (fresh dependency injection, a
// reader that has loaded nothing) must see the owner's stored zones, hold-back, delay and start date, and must publish nothing
// when the settings can't be read.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

using NashaLib.Common;
using NashaLib.Settings;
using NashaLib.Tracking;

using Xunit;


namespace NashaLib.Tests;

public sealed class PublicPassagesSettingsFacts
{
    private static readonly DateTimeOffset _now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    private static readonly IReadOnlySet<Role> _owner = new HashSet<Role> { Role.Owner };

    private static CancellationToken None => CancellationToken.None;

    private readonly InMemoryGpsFixStore _gpsFixes = new();

    private readonly InMemorySegmentStore _segments = new();

    private readonly InMemoryPublicPassagesStore _passages = new();

    private readonly InMemoryLifetimeStatsStore _stats = new();

    private readonly InMemoryAuditLog _audit = new();

    private readonly InMemorySettingsStore _settings = new();

    private static GpsFix MakeGpsFix(string id, DateTimeOffset time, double lat, double lon) =>
        new(Vessels.Nasha, "test", GpsFixSourceKind.Import, id, time, lat, lon, true);

    // Three legs a few days apart in open ocean at lon -30, -27 and -24; the third is the latest. Made-up places.
    private async Task SeedAsync()
    {
        List<GpsFix> gpsFixes = new();
        List<Segment> legs = new();
        for (int legIdx = 0; legIdx < 3; legIdx++)
        {
            DateTimeOffset start = _now.AddDays(-20 + legIdx * 3);
            legs.Add(LifetimeStatsCalculatorFacts.Seg(start, start.AddHours(3), 10_000) with { SplitterVersion = TestRules.DefaultVersion });
            for (int stepIdx = 0; stepIdx < 4; stepIdx++)
            {
                gpsFixes.Add(MakeGpsFix($"l{legIdx}s{stepIdx}", _now.AddDays(-20 + legIdx * 3).AddHours(stepIdx), stepIdx * 0.05, -30 + legIdx * 3));
            }
        }

        await _gpsFixes.WriteAsync(gpsFixes, None);
        await _segments.UpsertAsync(Vessels.Nasha, legs, None);
    }

    // A new process: its own provider and its own reader, over the same stores. Nothing has been loaded when it starts.
    private ServiceProvider Process(ISettingsStore? settings = null, IDictionary<string, string?>? appsettings = null)
    {
        Dictionary<string, string?> values = new() { ["Nasha:Environment"] = "Local" };
        foreach ((string key, string? value) in appsettings ?? new Dictionary<string, string?>())
        {
            values[key] = value;
        }

        IConfigurationRoot configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        ServiceCollection services = new();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton<TimeProvider>(new FakeTimeProvider(_now));
        services.AddSingleton<IGpsFixStore>(_gpsFixes);
        services.AddSingleton<ISegmentStore>(_segments);
        services.AddSingleton<IPublicPassagesStore>(_passages);
        services.AddSingleton<IPassageVisibilityStore>(new InMemoryPassageVisibilityStore());
        services.AddSingleton<ILifetimeStatsStore>(_stats);
        services.AddSingleton<IAuditLog>(_audit);
        services.AddSingleton(settings ?? _settings);
        services.AddNashaLib(configuration);
        services.AddNashaCommands();
        return services.BuildServiceProvider();
    }

    private static async Task SaveAsync(ServiceProvider owner, string key, JsonNode value, bool confirm = false)
    {
        SettingsService service = owner.GetRequiredService<SettingsService>();
        string etag = (await service.GetAsync(_owner, key, None)).Value.ETag;
        Result<SettingState> saved = await service.SaveAsync(new SettingsEdit("owner", _owner, key, etag) { Confirm = confirm }, value, None);
        Assert.True(saved.IsSuccess, saved.ToString());
    }

    private static readonly PublicPassagesRunOptions _dry = new() { AllowNoZones = true };

    private static async Task<PublicPassagesRun> PublishAsync(ServiceProvider process, bool apply = false) =>
        (await process.GetRequiredService<PublicPassagesProcessor>().RunAsync(Vessels.Nasha, new PublicPassagesRunOptions { Apply = apply, AllowNoZones = true }, None)).Value;

    [Fact]
    public async Task WithNothingStoredTheDefaultsApplyAndTwoPassagesArePublic()
    {
        await SeedAsync();
        using ServiceProvider process = Process();

        PublicPassagesRun run = await PublishAsync(process);

        Assert.Equal(2, run.Record.Passages.Count);
        Assert.Equal(0, run.ZonesConfigured);
    }

    [Fact]
    public async Task AStoredZoneChangesTheOutputOfAFreshProcess()
    {
        await SeedAsync();
        using ServiceProvider owner = Process();
        await SaveAsync(owner, SettingKeys.PublicPrivacyZones, new JsonArray(new JsonObject { ["name"] = "Test zone", ["lat"] = 0.07, ["lon"] = -30.0, ["radiusNm"] = 50m }));

        using ServiceProvider cli = Process();
        PublicPassagesRun run = await PublishAsync(cli);

        Assert.Equal(1, run.ZonesConfigured);
        Assert.True(run.Counts.ZoneGpsFixesRemoved > 0);
        Assert.True(run.Record.Passages.Count < 2);
    }

    [Fact]
    public async Task AStoredHoldBackChangesTheOutputOfAFreshProcess()
    {
        await SeedAsync();
        using ServiceProvider owner = Process();
        await SaveAsync(owner, SettingKeys.PublicHoldBackNm, JsonValue.Create(500m));

        using ServiceProvider cli = Process();
        PublicPassagesRun run = await PublishAsync(cli);

        Assert.Empty(run.Record.Passages);
        Assert.True(run.Counts.WithheldNearLatestGpsFix > 0);
        Assert.Equal(500d, run.Record.Stamp!.HoldBackNm);
    }

    [Fact]
    public async Task AStoredDelayChangesTheOutputOfAFreshProcess()
    {
        await SeedAsync();
        using ServiceProvider owner = Process();
        await SaveAsync(owner, SettingKeys.PublicDelayMinutes, JsonValue.Create(0), confirm: true);

        using ServiceProvider cli = Process();
        PublicPassagesRun run = await PublishAsync(cli);

        // Rules off: all three legs are public, the newest too, and no zone is needed to publish.
        Assert.Equal(3, run.Record.Passages.Count);
        Assert.Equal(0, run.Record.Stamp!.DelayMinutes);
    }

    [Fact]
    public async Task AStoredZoneReplacesAnAppsettingsZoneInsteadOfJoiningIt()
    {
        await SeedAsync();
        Dictionary<string, string?> configured = new()
        {
            ["Nasha:Public:PrivacyZones:0:Name"] = "Configured zone",
            ["Nasha:Public:PrivacyZones:0:Lat"] = "40",
            ["Nasha:Public:PrivacyZones:0:Lon"] = "40",
            ["Nasha:Public:PrivacyZones:0:RadiusNm"] = "10",
        };
        using ServiceProvider owner = Process(appsettings: configured);
        await SaveAsync(owner, SettingKeys.PublicPrivacyZones, new JsonArray(new JsonObject { ["name"] = "Stored zone", ["lat"] = 0.07, ["lon"] = -30.0, ["radiusNm"] = 50m }));

        using ServiceProvider cli = Process(appsettings: configured);
        PublicPassagesRun run = await PublishAsync(cli);

        Assert.Equal(1, run.ZonesConfigured);
    }

    private sealed class UnreadableStore : ISettingsStore
    {
        public Task<Result<JsonObject?>> ReadAsync(string vesselId, string documentId, CancellationToken cancellationToken) =>
            throw new IOException("the settings store is down");

        public Task<Result> UpdateAsync(string vesselId, string documentId, Func<JsonObject, Result> mutate, CancellationToken cancellationToken) =>
            throw new IOException("the settings store is down");
    }

    [Fact]
    public async Task AnUnreadableSettingsStoreMeansNothingIsPublishedOrStored()
    {
        await SeedAsync();
        using ServiceProvider cli = Process(new UnreadableStore());

        await Assert.ThrowsAsync<IOException>(() => PublishAsync(cli, apply: true));

        Assert.Null((await _passages.GetAsync(Vessels.Nasha, None)).Value);
        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task AnUnreadableSettingsStoreMeansNoStatsAreStoredEither()
    {
        await SeedAsync();
        using ServiceProvider cli = Process(new UnreadableStore());

        await Assert.ThrowsAsync<IOException>(() => cli.GetRequiredService<LifetimeStatsProcessor>().RunAsync(Vessels.Nasha, apply: true, "tester", None));

        Assert.Null((await _stats.GetAsync(Vessels.Nasha, None)).Value);
        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task AStoredStartDateAndDelayChangeTheStatsOfAFreshProcess()
    {
        await SeedAsync();
        using ServiceProvider baseline = Process();
        await PublishAsync(baseline, apply: true);
        LifetimeStatsRun plain = (await baseline.GetRequiredService<LifetimeStatsProcessor>().RunAsync(Vessels.Nasha, apply: false, "tester", None)).Value;
        Assert.True(plain.Stats.MilesSailedNm > 0);

        using ServiceProvider owner = Process();
        await SaveAsync(owner, SettingKeys.StatsSince, JsonValue.Create("2026-12-10T00:00:00Z"));
        using ServiceProvider later = Process();
        LifetimeStatsRun sinceLater = (await later.GetRequiredService<LifetimeStatsProcessor>().RunAsync(Vessels.Nasha, apply: false, "tester", None)).Value;
        Assert.Equal(0, sinceLater.Stats.MilesSailedNm);
        Assert.Equal(new DateTimeOffset(2026, 12, 10, 0, 0, 0, TimeSpan.Zero), sinceLater.Stats.Since);

        using ServiceProvider delayOwner = Process();
        await SaveAsync(delayOwner, SettingKeys.StatsSince, JsonValue.Create("2025-01-01T00:00:00Z"));
        await SaveAsync(delayOwner, SettingKeys.PublicDelayMinutes, JsonValue.Create(4320), confirm: true);
        using ServiceProvider delayed = Process();
        LifetimeStatsRun withDelay = (await delayed.GetRequiredService<LifetimeStatsProcessor>().RunAsync(Vessels.Nasha, apply: false, "tester", None)).Value;

        // The stats do not read the delay (decision #98): the same miles at any delay.
        Assert.Equal(plain.Stats.MilesSailedNm, withDelay.Stats.MilesSailedNm);
    }
}
