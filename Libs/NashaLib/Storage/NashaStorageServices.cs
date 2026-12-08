/*
 * Module Name
 *
 *      NashaStorageServices.cs
 *
 * Abstract
 *
 *      Which stores each environment gets: Local is in memory (design rule 2: never production data) and never
 *      creates an Azure client; Test and Prod use the Cosmos `logbook` container and the write-once `audit`
 *      blob container, signed in with the app's managed identity (decisions #37, #38).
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

using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

using NashaLib.Directory;

namespace NashaLib.Storage;

public static class NashaStorageServices
{
    // TryAdd, so a host or a test registration added first wins over these.
    public static IServiceCollection AddNashaStorage(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        // The same lenient parse as EnvironmentGuard, so "local" can't mean Local to NashaWeb but Azure to storage.
        var parsed = NashaEnvironments.TryParse(configuration[NashaOptions.EnvironmentKey], out var environment);
        if (parsed && environment == NashaEnvironment.Local)
        {
            services.TryAddSingleton<ILogbookStore, InMemoryLogbookStore>();
            services.TryAddSingleton<InMemoryPeopleStore>(provider => new InMemoryPeopleStore(provider.GetRequiredService<TimeProvider>()));
            services.TryAddSingleton<IPeopleDirectory>(provider => provider.GetRequiredService<InMemoryPeopleStore>());
            services.TryAddSingleton<IPeopleRecorder>(provider => provider.GetRequiredService<InMemoryPeopleStore>());
            services.TryAddSingleton<InMemoryAuditLog>();
            services.TryAddSingleton<IAuditLog>(provider => provider.GetRequiredService<InMemoryAuditLog>());
            return services;
        }

        // Never a fallback to memory: missing endpoints stop startup (ValidateOnStart).
        services.AddOptions<StorageOptions>()
            .Bind(configuration.GetSection(StorageOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<StorageOptions>>(
            new StorageOptionsValidator(parsed ? environment : null)));

        // In Azure, AZURE_TOKEN_CREDENTIALS narrows this to the managed identity (functionApp.bicep); elsewhere, your sign-in.
        services.TryAddSingleton<TokenCredential>(_ => new DefaultAzureCredential());

        // One client per account for the app's lifetime, as both SDKs recommend.
        services.TryAddSingleton(provider => new CosmosClient(
            Options(provider).CosmosEndpoint!.AbsoluteUri,
            provider.GetRequiredService<TokenCredential>(),
            new CosmosClientOptions { ApplicationName = "svnasha" }));
        services.TryAddSingleton(provider => new BlobServiceClient(
            Options(provider).BlobEndpoint, provider.GetRequiredService<TokenCredential>()));

        services.TryAddSingleton<ILogbookDocuments>(provider => new CosmosLogbookContainer(
            provider.GetRequiredService<CosmosClient>().GetContainer(Options(provider).CosmosDatabase, StorageOptions.LogbookContainer)));
        services.TryAddSingleton<ILogbookStore>(provider => new CosmosLogbookStore(
            provider.GetRequiredService<ILogbookDocuments>(), provider.GetRequiredService<TimeProvider>()));
        // Decision #43: the people list is built from sign-ins, in the same container.
        services.TryAddSingleton<CosmosPeopleStore>(provider => new CosmosPeopleStore(
            provider.GetRequiredService<ILogbookDocuments>(), provider.GetRequiredService<TimeProvider>()));
        services.TryAddSingleton<IPeopleDirectory>(provider => provider.GetRequiredService<CosmosPeopleStore>());
        services.TryAddSingleton<IPeopleRecorder>(provider => provider.GetRequiredService<CosmosPeopleStore>());
        services.TryAddSingleton<IAuditLog>(provider => new BlobAuditLog(
            provider.GetRequiredService<BlobServiceClient>().GetBlobContainerClient(StorageOptions.AuditContainer)));

        return services;
    }

    private static StorageOptions Options(IServiceProvider provider) =>
        provider.GetRequiredService<IOptions<StorageOptions>>().Value;
}
