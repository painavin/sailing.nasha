/*
 * Module Name
 *
 *      ReadingsServices.cs
 *
 * Reference
 *
 *      docs/architecture/readings/readings.md section 3
 *      docs/architecture/readings/readings.md section 12
 *
 * Abstract
 *
 *      Which readings store each environment gets: Local is in memory, or a
 *      SQLite table when Nasha:Storage:Provider is Sqlite (never an Azure
 *      client); Test and Prod use the Cosmos `readings` container. Registers
 *      the options, the writer, the recorder, the feed and the default
 *      "not used" answer for IReadingsUsage. Call after AddNashaStorage.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using NashaLib.Common;
using NashaLib.Settings;

namespace NashaLib.Readings;

public static class ReadingsServices
{
    // TryAdd, so a host or a test registration added first wins over this.
    public static IServiceCollection AddNashaReadings(
        this IServiceCollection services,
        IConfiguration configuration
    )
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services
            .AddOptions<ReadingsOptions>()
            .Bind(configuration.GetSection(ReadingsOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<
                IValidateOptions<ReadingsOptions>,
                ReadingsOptionsValidator
            >()
        );
        services.AddSettingsBackedOptions<ReadingsOptions>(
            ReadingsOptions.SectionName
        );

        bool local =
            NashaEnvironments.TryParse(
                configuration[NashaOptions.EnvironmentKey],
                out NashaEnvironment environment
            )
            && environment == NashaEnvironment.Local;
        if (local)
        {
            services.TryAddSingleton<IReadingsStore>(provider =>
                StorageProviders.Resolve(
                    Options(provider).Provider,
                    NashaEnvironment.Local
                ) == StorageProvider.Sqlite
                    ? new DocumentReadingsStore(
                        new SqliteReadingDocuments(
                            provider.GetRequiredService<SqliteDatabase>(),
                            provider.GetRequiredService<TimeProvider>()
                        )
                    )
                    : new InMemoryReadingsStore(
                        provider.GetRequiredService<TimeProvider>()
                    )
            );
        }
        else
        {
            // Never a fallback to memory: a missing endpoint stops startup in
            // AddNashaStorage's validation.
            services.TryAddSingleton<IReadingsStore>(
                provider => new DocumentReadingsStore(
                    new CosmosReadingContainer(
                        provider
                            .GetRequiredService<CosmosClient>()
                            .GetContainer(
                                Options(provider).CosmosDatabase,
                                StorageOptions.ReadingsContainer
                            )
                    )
                )
            );
        }

        services.TryAddSingleton<IReadingsReader, ReadingsReader>();

        // The logbook registers its own answer first and wins.
        services.TryAddSingleton<IReadingsUsage, NotUsedReadingsUsage>();
        services.TryAddSingleton<ReadingsWriter>();
        services.TryAddSingleton<ReadingsRecorder>();
        services.TryAddSingleton<ReadingsFeed>();
        return services;
    }

    private static StorageOptions Options(IServiceProvider provider) =>
        provider.GetRequiredService<IOptions<StorageOptions>>().Value;
}
