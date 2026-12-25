/*
 * Module Name
 *
 *      ImportTargetFactory.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 12
 *
 * Abstract
 *
 *      Picks each container's import target for the running environment: Cosmos on Prod, SQLite or memory on Local.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NashaLib.Common;
using NashaLib.Content;
using NashaLib.Logbook;
using NashaLib.Readings;
using NashaLib.Tracking;

namespace NashaLib.Export;

internal static class ImportTargetFactory
{
    public static readonly IReadOnlyList<string> Containers =
    [
        StorageOptions.LogbookContainer,
        StorageOptions.ContentContainer,
        StorageOptions.ReadingsContainer,
        StorageOptions.TelemetryContainer,
    ];

    public static IImportDocumentTarget Create(
        IServiceProvider provider,
        string container
    )
    {
        StorageOptions options = provider
            .GetRequiredService<IOptions<StorageOptions>>()
            .Value;
        NashaEnvironment environment = provider
            .GetRequiredService<IOptions<NashaOptions>>()
            .Value.Environment;
        if (environment == NashaEnvironment.Local)
        {
            return
                StorageProviders.Resolve(
                    options.Provider,
                    NashaEnvironment.Local
                ) == StorageProvider.Sqlite
                ? Sqlite(provider, container)
                : new MemoryImportTarget(container);
        }

        return Cosmos(provider, options, container);
    }

    private static IImportDocumentTarget Sqlite(
        IServiceProvider provider,
        string container
    )
    {
        SqliteDatabase database = provider.GetRequiredService<SqliteDatabase>();
        return container switch
        {
            StorageOptions.LogbookContainer => new LogbookImportTarget(
                provider.GetRequiredService<SqliteLogbookDocuments>()
            ),
            StorageOptions.ContentContainer => new PostImportTarget(
                new SqlitePostDocuments(database)
            ),
            StorageOptions.ReadingsContainer => new ReadingImportTarget(
                new SqliteReadingDocuments(
                    database,
                    provider.GetRequiredService<TimeProvider>()
                )
            ),
            _ => new GpsFixImportTarget(
                provider.GetRequiredService<IGpsFixStore>()
            ),
        };
    }

    private static IImportDocumentTarget Cosmos(
        IServiceProvider provider,
        StorageOptions options,
        string container
    )
    {
        CosmosClient client = provider.GetRequiredService<CosmosClient>();
        return container switch
        {
            StorageOptions.LogbookContainer => new LogbookImportTarget(
                provider.GetRequiredService<ILogbookDocuments>()
            ),
            StorageOptions.ContentContainer => new PostImportTarget(
                new CosmosPostContainer(
                    client.GetContainer(options.CosmosDatabase, container)
                )
            ),
            StorageOptions.ReadingsContainer => new ReadingImportTarget(
                new CosmosReadingContainer(
                    client.GetContainer(options.CosmosDatabase, container)
                )
            ),
            _ => new GpsFixImportTarget(
                provider.GetRequiredService<IGpsFixStore>()
            ),
        };
    }
}
