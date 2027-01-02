/*
 * Module Name
 *
 *      ExportCoreServices.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 12
 *
 * Abstract
 *
 *      The documents and files exporters, the stores they read (Cosmos and Blob
 *      in Test and Prod, SQLite or memory in Local) and the export and
 *      verify verbs.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using Azure.Storage.Blobs;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NashaLib.Common;

namespace NashaLib.Export;

internal static class ExportCoreServices
{
    private const string SiteContainer = SqliteSiteFiles.Container;

    public static IServiceCollection AddExportCore(
        this IServiceCollection services
    )
    {
        services.AddTransient<ExportCommand>();
        services.AddTransient<ArchiveVerifyCommand>();
        services.AddSingleton<IArchiveExporter, DocumentsExporter>();
        services.AddSingleton<IArchiveExporter, FilesExporter>();
        services.AddSingleton<IArchiveExporter>(
            provider => new AuditPartExporter(
                new Lazy<IAuditRecordSource>(() =>
                    provider.GetRequiredService<IAuditRecordSource>()
                )
            )
        );
        services.AddSingleton(provider => new RequestUnitPacer(
            provider.GetRequiredService<TimeProvider>()
        ));
        foreach (
            string container in ExportCatalog.Included(CatalogStore.Cosmos)
        )
        {
            services.AddSingleton(provider =>
                CreateSource(provider, container)
            );
        }

        services.AddSingleton(CreateBlobs);
        services.AddSingleton(CreateDiscovery);
        return services;
    }

    private static IExportDocumentSource CreateSource(
        IServiceProvider provider,
        string container
    )
    {
        if (!IsAzure(provider))
        {
            return IsSqlite(provider)
                ? new SqliteExportDocumentSource(
                    container,
                    SqliteQueryOf(container),
                    provider.GetRequiredService<SqliteDatabase>(),
                    provider.GetRequiredService<TimeProvider>()
                )
                : new InMemoryExportDocumentSource(container);
        }

        return new CosmosExportDocumentSource(
            container,
            new CosmosExportContainer(
                provider
                    .GetRequiredService<CosmosClient>()
                    .GetContainer(Storage(provider).CosmosDatabase, container),
                CosmosExportContainer.VesselKey
            ),
            provider.GetRequiredService<RequestUnitPacer>(),
            provider.GetRequiredService<TimeProvider>()
        );
    }

    private static IExportBlobs CreateBlobs(IServiceProvider provider)
    {
        if (IsAzure(provider))
        {
            return new AzureExportBlobs(
                provider.GetRequiredService<BlobServiceClient>()
            );
        }

        if (!IsSqlite(provider))
        {
            return new InMemoryExportBlobs();
        }

        return new SqliteExportBlobs(
            provider.GetRequiredService<SqliteBlobs>(),
            new HashSet<string>(StringComparer.Ordinal)
            {
                StorageOptions.MediaContainer,
                StorageOptions.RawContainer,
                SiteContainer,
            }
        );
    }

    private static IExportContainerDiscovery CreateDiscovery(
        IServiceProvider provider
    ) =>
        IsAzure(provider)
            ? new AzureExportContainerDiscovery(
                provider.GetRequiredService<CosmosClient>(),
                Storage(provider).CosmosDatabase,
                provider.GetRequiredService<BlobServiceClient>()
            )
            : new LocalExportContainerDiscovery();

    private static SqliteExportQuery SqliteQueryOf(string container) =>
        container switch
        {
            StorageOptions.LogbookContainer => SqliteExportQueries.Logbook,
            StorageOptions.ContentContainer => SqliteExportQueries.Content,
            StorageOptions.ReadingsContainer => SqliteExportQueries.Readings,
            StorageOptions.TelemetryContainer => SqliteExportQueries.Telemetry,
            _ => throw new InvalidOperationException(
                $"No SQLite table is known for the {container} container."
            ),
        };

    private static bool IsAzure(IServiceProvider provider) =>
        provider.GetRequiredService<IOptions<NashaOptions>>().Value.Environment
        != NashaEnvironment.Local;

    private static bool IsSqlite(IServiceProvider provider) =>
        StorageProviders.Resolve(
            Storage(provider).Provider,
            NashaEnvironment.Local
        ) == StorageProvider.Sqlite;

    private static StorageOptions Storage(IServiceProvider provider) =>
        provider.GetRequiredService<IOptions<StorageOptions>>().Value;
}
