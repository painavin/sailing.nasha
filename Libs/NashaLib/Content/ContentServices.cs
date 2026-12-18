/*
 * Module Name
 *
 *      ContentServices.cs
 *
 * Reference
 *
 *      docs/architecture/content/post-storage.md section 6
 *
 * Abstract
 *
 *      Which post store each environment gets: Local is in memory, or a SQLite
 *      file when Nasha:Storage:Provider is Sqlite (never an Azure client); Test
 *      and Prod use the Cosmos `content` container. Call after AddNashaStorage.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using Azure.Core;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using NashaLib.Common;

namespace NashaLib.Content;

public static class ContentServices
{
    // TryAdd, so a host or a test registration added first wins over this.
    public static IServiceCollection AddNashaContent(
        this IServiceCollection services,
        IConfiguration configuration
    )
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        // The same lenient parse as AddNashaStorage, so both agree on whether
        // this is Local.
        bool local =
            NashaEnvironments.TryParse(
                configuration[NashaOptions.EnvironmentKey],
                out NashaEnvironment environment
            )
            && environment == NashaEnvironment.Local;
        if (local)
        {
            services.TryAddSingleton<IPostStore>(provider =>
                StorageProviders.Resolve(
                    Options(provider).Provider,
                    NashaEnvironment.Local
                ) == StorageProvider.Sqlite
                    ? new CosmosPostStore(
                        new SqlitePostDocuments(
                            provider.GetRequiredService<SqliteDatabase>()
                        )
                    )
                    : new InMemoryPostStore()
            );
            return services;
        }

        // Never a fallback to memory: a missing endpoint stops startup in
        // AddNashaStorage's validation.
        services.TryAddSingleton<IPostStore>(provider => new CosmosPostStore(
            new CosmosPostContainer(
                provider
                    .GetRequiredService<CosmosClient>()
                    .GetContainer(
                        Options(provider).CosmosDatabase,
                        StorageOptions.ContentContainer
                    )
            )
        ));
        return services;
    }

    private static StorageOptions Options(IServiceProvider provider) =>
        provider.GetRequiredService<IOptions<StorageOptions>>().Value;
}
