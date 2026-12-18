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
 *      Local, Cosmos in Test and Prod, an unknown value refused; and
 *      `import projects --env local` seeding the SQLite file NashaWeb reads.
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
        Assert.IsType<LocalRawPayloadStore>(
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

    // The CLI end to end: the same settings NashaApp reads, a CSV on disk, and
    // a store a new process opens afterwards.
    [Fact]
    public async Task ImportProjectsWithLocalAndSqliteSeedsTheFileAFreshStoreReads()
    {
        string csv = Path.Combine(_file.Folder, "projects.csv");
        System.IO.Directory.CreateDirectory(_file.Folder);
        await File.WriteAllTextAsync(
            csv,
            "Date,Task,Priority,Assigned,Status,Notes\n"
                + "2025-Nov-18,Replace the test hatch,P1,Pat,In progress,started\n"
                + "2025-Nov-24,Replace the test hatch,P1,Pat,In progress,sealed\n"
                + "2025-Nov-20,Check the test faucet,P2,Sam,Investigate,\n",
            CancellationToken.None
        );
        FakeConsole console = new(isInputInteractive: false);
        NashaCli cli = new(environment =>
        {
            IConfigurationRoot configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(
                    new Dictionary<string, string?>
                    {
                        [
                            $"{StorageOptions.SectionName}:{nameof(StorageOptions.Provider)}"
                        ] = "Sqlite",
                        [
                            $"{StorageOptions.SectionName}:{nameof(StorageOptions.SqlitePath)}"
                        ] = _file.DatabasePath,
                        [NashaOptions.EnvironmentKey] = environment.ToString(),
                    }
                )
                .Build();
            return new ServiceCollection()
                .AddSingleton<INashaConsole>(console)
                .AddNashaLib(configuration)
                // As Program.cs does; Local never asks it for a token.
                .AddSingleton<Azure.Core.TokenCredential>(
                    new FakeTokenCredential(
                        "11111111-1111-1111-1111-111111111111"
                    )
                )
                .AddNashaStorage(configuration)
                .AddNashaCommands()
                .AddSingleton(new ServiceIdentity("NashaApp", "1"))
                .BuildServiceProvider(
                    new ServiceProviderOptions
                    {
                        ValidateOnBuild = true,
                        ValidateScopes = true,
                    }
                );
        });

        using StringWriter help = new StringWriter();
        using StringWriter errors = new StringWriter();
        int exitCode = await cli.InvokeAsync(
            ["import", "projects", csv, "--env", "local", "--apply"],
            new InvocationConfiguration
            {
                Output = help,
                Error = errors,
                ProcessTerminationTimeout = null,
            },
            CancellationToken.None
        );

        Assert.True(
            exitCode == ExitCodes.Success,
            console.OutWriter + console.ErrorWriter.ToString() + errors + help
        );
        Assert.Contains(
            "2 projects created",
            console.OutWriter.ToString(),
            StringComparison.Ordinal
        );
        Assert.True(File.Exists(_file.DatabasePath));
        using ServiceProvider web = Build("Local", "Sqlite");
        ILogbookStore store = web.GetRequiredService<ILogbookStore>();
        IReadOnlyList<Versioned<Project>> projects =
            await store.ListProjectsAsync(
                Vessels.Nasha,
                CancellationToken.None
            );
        Assert.Equal(
            ["Check the test faucet", "Replace the test hatch"],
            projects
                .Select(project => project.Value.Title)
                .Order(StringComparer.Ordinal)
        );
        Versioned<Project> hatch = projects.Single(project =>
            project.Value.Title == "Replace the test hatch"
        );
        Assert.Equal(
            2,
            (
                await store.ListNotesAsync(
                    Vessels.Nasha,
                    hatch.Value.Id,
                    CancellationToken.None
                )
            )
                .Value
                .Count
        );
        Assert.Equal(
            2,
            (
                await new SqliteAuditLog(_file.NewDatabase()).ReadAllAsync(
                    CancellationToken.None
                )
            ).Count
        );
    }
}
