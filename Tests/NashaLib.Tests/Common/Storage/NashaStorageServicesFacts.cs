/*
 * Module Name
 *
 *      NashaStorageServicesFacts.cs
 *
 * Abstract
 *
 *      Local never registers or creates an Azure client (design rule 2); Test
 *      and Prod get the Cosmos store and the blob audit log, and refuse to
 *      start without their endpoints.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Azure.Core;
using Azure.Storage.Blobs;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NashaLib.Common;
using NashaLib.Logbook;
using Xunit;

namespace NashaLib.Tests;

public class NashaStorageServicesFacts
{
    private const string CosmosEndpoint =
        "https://svnasha-cosmos-test.documents.azure.com:443/";

    private const string BlobEndpoint =
        "https://svnashastoragetest.blob.core.windows.net/";

    private static ServiceProvider Build(
        NashaEnvironment environment,
        string? cosmosEndpoint = CosmosEndpoint,
        string? blobEndpoint = BlobEndpoint
    )
    {
        IConfigurationRoot configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    [NashaOptions.EnvironmentKey] = environment.ToString(),
                    [
                        $"{StorageOptions.SectionName}:{nameof(StorageOptions.CosmosEndpoint)}"
                    ] = cosmosEndpoint,
                    [
                        $"{SecretStoreOptions.SectionName}:{nameof(SecretStoreOptions.VaultName)}"
                    ] = "svnasha-kv",
                    [
                        $"{StorageOptions.SectionName}:{nameof(StorageOptions.BlobEndpoint)}"
                    ] = blobEndpoint,
                }
            )
            .Build();
        return new ServiceCollection()
            .AddNashaLib(configuration)
            .AddNashaStorage(configuration)
            .BuildServiceProvider(
                new ServiceProviderOptions { ValidateOnBuild = true }
            );
    }

    private static readonly Type[] _azureClients =
    [
        typeof(CosmosClient),
        typeof(BlobServiceClient),
        typeof(TokenCredential),
    ];

    // Parsed as leniently as EnvironmentGuard does, so NashaWeb and storage
    // always agree on what Local is.
    [Theory]
    [InlineData("Local")]
    [InlineData("local")]
    [InlineData(" Local ")]
    [InlineData("LOCAL")]
    public async Task LocalIsInMemoryAndNeverRegistersAnAzureClient(
        string local
    )
    {
        IConfigurationRoot configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    [NashaOptions.EnvironmentKey] = local,
                    // Even with endpoints configured, Local must not reach them.
                    [
                        $"{StorageOptions.SectionName}:{nameof(StorageOptions.CosmosEndpoint)}"
                    ] = CosmosEndpoint,
                    [
                        $"{SecretStoreOptions.SectionName}:{nameof(SecretStoreOptions.VaultName)}"
                    ] = "svnasha-kv",
                    [
                        $"{StorageOptions.SectionName}:{nameof(StorageOptions.BlobEndpoint)}"
                    ] = BlobEndpoint,
                }
            )
            .Build();
        IServiceCollection services = new ServiceCollection()
            .AddNashaLib(configuration)
            .AddNashaStorage(configuration);

        Assert.DoesNotContain(services, descriptor =>
            _azureClients.Contains(descriptor.ServiceType)
        );

        using ServiceProvider provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateOnBuild = true }
        );
        Assert.IsType<InMemoryLogbookStore>(
            provider.GetRequiredService<ILogbookStore>()
        );
        Assert.IsType<InMemoryAuditLog>(
            provider.GetRequiredService<IAuditLog>()
        );
        await provider
            .GetRequiredService<IAsyncStartupValidator>()
            .ValidateAsync(CancellationToken.None);
    }

    [Theory]
    [InlineData(NashaEnvironment.Test)]
    [InlineData(NashaEnvironment.Prod)]
    public async Task TestAndProdUseCosmosAndTheWriteOnceAuditContainer(
        NashaEnvironment environment
    )
    {
        using ServiceProvider provider = Build(environment);

        await provider
            .GetRequiredService<IAsyncStartupValidator>()
            .ValidateAsync(CancellationToken.None);
        Assert.IsType<CosmosLogbookStore>(
            provider.GetRequiredService<ILogbookStore>()
        );
        Assert.IsType<BlobAuditLog>(provider.GetRequiredService<IAuditLog>());
        Assert.Equal(
            new Uri(CosmosEndpoint),
            provider.GetRequiredService<CosmosClient>().Endpoint
        );
        Assert.Equal(
            new Uri(BlobEndpoint),
            provider.GetRequiredService<BlobServiceClient>().Uri
        );
    }

    [Theory]
    [InlineData(NashaEnvironment.Test)]
    [InlineData(NashaEnvironment.Prod)]
    public async Task TestAndProdRefuseToStartWithoutTheirEndpoints(
        NashaEnvironment environment
    )
    {
        using ServiceProvider provider = Build(
            environment,
            cosmosEndpoint: null,
            blobEndpoint: null
        );

        OptionsValidationException refused =
            await Assert.ThrowsAsync<OptionsValidationException>(() =>
                provider
                    .GetRequiredService<IAsyncStartupValidator>()
                    .ValidateAsync(CancellationToken.None)
            );

        Assert.Contains(refused.Failures, failure =>
            failure.Contains(
                nameof(StorageOptions.CosmosEndpoint),
                StringComparison.Ordinal
            )
        );
        Assert.Contains(refused.Failures, failure =>
            failure.Contains(
                nameof(StorageOptions.BlobEndpoint),
                StringComparison.Ordinal
            )
        );
    }

    [Theory]
    [InlineData("http://svnashastorage.blob.core.windows.net/")]
    [InlineData("https://svnashastorage.blob.core.windows.net/audit")]
    [InlineData(
        "https://svnashastorage.blob.core.windows.net/?sv=2025-01-01&sig=abc"
    )]
    [InlineData("svnashastorage.blob.core.windows.net")]
    public async Task OnlyAPlainHttpsAccountEndpointIsAccepted(
        string blobEndpoint
    )
    {
        using ServiceProvider provider = Build(
            NashaEnvironment.Prod,
            blobEndpoint: blobEndpoint
        );

        await Assert.ThrowsAsync<OptionsValidationException>(() =>
            provider
                .GetRequiredService<IAsyncStartupValidator>()
                .ValidateAsync(CancellationToken.None)
        );
    }

    [Theory]
    [InlineData(
        "https://svnasha-cosmos.documents.azure.com:443/",
        BlobEndpoint
    )]
    [InlineData("https://SVNASHA-COSMOS.documents.azure.com/", BlobEndpoint)]
    [InlineData(
        "https://svnasha-cosmos-eastus2.documents.azure.com:443/",
        BlobEndpoint
    )]
    [InlineData(
        "https://svnasha-cosmos-westeurope.documents.azure.com:443/",
        BlobEndpoint
    )]
    [InlineData(
        CosmosEndpoint,
        "https://svnashastorage.blob.core.windows.net/"
    )]
    [InlineData(
        CosmosEndpoint,
        "https://svnashastorage-secondary.blob.core.windows.net/"
    )]
    public async Task OnlyProdMayUseTheProductionAccounts(
        string cosmosEndpoint,
        string blobEndpoint
    )
    {
        using ServiceProvider test = Build(
            NashaEnvironment.Test,
            cosmosEndpoint,
            blobEndpoint
        );
        using ServiceProvider prod = Build(
            NashaEnvironment.Prod,
            cosmosEndpoint,
            blobEndpoint
        );

        OptionsValidationException refused =
            await Assert.ThrowsAsync<OptionsValidationException>(() =>
                test.GetRequiredService<IAsyncStartupValidator>()
                    .ValidateAsync(CancellationToken.None)
            );
        Assert.Contains(refused.Failures, failure =>
            failure.Contains("only Prod", StringComparison.Ordinal)
        );
        await prod.GetRequiredService<IAsyncStartupValidator>()
            .ValidateAsync(CancellationToken.None);
    }

    [Theory]
    [InlineData("https://svnasha-cosmos.documents.azure.com/", true)]
    [InlineData("https://svnasha-cosmos-eastus2.documents.azure.com/", true)]
    [InlineData(
        "https://svnasha-cosmos-southcentralus.documents.azure.com/",
        true
    )]
    [InlineData("https://svnasha-cosmos-test.documents.azure.com/", false)]
    [InlineData(
        "https://svnasha-cosmos-test-eastus2.documents.azure.com/",
        false
    )]
    [InlineData("https://someone-else.documents.azure.com/", false)]
    public void TheProductionCosmosAccountIsRecognisedWithItsRegions(
        string endpoint,
        bool production
    )
    {
        Assert.Equal(
            production,
            StorageOptionsValidator.IsProductionCosmos(new Uri(endpoint))
        );
    }

    [Fact]
    public void AnEnvironmentThatDoesntParseIsNeverTreatedAsProd()
    {
        IConfigurationRoot configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    [NashaOptions.EnvironmentKey] = "Production",
                    [
                        $"{StorageOptions.SectionName}:{nameof(StorageOptions.CosmosEndpoint)}"
                    ] = "https://svnasha-cosmos.documents.azure.com/",
                    [
                        $"{SecretStoreOptions.SectionName}:{nameof(SecretStoreOptions.VaultName)}"
                    ] = "svnasha-kv",
                    [
                        $"{StorageOptions.SectionName}:{nameof(StorageOptions.BlobEndpoint)}"
                    ] = "https://svnashastorage.blob.core.windows.net/",
                }
            )
            .Build();
        using ServiceProvider provider = new ServiceCollection()
            .AddNashaStorage(configuration)
            .BuildServiceProvider();

        OptionsValidationException refused =
            Assert.Throws<OptionsValidationException>(() =>
                provider.GetRequiredService<IOptions<StorageOptions>>().Value
            );

        Assert.Equal(
            2,
            refused.Failures.Count(failure =>
                failure.Contains("only Prod", StringComparison.Ordinal)
            )
        );
    }

    [Fact]
    public void TheDatabaseDefaultsToNasha()
    {
        using ServiceProvider provider = Build(NashaEnvironment.Prod);

        Assert.Equal(
            "nasha",
            provider
                .GetRequiredService<IOptions<StorageOptions>>()
                .Value.CosmosDatabase
        );
    }
}
