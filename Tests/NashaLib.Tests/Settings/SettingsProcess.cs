/*
 * Module Name
 *
 *      SettingsProcess.cs
 *
 * Reference
 *
 *      docs/architecture/common/time-and-dates.md section 3
 *
 * Abstract
 *
 *      A process composed as a host composes it (fresh dependency injection,
 *      its own reader), over a shared settings store, so a test can save
 *      through SettingsService and see what an IOptionsMonitor consumer sees
 *      afterwards.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NashaApi.Apis;
using NashaLib.Common;
using NashaLib.Logbook;
using NashaLib.Settings;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

internal sealed class SettingsProcess : IDisposable
{
    private static readonly IReadOnlySet<Role> _owner = new HashSet<Role>
    {
        Role.Owner,
    };

    private readonly ServiceProvider _provider;

    public SettingsProcess(
        ISettingsStore? store = null,
        IDictionary<string, string?>? appsettings = null
    )
    {
        Store = store ?? new InMemorySettingsStore();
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
        services.AddSingleton<TimeProvider>(
            new FakeTimeProvider(
                new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero)
            )
        );
        services.AddSingleton<IAuditLog>(new InMemoryAuditLog());
        services.AddSingleton(Store);
        services.AddNashaLib(configuration);

        // What the storage and API registrations add for these sections,
        // without a storage account.
        services
            .AddOptions<MediaOptions>()
            .Bind(configuration.GetSection(MediaOptions.SectionName));
        services.AddSingleton<
            IValidateOptions<MediaOptions>,
            MediaOptionsValidator
        >();
        services
            .AddOptions<PublicFilesOptions>()
            .Bind(configuration.GetSection(PublicFilesOptions.SectionName));
        services.AddSingleton<
            IValidateOptions<PublicFilesOptions>,
            PublicFilesOptionsValidator
        >();
        services.AddSettingsBackedOptions<PublicFilesOptions>(
            PublicFilesOptions.SectionName
        );
        _provider = services.BuildServiceProvider();
    }

    public ISettingsStore Store { get; }

    public ISettingsReader Reader =>
        _provider.GetRequiredService<ISettingsReader>();

    public IOptionsMonitor<T> Monitor<T>() =>
        _provider.GetRequiredService<IOptionsMonitor<T>>();

    public T Value<T>() => Monitor<T>().CurrentValue;

    public async Task<Result> TrySaveAsync(
        string key,
        JsonNode value,
        bool confirm = false
    )
    {
        SettingsService service =
            _provider.GetRequiredService<SettingsService>();
        string etag = (
            await service.GetAsync(_owner, key, CancellationToken.None)
        )
            .Value
            .ETag;
        Result<SettingState> saved = await service.SaveAsync(
            new SettingsEdit("owner", _owner, key, etag) { Confirm = confirm },
            value,
            CancellationToken.None
        );
        return saved.IsSuccess ? Result.Success() : saved.Error;
    }

    public async Task SaveAsync(string key, JsonNode value)
    {
        Result saved = await TrySaveAsync(key, value);
        Assert.True(saved.IsSuccess, saved.ToString());
    }

    // The boat time zone as the system writes it: through the deriver, never
    // through the Owner's save path.
    public async Task SetBoatTimeZoneAsync(string zone)
    {
        BoatTimeZoneDeriver deriver = new(
            Store,
            Reader,
            FakeZones.Always(zone),
            _provider.GetRequiredService<IAuditLog>(),
            _provider.GetRequiredService<TimeProvider>()
        );
        Result<bool> derived = await deriver.DeriveAsync(
            Vessels.Nasha,
            BoatTimeZoneFacts.AnyGpsFix(),
            CancellationToken.None
        );
        Assert.True(derived.IsSuccess, derived.ToString());
    }

    public void Dispose() => _provider.Dispose();
}
