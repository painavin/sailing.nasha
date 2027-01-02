/*
 * Module Name
 *
 *      StorageProviderFacts.cs
 *
 * Reference
 *
 *      docs/architecture/tech-stack.md section 8
 *
 * Abstract
 *
 *      Nasha:Storage:Provider: Memory by default in Local, Sqlite only in
 *      Local, Cosmos in Test and Prod, an unknown value refused.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.CommandLine;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NashaLib.Common;
using NashaLib.Logbook;
using NashaLib.People;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public sealed class StorageProviderFacts : IDisposable
{
    private const string CosmosEndpoint =
        "https://svnasha-cosmos-test.documents.azure.com:443/";

    private const string BlobEndpoint =
        "https://svnashastoragetest.blob.core.windows.net/";

    private readonly TempSqliteFile _file = new();

    public void Dispose() => _file.Dispose();

    private ServiceProvider Build(
        string environment,
        string? provider,
        string? sqlitePath = null,
        bool withAzure = false,
        bool withNashaLib = true
    )
    {
        Dictionary<string, string?> settings = new()
        {
            [NashaOptions.EnvironmentKey] = environment,
            [
                $"{StorageOptions.SectionName}:{nameof(StorageOptions.Provider)}"
            ] = provider,
            [
                $"{StorageOptions.SectionName}:{nameof(StorageOptions.SqlitePath)}"
            ] = sqlitePath ?? _file.DatabasePath,
        };
        if (withAzure)
        {
            settings[
                $"{StorageOptions.SectionName}:{nameof(StorageOptions.CosmosEndpoint)}"
            ] = CosmosEndpoint;
            settings[
                $"{StorageOptions.SectionName}:{nameof(StorageOptions.BlobEndpoint)}"
            ] = BlobEndpoint;
            settings[
                $"{SecretStoreOptions.SectionName}:{nameof(SecretStoreOptions.VaultName)}"
            ] = "svnasha-kv";
        }

        IConfigurationRoot configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings)
            .Build();
        ServiceCollection services = new();
        if (withNashaLib)
        {
            services.AddNashaLib(configuration);
        }

        return services
            .AddNashaStorage(configuration)
            .BuildServiceProvider(
                new ServiceProviderOptions { ValidateOnBuild = true }
            );
    }

    private static async Task<OptionsValidationException> StartupFailureAsync(
        ServiceProvider provider
    ) =>
        await Assert.ThrowsAsync<OptionsValidationException>(() =>
            provider
                .GetRequiredService<IAsyncStartupValidator>()
                .ValidateAsync(CancellationToken.None)
        );

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Memory")]
    [InlineData("memory")]
    public async Task LocalDefaultsToMemory(string? provider)
    {
        using ServiceProvider services = Build("Local", provider);

        await services
            .GetRequiredService<IAsyncStartupValidator>()
            .ValidateAsync(CancellationToken.None);
        Assert.IsType<InMemoryLogbookStore>(
            services.GetRequiredService<ILogbookStore>()
        );
        Assert.IsType<InMemoryAuditLog>(
            services.GetRequiredService<IAuditLog>()
        );
        Assert.IsType<InMemoryRawPayloadStore>(
            services.GetRequiredService<IRawPayloadStore>()
        );
        Assert.IsType<GpsFixIngest>(
            services.GetRequiredService<IGpsFixIngest>()
        );
        Assert.IsType<InMemoryPeopleStore>(
            services.GetRequiredService<IPeopleDirectory>()
        );
        Assert.Same(
            services.GetRequiredService<IPeopleDirectory>(),
            services.GetRequiredService<IPeopleRecorder>()
        );
        Assert.False(File.Exists(_file.DatabasePath));
    }

    [Theory]
    [InlineData("Sqlite")]
    [InlineData("SQLITE")]
    [InlineData(" sqlite ")]
    public async Task LocalWithSqliteUsesTheFileForStoresPeopleAndAudit(
        string provider
    )
    {
        using ServiceProvider services = Build("Local", provider);

        await services
            .GetRequiredService<IAsyncStartupValidator>()
            .ValidateAsync(CancellationToken.None);
        Assert.IsType<CosmosLogbookStore>(
            services.GetRequiredService<ILogbookStore>()
        );
        Assert.IsType<SqliteAuditLog>(services.GetRequiredService<IAuditLog>());
        Assert.IsType<SqliteRawPayloadStore>(
            services.GetRequiredService<IRawPayloadStore>()
        );
        Assert.IsType<CosmosPeopleStore>(
            services.GetRequiredService<IPeopleDirectory>()
        );
        Assert.Same(
            services.GetRequiredService<IPeopleDirectory>(),
            services.GetRequiredService<IPeopleRecorder>()
        );
    }

    [Fact]
    public async Task ASignInRecordedThroughOneHostIsListedByAnother()
    {
        using ServiceProvider first = Build("Local", "Sqlite");
        using ServiceProvider second = Build("Local", "Sqlite");

        await first
            .GetRequiredService<IPeopleRecorder>()
            .RecordAsync(
                new PersonSignIn(
                    "cccccccc-0000-4000-8000-000000000001",
                    "Dev Owner",
                    null,
                    ["owner"]
                ),
                CancellationToken.None
            );

        PortalPerson person = Assert.Single(
            await second
                .GetRequiredService<IPeopleDirectory>()
                .ListAsync(CancellationToken.None)
        );
        Assert.Equal("Dev Owner", person.DisplayName);
    }

    [Theory]
    [InlineData(NashaEnvironment.Test)]
    [InlineData(NashaEnvironment.Prod)]
    public async Task SqliteIsRefusedInTestAndProdAndNeverRegistered(
        NashaEnvironment environment
    )
    {
        using ServiceProvider services = Build(
            environment.ToString(),
            "Sqlite",
            withAzure: true
        );

        OptionsValidationException refused = await StartupFailureAsync(
            services
        );

        Assert.Contains(refused.Failures, failure =>
            failure.Contains("only for Local", StringComparison.Ordinal)
        );
        Assert.Throws<OptionsValidationException>(() =>
            services.GetRequiredService<ILogbookStore>()
        );
        Assert.False(File.Exists(_file.DatabasePath));
    }

    [Theory]
    [InlineData(NashaEnvironment.Test, "Memory")]
    [InlineData(NashaEnvironment.Prod, "Memory")]
    public async Task MemoryIsRefusedInTestAndProd(
        NashaEnvironment environment,
        string provider
    )
    {
        using ServiceProvider services = Build(
            environment.ToString(),
            provider,
            withAzure: true
        );

        Assert.Contains(
            (await StartupFailureAsync(services)).Failures,
            failure =>
                failure.Contains("only for Local", StringComparison.Ordinal)
        );
    }

    [Theory]
    [InlineData(NashaEnvironment.Test)]
    [InlineData(NashaEnvironment.Prod)]
    public async Task TestAndProdDefaultToCosmos(NashaEnvironment environment)
    {
        using ServiceProvider services = Build(
            environment.ToString(),
            null,
            withAzure: true
        );

        await services
            .GetRequiredService<IAsyncStartupValidator>()
            .ValidateAsync(CancellationToken.None);
        Assert.IsType<CosmosLogbookStore>(
            services.GetRequiredService<ILogbookStore>()
        );
        Assert.IsType<BlobAuditLog>(services.GetRequiredService<IAuditLog>());
        Assert.IsType<BlobRawPayloadStore>(
            services.GetRequiredService<IRawPayloadStore>()
        );
        Assert.IsType<GpsFixIngest>(
            services.GetRequiredService<IGpsFixIngest>()
        );
    }

    [Fact]
    public async Task AnUnparsableEnvironmentIsNotLocalSoSqliteIsRefused()
    {
        using ServiceProvider services = Build(
            "Staging",
            "Sqlite",
            withAzure: true,
            withNashaLib: false
        );

        Assert.Contains(
            (await StartupFailureAsync(services)).Failures,
            failure =>
                failure.Contains("only for Local", StringComparison.Ordinal)
        );
    }

    [Fact]
    public async Task LocalRefusesCosmosAndTheServicesNeverBuildAnAzureClient()
    {
        using ServiceProvider services = Build(
            "Local",
            "Cosmos",
            withAzure: true
        );

        Assert.Contains(
            (await StartupFailureAsync(services)).Failures,
            failure =>
                failure.Contains(
                    "can't be Cosmos in Local",
                    StringComparison.Ordinal
                )
        );
        Assert.Throws<OptionsValidationException>(() =>
            services.GetRequiredService<ILogbookStore>()
        );
    }

    [Theory]
    [InlineData("Postgres", NashaEnvironment.Local)]
    [InlineData("3", NashaEnvironment.Local)]
    [InlineData("Sqlite,Memory", NashaEnvironment.Local)]
    [InlineData("Postgres", NashaEnvironment.Prod)]
    public async Task AnUnknownProviderIsRefusedNamingTheSetting(
        string provider,
        NashaEnvironment environment
    )
    {
        using ServiceProvider services = Build(
            environment.ToString(),
            provider,
            withAzure: true
        );

        OptionsValidationException refused = await StartupFailureAsync(
            services
        );

        Assert.Contains(refused.Failures, failure =>
            failure.Contains("Nasha:Storage:Provider", StringComparison.Ordinal)
            && failure.Contains("isn't one of", StringComparison.Ordinal)
        );
    }

    [Fact]
    public async Task LocalSqliteNeedsAPath()
    {
        using ServiceProvider services = Build(
            "Local",
            "Sqlite",
            sqlitePath: " "
        );

        Assert.Contains(
            (await StartupFailureAsync(services)).Failures,
            failure =>
                failure.Contains(
                    nameof(StorageOptions.SqlitePath),
                    StringComparison.Ordinal
                )
        );
    }

    [Fact]
    public void ARelativePathIsUnderTheRepoRootFoundFromTheWorkingFolderAndAnAbsoluteOneIsKept()
    {
        string root = Path.Combine(_file.Folder, "repo");
        string nested = System
            .IO.Directory.CreateDirectory(
                Path.Combine(root, "Apps", "NashaWeb")
            )
            .FullName;
        File.WriteAllText(Path.Combine(root, "Nasha.sln"), string.Empty);

        Assert.Equal(
            Path.Combine(root, ".nasha-data/localdb/nasha.db"),
            SqliteDatabase.ResolvePath(
                ".nasha-data/localdb/nasha.db",
                nested,
                _file.Folder
            )
        );
        Assert.Equal(
            "/elsewhere/n.db",
            SqliteDatabase.ResolvePath("/elsewhere/n.db", nested, _file.Folder)
        );
        Assert.Throws<InvalidOperationException>(() =>
            SqliteDatabase.ResolvePath(
                ".nasha-data/localdb/nasha.db",
                _file.Folder,
                _file.Folder
            )
        );
    }

    [Fact]
    public void TheDefaultsAreMemoryForLocalAndCosmosElsewhere()
    {
        Assert.Equal(
            StorageProvider.Memory,
            StorageProviders.Resolve(null, NashaEnvironment.Local)
        );
        Assert.Equal(
            StorageProvider.Cosmos,
            StorageProviders.Resolve(null, NashaEnvironment.Test)
        );
        Assert.Equal(
            StorageProvider.Cosmos,
            StorageProviders.Resolve(null, NashaEnvironment.Prod)
        );
        Assert.Equal(
            StorageProvider.Cosmos,
            StorageProviders.Resolve(null, null)
        );
        Assert.Null(StorageProviders.Resolve("nope", NashaEnvironment.Local));
        Assert.Equal(
            ".nasha-data/localdb/nasha.db",
            StorageOptions.DefaultSqlitePath
        );
    }
}
