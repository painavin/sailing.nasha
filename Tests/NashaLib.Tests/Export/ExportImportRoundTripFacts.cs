/*
 * Module Name
 *
 *      ExportImportRoundTripFacts.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 12
 *
 * Abstract
 *
 *      Export, verify and import through the real services on Local SQLite.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Azure.Core;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NashaLib.Common;
using NashaLib.Export;
using NashaLib.Logbook;
using NashaLib.People;
using Xunit;

namespace NashaLib.Tests;

public sealed class ExportImportRoundTripFacts
{
    private static readonly DateTimeOffset _now = new(
        2026,
        12,
        25,
        10,
        0,
        0,
        TimeSpan.Zero
    );

    internal static JsonObject ProjectDoc() =>
        CosmosDocumentMapping.ToDocument(
            new Project(
                "p1",
                "nasha",
                "Mast",
                null,
                "Rigging",
                ProjectPriority.Normal,
                ProjectStatus.Active,
                null,
                null,
                null,
                null,
                null,
                new AuditStamp("u1", _now, "u1", _now)
            )
            {
                AssignedTo = "old-1",
            }
        );

    internal static JsonObject PersonDoc(string objectId = "old-1") =>
        CosmosDocumentMapping.ToDocument(
            new PersonRecord(
                objectId,
                "Anna",
                "anna@example.org",
                ["crew"],
                _now
            )
        );

    internal static CancellationToken None => CancellationToken.None;

    internal static ServiceProvider Build(string root, FakeConsole console)
    {
        string key(string name) => $"{StorageOptions.SectionName}:{name}";
        IConfigurationRoot configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    [NashaOptions.EnvironmentKey] = "Local",
                    [key(nameof(StorageOptions.Provider))] = "Sqlite",
                    [key(nameof(StorageOptions.SqlitePath))] = Path.Combine(
                        root,
                        "db/nasha.db"
                    ),
                }
            )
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

    internal static async Task InsertAsync(
        ServiceProvider services,
        JsonObject document
    )
    {
        SqliteDatabase database = services.GetRequiredService<SqliteDatabase>();
        await using SqliteConnection connection = await database.OpenAsync(
            None
        );
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText =
            "INSERT INTO documents (vessel_id, id, type, etag, updated_at, body) VALUES ('nasha', @id, @type, 'e', '1', @body)";
        command.Parameters.AddWithValue("@id", (string)document["id"]!);
        command.Parameters.AddWithValue("@type", (string)document["type"]!);
        command.Parameters.AddWithValue("@body", document.ToJsonString());
        await command.ExecuteNonQueryAsync(None);
    }

    internal static async Task<string?> BodyAsync(
        ServiceProvider services,
        string id
    )
    {
        SqliteDatabase database = services.GetRequiredService<SqliteDatabase>();
        await using SqliteConnection connection = await database.OpenAsync(
            None
        );
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT body FROM documents WHERE id = @id";
        command.Parameters.AddWithValue("@id", id);
        return (string?)await command.ExecuteScalarAsync(None);
    }

    internal static ImportCommandOptions Options(
        bool apply,
        string? personMap = null
    ) =>
        new()
        {
            Environment = NashaEnvironment.Local,
            Apply = apply,
            PersonMap = personMap,
        };

    [Fact]
    public async Task AnArchiveRestoresIntoAnEmptyStoreAndVerifiesWithNoDifferences()
    {
        string root = Path.Combine(
            Path.GetTempPath(),
            $"nasha-trip-{Guid.NewGuid():N}"
        );
        Directory.CreateDirectory(root);
        try
        {
            FakeConsole sourceConsole = new(true);
            using ServiceProvider source = Build(
                Path.Combine(root, "a"),
                sourceConsole
            );
            await InsertAsync(source, ProjectDoc());
            await InsertAsync(source, PersonDoc());
            await source
                .GetRequiredService<SqliteBlobs>()
                .WriteAsync(
                    "media",
                    "nasha/n/f",
                    new MemoryStream([7, 7]),
                    new SqliteBlobWrite(),
                    None
                );
            string archive = Path.Combine(root, "archive.sqlite");

            ExportHarness.Succeeded(
                await source
                    .GetRequiredService<ExportCommand>()
                    .RunAsync(
                        ExportHarness.ExportOptionsFor(null, archive),
                        None
                    )
            );
            ExportHarness.Succeeded(
                await source
                    .GetRequiredService<ArchiveVerifyCommand>()
                    .RunAsync(ExportHarness.VerifyOptions(archive), None)
            );
            Assert.Contains("0 problems.", sourceConsole.OutWriter.ToString());
            Assert.True(File.Exists(archive));
            Assert.False(
                File.Exists(archive + ArchiveFileFormat.UnfinishedSuffix)
            );

            FakeConsole targetConsole = new(true);
            using ServiceProvider target = Build(
                Path.Combine(root, "b"),
                targetConsole
            );
            ImportCommand import = target.GetRequiredService<ImportCommand>();
            ExportHarness.Succeeded(
                await import.RunAsync([archive], Options(false), None)
            );
            Assert.Null(await BodyAsync(target, (string)ProjectDoc()["id"]!));
            Assert.Contains("Dry run", targetConsole.OutWriter.ToString());

            Result applied = await import.RunAsync(
                [archive],
                Options(true),
                None
            );
            string text = targetConsole.OutWriter.ToString();
            ExportHarness.Succeeded(applied);
            Assert.Contains("0 differences", text);
            Assert.NotNull(
                await BodyAsync(target, (string)ProjectDoc()["id"]!)
            );
            Assert.NotNull(
                await target
                    .GetRequiredService<SqliteBlobs>()
                    .FindAsync("media", "nasha/n/f", None)
            );

            // Running it again changes nothing and still verifies.
            ExportHarness.Succeeded(
                await import.RunAsync([archive], Options(true), None)
            );
            ExportHarness.Succeeded(
                await target
                    .GetRequiredService<ExportCommand>()
                    .RunAsync(
                        ExportHarness.ExportOptionsFor(
                            null,
                            Path.Combine(root, "archive2.sqlite")
                        ),
                        None
                    )
            );
            ExportHarness.Succeeded(
                await target
                    .GetRequiredService<ArchiveVerifyCommand>()
                    .RunAsync(
                        ExportHarness.VerifyOptions(
                            Path.Combine(root, "archive2.sqlite")
                        ),
                        None
                    )
            );
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task APeopleMapMovesTheOldPeopleOnTheWayIn()
    {
        string root = Path.Combine(
            Path.GetTempPath(),
            $"nasha-trip-{Guid.NewGuid():N}"
        );
        Directory.CreateDirectory(root);
        try
        {
            using ServiceProvider source = Build(
                Path.Combine(root, "a"),
                new FakeConsole(true)
            );
            await InsertAsync(source, ProjectDoc());
            await InsertAsync(source, PersonDoc());
            string archive = Path.Combine(root, "archive.sqlite");
            ExportHarness.Succeeded(
                await source
                    .GetRequiredService<ExportCommand>()
                    .RunAsync(
                        ExportHarness.ExportOptionsFor(
                            ArchivePartNames.Documents,
                            archive
                        ),
                        None
                    )
            );

            FakeConsole console = new(true);
            using ServiceProvider target = Build(
                Path.Combine(root, "b"),
                console
            );
            await InsertAsync(target, PersonDoc("new-1"));
            string map = Path.Combine(root, "map.json");
            ExportHarness.Succeeded(
                await target
                    .GetRequiredService<PeopleMapCommand>()
                    .RunAsync(archive, map, None)
            );
            Assert.Contains("1 matched, 0 not", console.OutWriter.ToString());
            Result imported = await target
                .GetRequiredService<ImportCommand>()
                .RunAsync([archive], Options(true, map), None);
            Assert.True(imported.IsSuccess, console.OutWriter.ToString());

            Assert.Contains("0 differences", console.OutWriter.ToString());
            JsonObject project = JsonNode
                .Parse((await BodyAsync(target, (string)ProjectDoc()["id"]!))!)!
                .AsObject();
            Assert.Equal("new-1", (string?)project["assignedTo"]);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    // Documents go in by SQL and the archive path never calls LogbookRules,
    // so a category outside the current list must survive unchanged.
    [Theory]
    [InlineData("Retired category")]
    [InlineData("Livability")]
    public async Task AProjectKeepsItsCategoryWhateverTheCurrentCategoryList(
        string category
    )
    {
        Assert.DoesNotContain(
            "Retired category",
            new LogbookOptions().EffectiveCategories
        );
        string root = Path.Combine(
            Path.GetTempPath(),
            $"nasha-trip-{Guid.NewGuid():N}"
        );
        Directory.CreateDirectory(root);
        try
        {
            JsonObject original = ProjectDoc();
            original["category"] = category;
            original["description"] = "Check the chafe";
            string id = (string)original["id"]!;
            using ServiceProvider source = Build(
                Path.Combine(root, "a"),
                new FakeConsole(true)
            );
            await InsertAsync(source, original);
            await InsertAsync(source, PersonDoc());
            string archive = Path.Combine(root, "archive.sqlite");
            ExportHarness.Succeeded(
                await source
                    .GetRequiredService<ExportCommand>()
                    .RunAsync(
                        ExportHarness.ExportOptionsFor(
                            ArchivePartNames.Documents,
                            archive
                        ),
                        None
                    )
            );

            FakeConsole console = new(true);
            using ServiceProvider target = Build(
                Path.Combine(root, "b"),
                console
            );
            Result imported = await target
                .GetRequiredService<ImportCommand>()
                .RunAsync([archive], Options(true), None);
            Assert.True(imported.IsSuccess, console.OutWriter.ToString());

            JsonObject arrived = JsonNode
                .Parse((await BodyAsync(target, id))!)!
                .AsObject();
            Assert.Equal(category, (string?)arrived["category"]);
            Assert.True(JsonNode.DeepEquals(original, arrived));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
