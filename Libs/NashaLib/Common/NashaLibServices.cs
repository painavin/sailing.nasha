/*
 * Module Name
 *
 *      NashaLibServices.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 1
 *      docs/architecture/tracking/gps-fix-privacy.md section 5
 *      docs/architecture/tracking/gps-fix-serving.md section 6
 *      docs/architecture/tracking/gps-fix-processing.md section 7
 *      docs/architecture/tracking/gps-fix-processing.md section 5.3
 *      docs/architecture/settings/settings.md section 4
 *      docs/architecture/mapping/basemap-and-places.md#index-format-and-the-country-lookup
 *
 * Abstract
 *
 *      DI registration for the shared basics every host needs: options and the
 *      clock.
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
using NashaLib.Notify;
using NashaLib.People;
using NashaLib.Settings;
using NashaLib.Tracking;

namespace NashaLib.Common;

public static class NashaLibServices
{
    public static IServiceCollection AddNashaLib(
        this IServiceCollection services,
        IConfiguration configuration
    )
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services
            .AddOptions<NashaOptions>()
            .Bind(configuration.GetSection(NashaOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<
                IValidateOptions<NashaOptions>,
                NashaOptionsValidator
            >()
        );

        // Categories and assignees for project tracking.
        services
            .AddOptions<LogbookOptions>()
            .Bind(configuration.GetSection(LogbookOptions.SectionName))
            .Bind(
                configuration.GetSection(LogbookOptions.MaintenanceSectionName)
            )
            .ValidateOnStart();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<
                IValidateOptions<LogbookOptions>,
                LogbookOptionsValidator
            >()
        );

        services
            .AddOptions<SiteOptions>()
            .Bind(configuration.GetSection(SiteOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<
                IValidateOptions<SiteOptions>,
                SiteOptionsValidator
            >()
        );

        // The public delay and where lifetime starts.
        services
            .AddOptions<PublicTrackingOptions>()
            .Bind(configuration.GetSection(PublicTrackingOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<
                IValidateOptions<PublicTrackingOptions>,
                PublicTrackingOptionsValidator
            >()
        );
        services
            .AddOptions<LifetimeStatsOptions>()
            .Bind(configuration.GetSection(LifetimeStatsOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<
                IValidateOptions<LifetimeStatsOptions>,
                LifetimeStatsOptionsValidator
            >()
        );
        // The leg and stay splitter's thresholds.
        services
            .AddOptions<SegmentOptions>()
            .Bind(configuration.GetSection(SegmentOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<
                IValidateOptions<SegmentOptions>,
                SegmentOptionsValidator
            >()
        );
        // D8: how new positions are processed (the delay and the lease).
        services
            .AddOptions<ProcessOptions>()
            .Bind(configuration.GetSection(ProcessOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<
                IValidateOptions<ProcessOptions>,
                ProcessOptionsValidator
            >()
        );

        // Owner settings; a stored value replaces the appsettings one for these
        // two (IOptionsMonitor consumers). The store is the host's (Cosmos,
        // SQLite or memory); a host with no storage at all reads defaults from
        // an empty in-memory one.
        services.TryAddSingleton<ISettingsReader>(
            provider => new SettingsReader(
                provider.GetService<ISettingsStore>()
                    ?? new InMemorySettingsStore(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetService<Microsoft.Extensions.Logging.ILogger<SettingsReader>>()
            )
        );
        // No people store in the host: the alert list cannot be changed at
        // all, because the service fails closed without the check.
        services.TryAddSingleton(provider => new SettingsService(
            provider.GetService<ISettingsStore>()
                ?? new InMemorySettingsStore(),
            provider.GetRequiredService<ISettingsReader>(),
            provider.GetRequiredService<IAuditLog>(),
            provider.GetServices<ISettingsOptionsCheck>(),
            provider.GetServices<ISettingChoiceSource>(),
            provider.GetRequiredService<TimeProvider>(),
            recipientsCheck: provider.GetService<IPeopleAlertStore>()
                is { } people
                ? new AlertRecipientsCheck(
                    people,
                    provider.GetRequiredService<ISettingsReader>()
                )
                : null,
            runLock: provider.GetService<IProcessRunStore>() is not null
                ? provider.GetService<RunLock>()
                : null
        ));
        services.AddSettingsBackedOptions<PublicTrackingOptions>(
            PublicTrackingOptions.SectionName
        );
        services.AddSettingsBackedOptions<LifetimeStatsOptions>(
            LifetimeStatsOptions.SectionName
        );
        services.AddSettingsBackedOptions<SegmentOptions>(
            SegmentOptions.SectionName
        );
        services.AddSettingsBackedOptions<ProcessOptions>(
            ProcessOptions.SectionName
        );

        // The two steps and the service that runs them in order; the command
        // line has no queue, so it asks for nothing.
        services.TryAddSingleton<IPositionZones>(GeoPositionZones.Instance);
        // The country of a segment is the country of the nearest GeoNames
        // place, read by range from the PMTiles file.
        services
            .AddOptions<PlacesOptions>()
            .Bind(configuration.GetSection(PlacesOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<
                IValidateOptions<PlacesOptions>,
                PlacesOptionsValidator
            >()
        );
        services.TryAddSingleton<IPmTilesProvider>(provider =>
            provider
                .GetRequiredService<IOptions<NashaOptions>>()
                .Value.Environment == NashaEnvironment.Local
                ? new FixedPmTilesProvider(
                    new PmTilesReader(
                        new LocalRangeSource(
                            provider
                                .GetRequiredService<IOptions<PlacesOptions>>()
                                .Value.ResolvedFile
                        )
                    )
                )
                : new ChosenGeoNamesFile(
                    provider
                        .GetRequiredService<BlobServiceClient>()
                        .GetBlobContainerClient(
                            provider
                                .GetRequiredService<IOptions<PlacesOptions>>()
                                .Value.ContainerName
                        ),
                    provider.GetRequiredService<ISettingsReader>()
                )
        );
        services.TryAddSingleton(provider => new GeoNamesCountries(
            provider.GetRequiredService<IPmTilesProvider>(),
            provider.GetService<Microsoft.Extensions.Logging.ILogger<GeoNamesCountries>>()
                ?? Microsoft
                    .Extensions
                    .Logging
                    .Abstractions
                    .NullLogger<GeoNamesCountries>
                    .Instance
        ));
        services.TryAddSingleton<IPositionCountries>(provider =>
            provider.GetRequiredService<GeoNamesCountries>()
        );
        services.TryAddSingleton<IRegionNames>(provider =>
            provider.GetRequiredService<GeoNamesCountries>()
        );
        services.TryAddSingleton<ILegStaySplitter, LegStaySplitter>();
        services.TryAddSingleton<SplitRulesSource>();
        services.TryAddTransient<PassageLogProcessor>();
        services.TryAddSingleton<IPublicPassageSource, PublicPassageSource>();
        services.TryAddTransient<LifetimeStatsProcessor>();
        services.TryAddSingleton<BoatTimeZoneDeriver>();
        services.TryAddSingleton<RunLock>();
        services.TryAddSingleton<ProcessRunner>();
        services.TryAddSingleton<ProcessRequestHandler>();
        services.TryAddSingleton<IProcessRequests, ManualProcessRequests>();
        services.AddSettingsBackedOptions<LogbookOptions>(
            LogbookOptions.SectionName
        );
        services.AddSettingsBackedOptions<LogbookOptions>(
            LogbookOptions.MaintenanceSectionName
        );
        services.AddSettingsBackedOptions<MediaOptions>(
            MediaOptions.SectionName
        );
        services.AddSettingsBackedOptions<SiteOptions>(SiteOptions.SectionName);

        // Logic takes TimeProvider so tests can drive time (safety-critical
        // code, CLAUDE.md).
        services.TryAddSingleton(TimeProvider.System);

        return services;
    }
}
