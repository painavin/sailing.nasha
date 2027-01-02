/*
 * Module Name
 *
 *      ExportWiringFacts.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 12
 *
 * Abstract
 *
 *      The export through the real services: Local memory, Local SQLite with files on disk, and Test (Cosmos and Blob clients, never called).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Azure.Core;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NashaLib.Common;
using NashaLib.Export;
using Xunit;

namespace NashaLib.Tests;

public sealed class ExportWiringFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static ServiceProvider Build(
        NashaEnvironment environment,
        FakeConsole console,
        Dictionary<string, string?>? extra = null
    )
    {
        Dictionary<string, string?> values = new()
        {
            [NashaOptions.EnvironmentKey] = environment.ToString(),
            [
                $"{StorageOptions.SectionName}:{nameof(StorageOptions.CosmosEndpoint)}"
            ] = "https://nashatest-cosmos.documents.azure.com/",
            [
                $"{SecretStoreOptions.SectionName}:{nameof(SecretStoreOptions.VaultName)}"
            ] = "svnasha-kv",
            [
                $"{StorageOptions.SectionName}:{nameof(StorageOptions.BlobEndpoint)}"
            ] = "https://nashateststorage.blob.core.windows.net/",
        };
        foreach (KeyValuePair<string, string?> pair in extra ?? [])
        {
            values[pair.Key] = pair.Value;
        }

        IConfigurationRoot configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(values)
            .Build();
        return new ServiceCollection()
            .AddSingleton<INashaConsole>(console)
            .AddNashaLib(configuration)
            .AddSingleton<TokenCredential>(
                new FakeTokenCredential("11111111-1111-1111-1111-111111111111")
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
    }

    [Fact]
    public void LocalMemoryUsesEmptyMemorySources()
    {
        using ServiceProvider services = Build(
            NashaEnvironment.Local,
            new FakeConsole(true)
        );

        IExportDocumentSource[] sources = services
            .GetServices<IExportDocumentSource>()
            .ToArray();

        Assert.Equal(
            ["content", "logbook", "readings", "telemetry"],
            sources.Select(source => source.ContainerName).Order()
        );
        Assert.All(sources, source =>
            Assert.IsType<InMemoryExportDocumentSource>(source)
        );
        Assert.IsType<InMemoryExportBlobs>(
            services.GetRequiredService<IExportBlobs>()
        );
        Assert.IsType<LocalExportContainerDiscovery>(
            services.GetRequiredService<IExportContainerDiscovery>()
        );
        Assert.Contains(services.GetServices<IArchiveExporter>(), exporter =>
            exporter is DocumentsExporter
        );
        Assert.Contains(services.GetServices<IArchiveExporter>(), exporter =>
            exporter is FilesExporter
        );
        Assert.NotNull(services.GetRequiredService<ExportCommand>());
        Assert.NotNull(services.GetRequiredService<ArchiveVerifyCommand>());
    }

    [Fact]
    public void TestAndProdUseCosmosAndBlobWithoutCallingThem()
    {
        using ServiceProvider services = Build(
            NashaEnvironment.Test,
            new FakeConsole(true)
        );

        Assert.All(services.GetServices<IExportDocumentSource>(), source =>
            Assert.IsType<CosmosExportDocumentSource>(source)
        );
        Assert.IsType<AzureExportBlobs>(
            services.GetRequiredService<IExportBlobs>()
        );
        Assert.IsType<AzureExportContainerDiscovery>(
            services.GetRequiredService<IExportContainerDiscovery>()
        );
    }

    [Fact]
    public async Task LocalSqliteExportsItsDocumentsAndFiles()
    {
        string root = Path.Combine(
            Path.GetTempPath(),
            $"nasha-wire-{Guid.NewGuid():N}"
        );
        Directory.CreateDirectory(root);
        try
        {
            string key(string name) => $"{StorageOptions.SectionName}:{name}";
            using ServiceProvider services = Build(
                NashaEnvironment.Local,
                new FakeConsole(true),
                new Dictionary<string, string?>
                {
                    [key(nameof(StorageOptions.Provider))] = "Sqlite",
                    [key(nameof(StorageOptions.SqlitePath))] = Path.Combine(
                        root,
                        "db/nasha.db"
                    ),
                }
            );
            SqliteDatabase database =
                services.GetRequiredService<SqliteDatabase>();
            await using (
                SqliteConnection connection = await database.OpenAsync(None)
            )
            {
                await using SqliteCommand command = connection.CreateCommand();
                command.CommandText =
                    "INSERT INTO documents (vessel_id, id, type, etag, updated_at, body) VALUES ('nasha', 't1', 'task', 'e', 'n', '{\"id\":\"t1\",\"type\":\"task\",\"vesselId\":\"nasha\"}')";
                await command.ExecuteNonQueryAsync(None);
            }

            SqliteBlobs blobs = services.GetRequiredService<SqliteBlobs>();
            await blobs.WriteAsync(
                "media",
                "nasha/n/f",
                new MemoryStream([7, 7]),
                new SqliteBlobWrite(),
                None
            );
            await blobs.WriteAsync(
                "raw",
                "raw/kml/2026/12/a.kml.gz",
                new MemoryStream([8]),
                new SqliteBlobWrite(),
                None
            );
            ExportCommand command2 =
                services.GetRequiredService<ExportCommand>();
            string outDocs = Path.Combine(root, "out-d.sqlite");
            string outFiles = Path.Combine(root, "out-f.sqlite");

            ExportHarness.Succeeded(
                await command2.RunAsync(
                    ExportHarness.ExportOptionsFor("documents", outDocs),
                    None
                )
            );
            ExportHarness.Succeeded(
                await command2.RunAsync(
                    ExportHarness.ExportOptionsFor("files", outFiles),
                    None
                )
            );

            IArchiveFiles archiveFiles =
                services.GetRequiredService<IArchiveFiles>();
            await using (
                IArchiveReader documents = (
                    await archiveFiles.OpenAsync(outDocs, None)
                ).Value
            )
            {
                ArchiveDocument row = Assert.Single(
                    await documents.ReadDocumentsAsync(null, None).ToListAsync()
                );
                Assert.Equal(
                    "{\"id\":\"t1\",\"type\":\"task\",\"vesselId\":\"nasha\"}",
                    row.Body
                );
            }

            await using (
                IArchiveReader files = (
                    await archiveFiles.OpenAsync(outFiles, None)
                ).Value
            )
            {
                List<ArchiveFileInfo> index = await files
                    .ReadFileIndexAsync(None)
                    .ToListAsync();
                Assert.Equal(2, index.Count);
                Assert.Contains(index, file =>
                    file.Container == "raw"
                    && file.Name == "raw/kml/2026/12/a.kml.gz"
                );
                Assert.Null(
                    (await files.ReadManifestAsync(None))!.Parts.Documents
                );
            }

            ArchiveVerifyCommand verify =
                services.GetRequiredService<ArchiveVerifyCommand>();
            ExportHarness.Succeeded(
                await verify.RunAsync(
                    ExportHarness.VerifyOptions(outDocs),
                    None
                )
            );
            ExportHarness.Succeeded(
                await verify.RunAsync(
                    ExportHarness.VerifyOptions(outFiles),
                    None
                )
            );
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
