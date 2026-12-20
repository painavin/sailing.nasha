/*
 * Module Name
 *
 *      PublicPassagesSettingsFacts.cs
 *
 * Reference
 *
 *      docs/architecture/settings/settings.md section 4
 *      docs/architecture/tracking/gps-fix-privacy.md section 8
 *
 * Abstract
 *
 *      Finding 1 of the settings review: a process composed as NashaApp
 *      composes it (fresh dependency injection, a reader that has loaded
 *      nothing) must see the owner's stored zones, hold-back, delay and start
 *      date, and must publish nothing when the settings can't be read.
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
    private static readonly DateTimeOffset _now = new(
        2026,
        12,
        10,
        12,
        0,
        0,
        TimeSpan.Zero
    );

    private static readonly IReadOnlySet<Role> _owner = new HashSet<Role>
    {
        Role.Owner,
    };

    private static CancellationToken None => CancellationToken.None;

    private readonly InMemoryGpsFixStore _gpsFixes = new();

    private readonly InMemorySegmentStore _segments = new();

    private readonly InMemoryLifetimeStatsStore _stats = new();

    private readonly InMemoryAuditLog _audit = new();

    private readonly InMemorySettingsStore _settings = new();

    private static GpsFix MakeGpsFix(
        string id,
        DateTimeOffset time,
        double lat,
        double lon
    ) =>
        new(
            Vessels.Nasha,
            "test",
            GpsFixSourceKind.Import,
            id,
            time,
            lat,
            lon,
            true
        );

    // Three legs a few days apart in open ocean at lon -30, -27 and -24; the
    // third is the latest. Made-up places.
    private async Task SeedAsync()
    {
        List<GpsFix> gpsFixes = new();
        List<Segment> legs = new();
        for (int legIdx = 0; legIdx < 3; legIdx++)
        {
            DateTimeOffset start = _now.AddDays(-20 + legIdx * 3);
            legs.Add(
                LifetimeStatsCalculatorFacts.Seg(
                    start,
                    start.AddHours(3),
                    10_000
                )
            );
            for (int stepIdx = 0; stepIdx < 4; stepIdx++)
            {
                gpsFixes.Add(
                    MakeGpsFix(
                        $"l{legIdx}s{stepIdx}",
                        _now.AddDays(-20 + legIdx * 3).AddHours(stepIdx),
                        stepIdx * 0.05,
                        -30 + legIdx * 3
                    )
                );
            }
        }

        await _gpsFixes.WriteAsync(gpsFixes, None);
        await _segments.UpsertAsync(Vessels.Nasha, legs, None);
    }

    // A new process: its own provider and its own reader, over the same stores.
    // Nothing has been loaded when it starts.
    private ServiceProvider Process(
        ISettingsStore? settings = null,
        IDictionary<string, string?>? appsettings = null
    )
    {
        Dictionary<string, string?> values = new()
        {
            ["Nasha:Environment"] = "Local",
        };
        foreach (
            (string key, string? value) in appsettings
                ?? new Dictionary<string, string?>()
        )
        {
            values[key] = value;
        }

        IConfigurationRoot configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(values)
            .Build();
        ServiceCollection services = new();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton<TimeProvider>(new FakeTimeProvider(_now));
        services.AddSingleton<IGpsFixStore>(_gpsFixes);
        services.AddSingleton<ISegmentStore>(_segments);
        services.AddSingleton<ILifetimeStatsStore>(_stats);
        services.AddSingleton<IAuditLog>(_audit);
        services.AddSingleton<IProcessRunStore>(new InMemoryProcessRunStore());
        services.AddSingleton(settings ?? _settings);
        services.AddNashaLib(configuration);
        services.AddNashaCommands();
        return services.BuildServiceProvider();
    }

    private static async Task SaveAsync(
        ServiceProvider owner,
        string key,
        JsonNode value,
        bool confirm = false
    )
    {
        SettingsService service = owner.GetRequiredService<SettingsService>();
        string etag = (await service.GetAsync(_owner, key, None)).Value.ETag;
        Result<SettingState> saved = await service.SaveAsync(
            new SettingsEdit("owner", _owner, key, etag) { Confirm = confirm },
            value,
            None
        );
        Assert.True(saved.IsSuccess, saved.ToString());
    }

    // A zone far from the seeded legs: the rules stay on and nothing is
    // trimmed.
    private static readonly Dictionary<string, string?> _farZone = new()
    {
        ["Nasha:Public:PrivacyZones:0:Name"] = "Far zone",
        ["Nasha:Public:PrivacyZones:0:Lat"] = "40",
        ["Nasha:Public:PrivacyZones:0:Lon"] = "40",
        ["Nasha:Public:PrivacyZones:0:RadiusNm"] = "10",
    };

    private static async Task<PublicPassageSet> PublishAsync(
        ServiceProvider process
    ) =>
        (
            await process
                .GetRequiredService<IPublicPassageSource>()
                .GetAsync(Vessels.Nasha, None)
        ).Value;

    [Fact]
    public async Task WithNoZoneAnywhereNothingIsPublishedAndWithAFarZoneTwoPassagesAre()
    {
        await SeedAsync();
        using ServiceProvider process = Process();
        using ServiceProvider zoned = Process(appsettings: _farZone);

        PublicPassageSet none = await PublishAsync(process);
        PublicPassageSet two = await PublishAsync(zoned);

        Assert.Empty(none.Passages);
        Assert.Equal(2, two.Passages.Count);
    }

    [Fact]
    public async Task AStoredZoneChangesTheOutputOfAFreshProcess()
    {
        await SeedAsync();
        using ServiceProvider owner = Process();
        await SaveAsync(
            owner,
            SettingKeys.PublicPrivacyZones,
            new JsonArray(
                new JsonObject
                {
                    ["name"] = "Test zone",
                    ["lat"] = 0.07,
                    ["lon"] = -30.0,
                    ["radiusNm"] = 50m,
                }
            )
        );

        using ServiceProvider cli = Process();
        PublicPassageSet run = await PublishAsync(cli);

        Assert.True(run.Passages.Count < 2);
    }

    [Fact]
    public async Task AStoredHoldBackChangesTheOutputOfAFreshProcess()
    {
        await SeedAsync();
        using ServiceProvider owner = Process(appsettings: _farZone);
        await SaveAsync(
            owner,
            SettingKeys.PublicHoldBackNm,
            JsonValue.Create(500m)
        );

        using ServiceProvider cli = Process(appsettings: _farZone);
        PublicPassageSet run = await PublishAsync(cli);

        Assert.Empty(run.Passages);
    }

    [Fact]
    public async Task AStoredDelayChangesTheOutputOfAFreshProcess()
    {
        await SeedAsync();
        using ServiceProvider owner = Process();
        await SaveAsync(
            owner,
            SettingKeys.PublicDelayMinutes,
            JsonValue.Create(0),
            confirm: true
        );

        using ServiceProvider cli = Process();
        PublicPassageSet run = await PublishAsync(cli);

        // Rules off: all three legs are public, the newest too, and no zone is
        // needed to publish.
        Assert.Equal(3, run.Passages.Count);
        Assert.True(run.RulesOff);
    }

    [Fact]
    public async Task AStoredZoneReplacesAnAppsettingsZoneInsteadOfJoiningIt()
    {
        await SeedAsync();
        // The configured zone covers the first Leg; the stored one is far away.
        // If the stored zone replaces it, nothing is trimmed.
        Dictionary<string, string?> configured = new()
        {
            ["Nasha:Public:PrivacyZones:0:Name"] = "Configured zone",
            ["Nasha:Public:PrivacyZones:0:Lat"] = "0.07",
            ["Nasha:Public:PrivacyZones:0:Lon"] = "-30",
            ["Nasha:Public:PrivacyZones:0:RadiusNm"] = "50",
        };
        using ServiceProvider owner = Process(appsettings: configured);
        await SaveAsync(
            owner,
            SettingKeys.PublicPrivacyZones,
            new JsonArray(
                new JsonObject
                {
                    ["name"] = "Stored zone",
                    ["lat"] = 40.0,
                    ["lon"] = 40.0,
                    ["radiusNm"] = 10m,
                }
            )
        );

        using ServiceProvider cli = Process(appsettings: configured);
        PublicPassageSet run = await PublishAsync(cli);

        Assert.Equal(2, run.Passages.Count);
    }

    private sealed class UnreadableStore : ISettingsStore
    {
        public Task<Result<JsonObject?>> ReadAsync(
            string vesselId,
            string documentId,
            CancellationToken cancellationToken
        ) => throw new IOException("the settings store is down");

        public Task<Result> UpdateAsync(
            string vesselId,
            string documentId,
            Func<JsonObject, Result> mutate,
            CancellationToken cancellationToken
        ) => throw new IOException("the settings store is down");
    }

    [Fact]
    public async Task AnUnreadableSettingsStoreMeansNothingIsPublished()
    {
        await SeedAsync();
        using ServiceProvider cli = Process(new UnreadableStore());

        await Assert.ThrowsAsync<IOException>(() => PublishAsync(cli));

        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task AnUnreadableSettingsStoreMeansNoStatsAreStoredEither()
    {
        await SeedAsync();
        using ServiceProvider cli = Process(new UnreadableStore());

        await Assert.ThrowsAsync<IOException>(() =>
            cli.GetRequiredService<LifetimeStatsProcessor>()
                .RunAsync(Vessels.Nasha, apply: true, "tester", None)
        );

        Assert.Null((await _stats.GetAsync(Vessels.Nasha, None)).Value);
        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task AStoredStartDateAndDelayChangeTheStatsOfAFreshProcess()
    {
        await SeedAsync();
        using ServiceProvider baseline = Process();
        LifetimeStatsRun plain = (
            await baseline
                .GetRequiredService<LifetimeStatsProcessor>()
                .RunAsync(Vessels.Nasha, apply: false, "tester", None)
        ).Value;
        Assert.True(plain.Stats.MilesSailedNm > 0);

        using ServiceProvider owner = Process();
        await SaveAsync(
            owner,
            SettingKeys.StatsSince,
            JsonValue.Create("2026-12-10T00:00:00Z")
        );
        using ServiceProvider later = Process();
        LifetimeStatsRun sinceLater = (
            await later
                .GetRequiredService<LifetimeStatsProcessor>()
                .RunAsync(Vessels.Nasha, apply: false, "tester", None)
        ).Value;
        Assert.Equal(0, sinceLater.Stats.MilesSailedNm);
        Assert.Equal(
            new DateTimeOffset(2026, 12, 10, 0, 0, 0, TimeSpan.Zero),
            sinceLater.Stats.Since
        );

        using ServiceProvider delayOwner = Process();
        await SaveAsync(
            delayOwner,
            SettingKeys.StatsSince,
            JsonValue.Create("2025-01-01T00:00:00Z")
        );
        await SaveAsync(
            delayOwner,
            SettingKeys.PublicDelayMinutes,
            JsonValue.Create(4320),
            confirm: true
        );
        using ServiceProvider delayed = Process();
        LifetimeStatsRun withDelay = (
            await delayed
                .GetRequiredService<LifetimeStatsProcessor>()
                .RunAsync(Vessels.Nasha, apply: false, "tester", None)
        ).Value;

        // The stats do not read the delay: the same miles at any delay.
        Assert.Equal(plain.Stats.MilesSailedNm, withDelay.Stats.MilesSailedNm);
    }
}
