/*
 * Module Name
 *
 *      NashaLibServices.cs
 *
 * Abstract
 *
 *      DI registration for the shared basics every host needs: options and the clock.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;

using Azure.Storage.Blobs;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

using NashaLib.Logbook;
using NashaLib.Mapping.GeoNames;
using NashaLib.Settings;
using NashaLib.Tracking;

namespace NashaLib.Common;

public static class NashaLibServices
{
    public static IServiceCollection AddNashaLib(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<NashaOptions>()
            .Bind(configuration.GetSection(NashaOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<NashaOptions>, NashaOptionsValidator>());

        // Decision #37: categories and assignees for project tracking.
        services.AddOptions<LogbookOptions>()
            .Bind(configuration.GetSection(LogbookOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<LogbookOptions>, LogbookOptionsValidator>());

        services.AddOptions<SiteOptions>()
            .Bind(configuration.GetSection(SiteOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<SiteOptions>, SiteOptionsValidator>());

        // S3 and L9: the public delay and where lifetime starts (docs/guides/lifetime-stats.md).
        services.AddOptions<PublicTrackingOptions>()
            .Bind(configuration.GetSection(PublicTrackingOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<PublicTrackingOptions>, PublicTrackingOptionsValidator>());
        services.AddOptions<LifetimeStatsOptions>()
            .Bind(configuration.GetSection(LifetimeStatsOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<LifetimeStatsOptions>, LifetimeStatsOptionsValidator>());
        // D1: the leg and stay splitter's thresholds (docs/guides/passage-log.md).
        services.AddOptions<SegmentOptions>()
            .Bind(configuration.GetSection(SegmentOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<SegmentOptions>, SegmentOptionsValidator>());
        // D8: how new positions are processed (the delay, the lease and the time budget).
        services.AddOptions<ProcessOptions>()
            .Bind(configuration.GetSection(ProcessOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<ProcessOptions>, ProcessOptionsValidator>());

        // Decision #88: owner settings; a stored value replaces the appsettings one for these two (IOptionsMonitor consumers).
        // The store is the host's (Cosmos, SQLite or memory); a host with no storage at all reads defaults from an empty in-memory one.
        services.TryAddSingleton<ISettingsReader>(provider => new SettingsReader(
            provider.GetService<ISettingsStore>() ?? new InMemorySettingsStore(), provider.GetRequiredService<TimeProvider>(), provider.GetService<Microsoft.Extensions.Logging.ILogger<SettingsReader>>()));
        services.TryAddSingleton(provider => new SettingsService(
            provider.GetService<ISettingsStore>() ?? new InMemorySettingsStore(),
            provider.GetRequiredService<ISettingsReader>(),
            provider.GetRequiredService<IAuditLog>(),
            provider.GetServices<ISettingsOptionsCheck>(),
            provider.GetServices<ISettingChoiceSource>(),
            provider.GetRequiredService<TimeProvider>()));
        services.AddSettingsBackedOptions<PublicTrackingOptions>(PublicTrackingOptions.SectionName);
        services.AddSettingsBackedOptions<LifetimeStatsOptions>(LifetimeStatsOptions.SectionName);
        services.AddSettingsBackedOptions<SegmentOptions>(SegmentOptions.SectionName);
        services.AddSettingsBackedOptions<ProcessOptions>(ProcessOptions.SectionName);

        // The two steps and the service that runs them in order; the command line has no queue, so it asks for nothing.
        services.TryAddSingleton<IPositionZones>(GeoPositionZones.Instance);
        // Decision #131: the country of a segment is the country of the nearest GeoNames place, read by range from the PMTiles file.
        services.AddOptions<PlacesOptions>()
            .Bind(configuration.GetSection(PlacesOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<PlacesOptions>, PlacesOptionsValidator>());
        services.TryAddSingleton<IPmTilesProvider>(provider => provider.GetRequiredService<IOptions<NashaOptions>>().Value.Environment == NashaEnvironment.Local
            ? new FixedPmTilesProvider(new PmTilesReader(new LocalRangeSource(provider.GetRequiredService<IOptions<PlacesOptions>>().Value.ResolvedFile)))
            : new ChosenGeoNamesFile(
                provider.GetRequiredService<BlobServiceClient>().GetBlobContainerClient(provider.GetRequiredService<IOptions<PlacesOptions>>().Value.ContainerName),
                provider.GetRequiredService<ISettingsReader>()));
        services.TryAddSingleton(provider => new GeoNamesCountries(
            provider.GetRequiredService<IPmTilesProvider>(),
            provider.GetService<Microsoft.Extensions.Logging.ILogger<GeoNamesCountries>>() ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<GeoNamesCountries>.Instance));
        services.TryAddSingleton<IPositionCountries>(provider => provider.GetRequiredService<GeoNamesCountries>());
        services.TryAddSingleton<IRegionNames>(provider => provider.GetRequiredService<GeoNamesCountries>());
        services.TryAddSingleton<ILegStaySplitter, LegStaySplitter>();
        services.TryAddSingleton<SplitRulesSource>();
        services.TryAddTransient<PassageLogProcessor>();
        services.TryAddSingleton<IPublicPassageSource, PublicPassageSource>();
        services.TryAddTransient<LifetimeStatsProcessor>();
        services.TryAddSingleton<BoatTimeZoneDeriver>();
        services.TryAddSingleton<ProcessRunner>();
        services.TryAddSingleton<ProcessRequestHandler>();
        services.TryAddSingleton<IProcessRequests, ManualProcessRequests>();
        services.AddSettingsBackedOptions<LogbookOptions>(LogbookOptions.SectionName);
        services.AddSettingsBackedOptions<MediaOptions>(MediaOptions.SectionName);
        services.AddSettingsBackedOptions<SiteOptions>(SiteOptions.SectionName);

        // Logic takes TimeProvider so tests can drive time (safety-critical code, CLAUDE.md).
        services.TryAddSingleton(TimeProvider.System);

        return services;
    }
}
