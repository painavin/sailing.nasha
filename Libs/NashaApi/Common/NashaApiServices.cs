/*
 * Module Name
 *
 *      NashaApiServices.cs
 *
 * Reference
 *
 *      docs/architecture/notify/alarm-delivery.md section 6
 *      docs/architecture/common/observability.md section 3
 *      docs/architecture/boat/boat-checkin.md section 2
 *
 * Abstract
 *
 *      DI registration for the API operations, shared by every host.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Diagnostics;
using Azure.Storage.Blobs;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Common.Visits;
using NashaLib.Content;
using NashaLib.Logbook;
using NashaLib.Mapping.GeoNames;
using NashaLib.Notify;
using NashaLib.Readings;
using NashaLib.Settings;
using NashaLib.Tracking;

namespace NashaApi;

public static class NashaApiServices
{
    public static IServiceCollection AddNashaApi(
        this IServiceCollection services,
        IConfiguration configuration,
        ServiceIdentity identity
    )
    {
        ArgumentNullException.ThrowIfNull(identity);

        services.AddNashaLib(configuration);
        // The API hosts only: the CLI has no stores yet, so it needs no storage
        // endpoints to start.
        services.AddNashaStorage(configuration);
        services.AddNashaContent(configuration);
        // Before Readings, so the logbook's answer replaces its default.
        services.AddSingleton<IReadingsUsage, LogbookReadingsUsage>();
        services.AddNashaReadings(configuration);
        // Pushover, the alarm email and the test alarm.
        services.AddNashaNotify(configuration);
        services.AddSingleton(identity);
        services.AddHostedService<StorageWarmUpService>();
        services.AddLogging();
        services
            .AddOptions<RateLimiterOptions>()
            .Bind(configuration.GetSection(RateLimiterOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<
                IValidateOptions<RateLimiterOptions>,
                RateLimiterOptionsValidator
            >()
        );
        services.AddSingleton<IRateLimiter, RateLimiter>();
        services.AddSingleton<HealthApi>();
        services.AddSingleton<PrincipalReader>();
        services.AddSingleton<CrossSiteCheck>();
        services.AddSingleton<RoleGuard>();
        services.AddSingleton<RolesApi>();
        services.AddSingleton<MeApi>();

        services.AddSingleton<LogbookApi>();
        services.AddSingleton<InventoryApi>();
        services.AddSingleton<MoneyApi>();
        services.AddSingleton<InventoryFiles>();
        services.AddSingleton<InventoryMediaApi>();
        services.AddSingleton<ContentApi>();
        services.AddSingleton<ReadingsApi>();
        services.AddSingleton<TrackingApi>();
        services.AddSingleton<SegmentsApi>();
        services.AddSingleton<StatsApi>();
        services.AddSingleton<ProcessApi>();
        services.AddSingleton<PassageVisibilityApi>();
        services.AddSingleton<StayKindApi>();
        services.AddSingleton<OwnerLegEnd>();
        services.AddSingleton<OwnerEndApi>();
        services.AddSingleton<PublicPassagesApi>(provider =>
            ActivatorUtilities
                .CreateInstance<PublicPassagesApi>(provider)
                .WatchSettings(provider.GetRequiredService<ISettingsReader>())
        );
        services.AddSingleton<IPublicAnswerCache>(provider =>
            provider.GetRequiredService<PublicPassagesApi>()
        );
        services.AddSingleton<PublicSiteApi>(provider =>
            ActivatorUtilities
                .CreateInstance<PublicSiteApi>(provider)
                .WatchSettings()
        );
        services.AddSingleton<
            ITimelapsePublicLegs,
            PublicPassagesTimelapseLegs
        >();
        services.AddSingleton<TimelapseApi>();
        services.AddSingleton<SettingsApi>();
        services.AddSingleton<TestAlarmApi>();

        // Who can be alerted and how a person subscribes. The people store is
        // storage's; the Pushover client and the secret store come with the
        // alarm delivery. Built on first use, so a host without them still
        // starts and only these routes fail.
        services.TryAddSingleton<IAlertRecipients>(provider =>
            ActivatorUtilities.CreateInstance<AlertRecipients>(provider)
        );
        services.TryAddSingleton(provider =>
            ActivatorUtilities.CreateInstance<PushoverSubscriptions>(provider)
        );
        services.TryAddSingleton(provider =>
            ActivatorUtilities.CreateInstance<AlertPeopleAdmin>(provider)
        );
        services.AddSingleton(provider =>
            ActivatorUtilities.CreateInstance<AlertsApi>(provider)
        );

        // D8: the API hosts ask for processing after new GPS fixes; the command
        // line keeps the manual default.
        services.Replace(
            ServiceDescriptor.Singleton<IProcessRequests>(
                provider => new ProcessRequests(
                    provider.GetRequiredService<IProcessRunStore>(),
                    provider.GetRequiredService<IProcessQueue>(),
                    provider.GetRequiredService<IAuditLog>(),
                    provider.GetRequiredService<
                        IOptionsMonitor<ProcessOptions>
                    >(),
                    provider.GetRequiredService<TimeProvider>(),
                    provider.GetRequiredService<ILogger<ProcessRequests>>()
                )
            )
        );
        services.AddSingleton<NashaLib.Settings.ISettingChoiceSource>(
            provider => new DatedFileChoiceSource(
                DatedFileKind.MapTiles(PublicFilesRoutes.BasemapContainer),
                provider.GetRequiredService<Lazy<BlobServiceClient>>(),
                provider.GetRequiredService<IOptions<NashaOptions>>()
            )
        );
        services.AddSingleton<NashaLib.Settings.ISettingChoiceSource>(
            provider => new DatedFileChoiceSource(
                DatedFileKind.GeoNames(
                    provider
                        .GetRequiredService<IOptions<PlacesOptions>>()
                        .Value.ContainerName
                ),
                provider.GetRequiredService<Lazy<BlobServiceClient>>(),
                provider.GetRequiredService<IOptions<NashaOptions>>()
            )
        );
        services.AddSingleton<NashaLib.Settings.ISettingChoiceSource>(
            provider => new DatedFileChoiceSource(
                DatedFileKind.Seamap(PublicFilesRoutes.BasemapContainer),
                provider.GetRequiredService<Lazy<BlobServiceClient>>(),
                provider.GetRequiredService<IOptions<NashaOptions>>()
            )
        );
        services.AddHostedService<SettingsRefreshService>();

        services
            .AddOptions<PublicFilesOptions>()
            .Bind(configuration.GetSection(PublicFilesOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<
                IValidateOptions<PublicFilesOptions>,
                PublicFilesOptionsValidator
            >()
        );
        services.AddSingleton(provider => new Lazy<BlobServiceClient>(
            provider.GetRequiredService<BlobServiceClient>
        ));
        services.AddSettingsBackedOptions<PublicFilesOptions>(
            PublicFilesOptions.SectionName
        );
        services.AddSingleton(provider =>
        {
            Lazy<BlobServiceClient> lazyService = provider.GetRequiredService<
                Lazy<BlobServiceClient>
            >();
            return new ContainerReadTokens(
                name => ContainerSource.ForBlob(lazyService, name),
                provider.GetRequiredService<
                    IOptionsMonitor<PublicFilesOptions>
                >(),
                provider.GetRequiredService<TimeProvider>()
            );
        });
        services.AddSingleton<LocalPublicFiles>();
        services.AddSingleton<IPublicContainerProfile, BasemapProfile>();
        services.AddSingleton<PublicFilesApi>();
        services.AddHostedService<PublicFilesWarmUpService>();
        services.AddHostedService<GeoNamesWarmUpService>();
        services.AddSingleton<ClientLogApi>();

        // Visit telemetry: the beacon (Application Insights in Azure, a log
        // line in Local) and the Owner's numbers.
        services.AddNashaVisits(configuration);
        services.TryAddSingleton<IVisitSink>(provider =>
            provider
                .GetRequiredService<IOptions<NashaOptions>>()
                .Value.Environment == NashaEnvironment.Local
                ? ActivatorUtilities.CreateInstance<LogVisitSink>(provider)
                : ActivatorUtilities.CreateInstance<ApplicationInsightsVisitSink>(
                    provider
                )
        );
        services.AddSingleton<VisitsApi>();
        services.AddSingleton<VisitStatsApi>();
        services.AddSingleton<AuditSearchApi>();
        // Request timing and the host-start line.
        services.AddSingleton(provider => new ProcessInfo(
            Process.GetCurrentProcess().StartTime.ToUniversalTime(),
            configuration["WEBSITE_INSTANCE_ID"] ?? Environment.MachineName,
            provider.GetRequiredService<TimeProvider>()
        ));
        services.AddSingleton<ApiTiming>();
        services.AddSingleton<DependencyTimingListener>();
        services.AddHostedService<HostStartLogger>();

        // Boats sign in to Entra; a malformed tenant or client ID stops
        // startup.
        services
            .AddOptions<BoatAuthOptions>()
            .Bind(configuration.GetSection(BoatAuthOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<
                IValidateOptions<BoatAuthOptions>,
                BoatAuthOptionsValidator
            >()
        );
        services.TryAddSingleton<BaseConfigurationManager>(provider =>
            CreateEntraMetadata(
                provider.GetRequiredService<IOptions<BoatAuthOptions>>().Value
            )
        );
        services.AddSingleton<BoatTokenValidator>();
        services.AddSingleton<BoatTrialApi>();

        return services;
    }

    // Caches Entra's signing keys and refreshes them on an unknown key ID, so
    // key rollover needs no deploy.
    private static BaseConfigurationManager CreateEntraMetadata(
        BoatAuthOptions options
    ) =>
        options.IsConfigured
            ? new ConfigurationManager<OpenIdConnectConfiguration>(
                options.MetadataAddress,
                new OpenIdConnectConfigurationRetriever(),
                new HttpDocumentRetriever { RequireHttps = true }
            )
            // Never read: BoatTokenValidator refuses before fetching keys when
            // no tenant is configured.
            : new StaticConfigurationManager<OpenIdConnectConfiguration>(
                new OpenIdConnectConfiguration()
            );
}
