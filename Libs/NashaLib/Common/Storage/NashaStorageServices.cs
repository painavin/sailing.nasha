/*
 * Module Name
 *
 *      NashaStorageServices.cs
 *
 * Reference
 *
 *      docs/architecture/tech-stack.md section 8
 *      docs/architecture/logbook/logbook.md section 1
 *      docs/architecture/common/storage.md section 2
 *      docs/architecture/tracking/position-data.md section 3
 *      docs/architecture/people/people.md section 1
 *      docs/architecture/tracking/gps-fix-serving.md section 6
 *      docs/architecture/settings/settings.md section 4
 *      docs/architecture/tracking/position-data.md section 9
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *
 * Abstract
 *
 *      Which stores each environment gets: Local is in memory, or a SQLite file
 *      when Nasha:Storage:Provider is Sqlite and never creates an Azure client
 *      (design rule 2: never production data); Test and Prod use the Cosmos
 *      `logbook` container and the write-once `audit` blob container, signed in
 *      with the app's managed identity; GPS fixes use the `telemetry`
 *      container.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using Azure.Core;
using Azure.Identity;
using Azure.Storage.Blobs;
using Azure.Storage.Queues;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NashaLib.Inventory;
using NashaLib.Logbook;
using NashaLib.Notify;
using NashaLib.People;
using NashaLib.Settings;
using NashaLib.Tracking;

namespace NashaLib.Common;

public static class NashaStorageServices
{
    // TryAdd, so a host or a test registration added first wins over these.
    public static IServiceCollection AddNashaStorage(
        this IServiceCollection services,
        IConfiguration configuration
    )
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        // The same lenient parse as EnvironmentGuard, so "local" can't mean
        // Local to NashaWeb but Azure to storage.
        bool parsed = NashaEnvironments.TryParse(
            configuration[NashaOptions.EnvironmentKey],
            out NashaEnvironment environment
        );
        if (parsed && environment == NashaEnvironment.Local)
        {
            return AddLocalStorage(services, configuration);
        }

        AddMediaOptions(services, configuration);

        // Never a fallback to memory: missing endpoints stop startup
        // (ValidateOnStart).
        services
            .AddOptions<StorageOptions>()
            .Bind(configuration.GetSection(StorageOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IValidateOptions<StorageOptions>>(
                new StorageOptionsValidator(parsed ? environment : null)
            )
        );

        // In Azure, AZURE_TOKEN_CREDENTIALS narrows this to the managed
        // identity (functionApp.bicep); elsewhere, your sign-in.
        services.TryAddSingleton<TokenCredential>(
            _ => new DefaultAzureCredential()
        );

        // One client per account for the app's lifetime, as both SDKs
        // recommend.
        services.TryAddSingleton(provider => new CosmosClient(
            Options(provider).CosmosEndpoint!.AbsoluteUri,
            provider.GetRequiredService<TokenCredential>(),
            CosmosClientSettings.CreateOptions()
        ));
        services.TryAddSingleton(provider => new BlobServiceClient(
            Options(provider).BlobEndpoint,
            provider.GetRequiredService<TokenCredential>()
        ));
        // The processing queue is declared in Bicep; base64 is what the
        // Functions queue trigger reads.
        services.TryAddSingleton(provider => new QueueServiceClient(
            QueueEndpointOf(Options(provider)),
            provider.GetRequiredService<TokenCredential>(),
            new QueueClientOptions
            {
                MessageEncoding = QueueMessageEncoding.Base64,
            }
        ));
        services.TryAddSingleton<IProcessQueue>(
            provider => new AzureProcessQueue(
                provider.GetRequiredService<QueueServiceClient>()
            )
        );

        services.TryAddSingleton<ILogbookDocuments>(
            provider => new CosmosLogbookContainer(
                provider
                    .GetRequiredService<CosmosClient>()
                    .GetContainer(
                        Options(provider).CosmosDatabase,
                        StorageOptions.LogbookContainer
                    )
            )
        );
        services.TryAddSingleton<ILogbookStore>(
            provider => new CosmosLogbookStore(
                provider.GetRequiredService<ILogbookDocuments>(),
                provider.GetRequiredService<TimeProvider>()
            )
        );
        services.TryAddSingleton<INoteCostSource>(provider =>
            (INoteCostSource)provider.GetRequiredService<ILogbookStore>()
        );
        services.TryAddSingleton<IStorageWarmUp>(provider => new CosmosWarmUp(
            provider
                .GetRequiredService<CosmosClient>()
                .GetContainer(
                    Options(provider).CosmosDatabase,
                    StorageOptions.LogbookContainer
                )
        ));
        // The people list is built from sign-ins, in the same container.
        services.TryAddSingleton<CosmosPeopleStore>(
            provider => new CosmosPeopleStore(
                provider.GetRequiredService<ILogbookDocuments>(),
                provider.GetRequiredService<TimeProvider>()
            )
        );
        services.TryAddSingleton<IPeopleDirectory>(provider =>
            provider.GetRequiredService<CosmosPeopleStore>()
        );
        services.TryAddSingleton<IPeopleRecorder>(provider =>
            provider.GetRequiredService<CosmosPeopleStore>()
        );
        services.TryAddSingleton<IPeopleAlertStore>(provider =>
            provider.GetRequiredService<CosmosPeopleStore>()
        );
        // The derived lifetime stats are one document in the same container, in
        // the vessel's partition.
        services.TryAddSingleton<ILifetimeStatsStore>(
            provider => new CosmosLifetimeStatsStore(
                provider.GetRequiredService<ILogbookDocuments>()
            )
        );
        // D0: track segments (legs and stays), private, the same way.
        services.TryAddSingleton<ISegmentStore>(
            provider => new CosmosSegmentStore(
                provider.GetRequiredService<ILogbookDocuments>()
            )
        );
        // D8: the run record (lock, lease, requested flag) in the same
        // container.
        services.TryAddSingleton<IProcessRunStore>(
            provider => new CosmosProcessRunStore(
                provider.GetRequiredService<ILogbookDocuments>()
            )
        );
        // Owner settings, one document per area in the same container.
        services.TryAddSingleton<ISettingsStore>(
            provider => new CosmosSettingsStore(
                provider.GetRequiredService<ILogbookDocuments>()
            )
        );
        services.TryAddSingleton<IInventoryStore>(
            provider => new CosmosInventoryStore(
                provider.GetRequiredService<ILogbookDocuments>()
            )
        );
        // GPS fixes in their own container, which this never creates.
        services.TryAddSingleton<IGpsFixStore>(
            provider => new CosmosGpsFixStore(
                new CosmosGpsFixContainer(
                    provider
                        .GetRequiredService<CosmosClient>()
                        .GetContainer(
                            Options(provider).CosmosDatabase,
                            StorageOptions.TelemetryContainer
                        )
                ),
                provider.GetRequiredService<TimeProvider>()
            )
        );
        // The index write failure is logged as an error.
        services.AddLogging();
        // The blobs are the record; the Cosmos `audit` container is the copy
        // searches read, written after the blob and filled again from it.
        services.TryAddSingleton<CosmosAuditIndex>(
            provider => new CosmosAuditIndex(
                new CosmosAuditContainer(
                    provider
                        .GetRequiredService<CosmosClient>()
                        .GetContainer(
                            Options(provider).CosmosDatabase,
                            StorageOptions.AuditIndexContainer
                        )
                )
            )
        );
        services.TryAddSingleton<IAuditIndex>(provider =>
            provider.GetRequiredService<CosmosAuditIndex>()
        );
        services.TryAddSingleton<IAuditSearch>(provider =>
            provider.GetRequiredService<CosmosAuditIndex>()
        );
        services.TryAddSingleton<IAuditRecordSource>(
            provider => new BlobAuditSource(
                provider
                    .GetRequiredService<BlobServiceClient>()
                    .GetBlobContainerClient(StorageOptions.AuditContainer)
            )
        );
        services.TryAddSingleton<IAuditImportedSource>(provider =>
            (BlobAuditSource)provider.GetRequiredService<IAuditRecordSource>()
        );
        services.TryAddSingleton<IAuditImportTarget>(
            provider => new BlobAuditImportTarget(
                provider
                    .GetRequiredService<BlobServiceClient>()
                    .GetBlobContainerClient(StorageOptions.AuditContainer),
                provider.GetRequiredService<IAuditIndex>(),
                provider
                    .GetRequiredService<ILoggerFactory>()
                    .CreateLogger<BlobAuditImportTarget>()
            )
        );
        services.TryAddSingleton<IAuditLog>(provider => new BlobAuditLog(
            provider
                .GetRequiredService<BlobServiceClient>()
                .GetBlobContainerClient(StorageOptions.AuditContainer),
            provider.GetRequiredService<IAuditIndex>(),
            provider
                .GetRequiredService<ILoggerFactory>()
                .CreateLogger<BlobAuditLog>()
        ));

        // The Pushover token lives in Key Vault (read with
        // Secrets User, written with a set-secret-only role); the vault name is
        // required, so a missing one stops startup. The last test alarm is one
        // document in the logbook container.
        services
            .AddOptions<SecretStoreOptions>()
            .Bind(configuration.GetSection(SecretStoreOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<
                IValidateOptions<SecretStoreOptions>,
                SecretStoreOptionsValidator
            >()
        );
        services.TryAddSingleton<ISecretStore>(
            provider => new KeyVaultSecretStore(
                provider.GetRequiredService<IOptions<SecretStoreOptions>>(),
                provider.GetRequiredService<TokenCredential>(),
                provider.GetRequiredService<TimeProvider>()
            )
        );
        services.TryAddSingleton<ITestAlarmStore>(
            provider => new CosmosTestAlarmStore(
                provider.GetRequiredService<ILogbookDocuments>()
            )
        );
        services.TryAddSingleton<IMediaStore>(provider => new BlobMediaStore(
            provider.GetRequiredService<BlobServiceClient>(),
            provider
                .GetRequiredService<BlobServiceClient>()
                .GetBlobContainerClient(StorageOptions.MediaContainer),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<IOptionsMonitor<MediaOptions>>()
        ));

        // Raw position payloads in the private `raw` container.
        services.TryAddSingleton<IRawPayloadStore>(
            provider => new BlobRawPayloadStore(
                provider
                    .GetRequiredService<BlobServiceClient>()
                    .GetBlobContainerClient(StorageOptions.RawContainer)
            )
        );
        services.TryAddSingleton<IGpsFixIngest>(provider => new GpsFixIngest(
            provider.GetRequiredService<IGpsFixStore>(),
            provider.GetRequiredService<IRawPayloadStore>(),
            provider.GetRequiredService<IAuditLog>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<IProcessRequests>(),
            provider.GetRequiredService<ISegmentStore>()
        ));

        return services;
    }

    private static void AddMediaOptions(
        IServiceCollection services,
        IConfiguration configuration
    )
    {
        services
            .AddOptions<MediaOptions>()
            .Bind(configuration.GetSection(MediaOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<
                IValidateOptions<MediaOptions>,
                MediaOptionsValidator
            >()
        );
    }

    // Memory or Sqlite, chosen by Nasha:Storage:Provider on first use, so a bad
    // value fails loudly (validation) and never falls back. SqliteDatabase is
    // registered only here: Test and Prod have no way to reach it.
    private static IServiceCollection AddLocalStorage(
        IServiceCollection services,
        IConfiguration configuration
    )
    {
        AddMediaOptions(services, configuration);
        services
            .AddOptions<StorageOptions>()
            .Bind(configuration.GetSection(StorageOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IValidateOptions<StorageOptions>>(
                new StorageOptionsValidator(NashaEnvironment.Local)
            )
        );

        services.TryAddSingleton(provider => new SqliteDatabase(
            SqliteDatabase.ResolvePath(
                Options(provider).SqlitePath,
                Environment.CurrentDirectory,
                AppContext.BaseDirectory
            )
        ));
        services.TryAddSingleton<SqliteLogbookDocuments>(
            provider => new SqliteLogbookDocuments(
                provider.GetRequiredService<SqliteDatabase>(),
                provider.GetRequiredService<TimeProvider>()
            )
        );

        services.TryAddSingleton<IStorageWarmUp, NoStorageWarmUp>();
        // The raw seam the one-off logbook commands read; null (and the
        // commands refuse) when the store is in memory.
        services.TryAddSingleton<ILogbookDocuments>(provider =>
            IsSqlite(provider)
                ? provider.GetRequiredService<SqliteLogbookDocuments>()
                : null!
        );
        services.TryAddSingleton<ILogbookStore>(provider =>
            IsSqlite(provider)
                ? new CosmosLogbookStore(
                    provider.GetRequiredService<SqliteLogbookDocuments>(),
                    provider.GetRequiredService<TimeProvider>()
                )
                : new InMemoryLogbookStore()
        );
        services.TryAddSingleton<INoteCostSource>(provider =>
            (INoteCostSource)provider.GetRequiredService<ILogbookStore>()
        );
        // One people store behind both interfaces, so a recorded sign-in is
        // what the directory lists.
        services.TryAddSingleton(provider =>
            IsSqlite(provider)
                ? new LocalPeople(
                    new CosmosPeopleStore(
                        provider.GetRequiredService<SqliteLogbookDocuments>(),
                        provider.GetRequiredService<TimeProvider>()
                    )
                )
                : new LocalPeople(
                    new InMemoryPeopleStore(
                        provider.GetRequiredService<TimeProvider>()
                    )
                )
        );
        services.TryAddSingleton(provider =>
            provider.GetRequiredService<LocalPeople>().Directory
        );
        services.TryAddSingleton(provider =>
            provider.GetRequiredService<LocalPeople>().Recorder
        );
        services.TryAddSingleton(provider =>
            provider.GetRequiredService<LocalPeople>().AlertStore
        );
        services.TryAddSingleton<IGpsFixStore>(provider =>
            IsSqlite(provider)
                ? new SqliteGpsFixStore(
                    provider.GetRequiredService<SqliteDatabase>()
                )
                : new InMemoryGpsFixStore()
        );
        services.TryAddSingleton<ILifetimeStatsStore>(provider =>
            IsSqlite(provider)
                ? new CosmosLifetimeStatsStore(
                    provider.GetRequiredService<SqliteLogbookDocuments>()
                )
                : new InMemoryLifetimeStatsStore()
        );
        services.TryAddSingleton<ISegmentStore>(provider =>
            IsSqlite(provider)
                ? new CosmosSegmentStore(
                    provider.GetRequiredService<SqliteLogbookDocuments>()
                )
                : new InMemorySegmentStore()
        );
        services.TryAddSingleton<IProcessRunStore>(provider =>
            IsSqlite(provider)
                ? new CosmosProcessRunStore(
                    provider.GetRequiredService<SqliteLogbookDocuments>()
                )
                : new InMemoryProcessRunStore()
        );
        // Local has no queue trigger: messages wait in memory and NashaWeb's
        // worker runs the same handler.
        services.TryAddSingleton<InProcessProcessQueue>(
            provider => new InProcessProcessQueue(
                provider.GetRequiredService<TimeProvider>()
            )
        );
        services.TryAddSingleton<IProcessQueue>(provider =>
            provider.GetRequiredService<InProcessProcessQueue>()
        );
        services.TryAddSingleton<ISettingsStore>(provider =>
            IsSqlite(provider)
                ? new CosmosSettingsStore(
                    provider.GetRequiredService<SqliteLogbookDocuments>()
                )
                : new InMemorySettingsStore()
        );
        services.TryAddSingleton<IInventoryStore>(provider =>
            IsSqlite(provider)
                ? new CosmosInventoryStore(
                    provider.GetRequiredService<SqliteLogbookDocuments>()
                )
                : new InMemoryInventoryStore()
        );
        services.TryAddSingleton<IAuditLog>(provider =>
            IsSqlite(provider)
                ? new SqliteAuditLog(
                    provider.GetRequiredService<SqliteDatabase>()
                )
                : new InMemoryAuditLog()
        );
        // Local searches the store the entries are written to.
        services.TryAddSingleton<IAuditSearch>(provider =>
            (IAuditSearch)provider.GetRequiredService<IAuditLog>()
        );
        // Import and export go to and from the same store.
        services.TryAddSingleton<IAuditImportTarget>(provider =>
            IsSqlite(provider)
                ? (IAuditImportTarget)
                    new SqliteAuditImportTarget(
                        provider.GetRequiredService<SqliteDatabase>()
                    )
                : (InMemoryAuditLog)provider.GetRequiredService<IAuditLog>()
        );
        services.TryAddSingleton<IAuditRecordSource>(provider =>
            IsSqlite(provider)
                ? (IAuditRecordSource)
                    new SqliteAuditSource(
                        provider.GetRequiredService<SqliteDatabase>()
                    )
                : (InMemoryAuditLog)provider.GetRequiredService<IAuditLog>()
        );
        // A `secrets` table in the local database (development
        // only), else memory; and the last test alarm.
        services.TryAddSingleton<ISecretStore>(provider =>
            IsSqlite(provider)
                ? new SqliteSecretStore(
                    provider.GetRequiredService<SqliteDatabase>(),
                    provider.GetRequiredService<TimeProvider>()
                )
                : new InMemorySecretStore()
        );
        services.TryAddSingleton<ITestAlarmStore>(provider =>
            IsSqlite(provider)
                ? new CosmosTestAlarmStore(
                    provider.GetRequiredService<SqliteLogbookDocuments>()
                )
                : new InMemoryTestAlarmStore()
        );

        // Files are rows of the blobs table with Sqlite, else in memory;
        // NashaWeb's Local-only route is the other half.
        services.TryAddSingleton(provider => new SqliteBlobs(
            provider.GetRequiredService<SqliteDatabase>(),
            provider.GetRequiredService<TimeProvider>()
        ));
        services.TryAddSingleton<LocalMediaStoreBase>(provider =>
            IsSqlite(provider)
                ? new SqliteMediaStore(
                    provider.GetRequiredService<SqliteBlobs>(),
                    provider.GetRequiredService<TimeProvider>(),
                    provider.GetRequiredService<IOptionsMonitor<MediaOptions>>()
                )
                : new InMemoryMediaStore(
                    provider.GetRequiredService<TimeProvider>(),
                    provider.GetRequiredService<IOptionsMonitor<MediaOptions>>()
                )
        );
        services.TryAddSingleton<IMediaStore>(provider =>
            provider.GetRequiredService<LocalMediaStoreBase>()
        );
        services.TryAddSingleton<ILocalMediaEndpoint>(provider =>
            provider.GetRequiredService<LocalMediaStoreBase>()
        );

        services.TryAddSingleton<ILocalSiteFiles>(provider =>
            IsSqlite(provider)
                ? new SqliteSiteFiles(
                    provider.GetRequiredService<SqliteBlobs>()
                )
                : new EmptySiteFiles()
        );
        services.TryAddSingleton<IRawPayloadStore>(provider =>
            IsSqlite(provider)
                ? new SqliteRawPayloadStore(
                    provider.GetRequiredService<SqliteBlobs>()
                )
                : new InMemoryRawPayloadStore()
        );
        services.TryAddSingleton<IGpsFixIngest>(provider => new GpsFixIngest(
            provider.GetRequiredService<IGpsFixStore>(),
            provider.GetRequiredService<IRawPayloadStore>(),
            provider.GetRequiredService<IAuditLog>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<IProcessRequests>(),
            provider.GetRequiredService<ISegmentStore>()
        ));
        return services;
    }

    private sealed record LocalPeople(
        IPeopleDirectory Directory,
        IPeopleRecorder Recorder,
        IPeopleAlertStore AlertStore
    )
    {
        public LocalPeople(InMemoryPeopleStore store)
            : this(store, store, store) { }

        public LocalPeople(CosmosPeopleStore store)
            : this(store, store, store) { }
    }

    // The queue host is the blob host with "queue" for "blob" unless set;
    // neither set stops the first use, never a fallback.
    private static Uri QueueEndpointOf(StorageOptions options) =>
        options.QueueEndpoint
        ?? (
            options.BlobEndpoint is { } blob
                ? new Uri(
                    blob.AbsoluteUri.Replace(
                        ".blob.",
                        ".queue.",
                        StringComparison.Ordinal
                    )
                )
                : throw new InvalidOperationException(
                    $"{StorageOptions.SectionName}:QueueEndpoint (or BlobEndpoint) must name the storage account."
                )
        );

    private static bool IsSqlite(IServiceProvider provider) =>
        StorageProviders.Resolve(
            Options(provider).Provider,
            NashaEnvironment.Local
        ) == StorageProvider.Sqlite;

    private static StorageOptions Options(IServiceProvider provider) =>
        provider.GetRequiredService<IOptions<StorageOptions>>().Value;
}
