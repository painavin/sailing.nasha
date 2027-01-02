/*
 * Module Name
 *
 *      SqliteArchiveProofFacts.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 8
 *      docs/architecture/export/sqlite-archive.md section 7.2
 *
 * Abstract
 *
 *      The archive end to end on real code: two Local SQLite sites, the real
 *      archive file, the real classifier, the import, people-map and
 *      reassign-people commands.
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
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using NashaLib.Common;
using NashaLib.Export;
using NashaLib.Logbook;
using Xunit;

namespace NashaLib.Tests;

public sealed class SqliteArchiveProofFacts
{
    private const string SecretName = "Nasha--Pushover--ApiToken-ZQX81";

    private const string SecretValue = "s3cr3t-value-KJH72-never-exported";

    private static CancellationToken None => CancellationToken.None;

    private static string NewRoot()
    {
        string root = Path.Combine(
            Path.GetTempPath(),
            $"nasha-proof-{Guid.NewGuid():N}"
        );
        Directory.CreateDirectory(root);
        return root;
    }

    private static async Task<long> ScalarAsync(
        ServiceProvider services,
        string sql
    )
    {
        SqliteDatabase database = services.GetRequiredService<SqliteDatabase>();
        await using SqliteConnection connection = await database.OpenAsync(
            None
        );
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        return (long)(await command.ExecuteScalarAsync(None))!;
    }

    private static async Task ExecAsync(ServiceProvider services, string sql)
    {
        SqliteDatabase database = services.GetRequiredService<SqliteDatabase>();
        await using SqliteConnection connection = await database.OpenAsync(
            None
        );
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(None);
    }

    private static async Task<string> ExportAsync(
        ServiceProvider site,
        string path
    )
    {
        ExportHarness.Succeeded(
            await site.GetRequiredService<ExportCommand>()
                .RunAsync(ExportHarness.ExportOptionsFor(null, path), None)
        );
        ExportHarness.Succeeded(
            await site.GetRequiredService<ArchiveVerifyCommand>()
                .RunAsync(ExportHarness.VerifyOptions(path), None)
        );
        return path;
    }

    private static async Task<IArchiveReader> OpenAsync(
        ServiceProvider site,
        string path
    ) =>
        (
            await site.GetRequiredService<IArchiveFiles>().OpenAsync(path, None)
        ).Value;

    private static async Task<List<string>> DocumentsAsync(
        IArchiveReader reader
    )
    {
        List<string> documents = [];
        await foreach (
            ArchiveDocument row in reader.ReadDocumentsAsync(null, None)
        )
        {
            documents.Add($"{row.Container}|{row.Id}|{row.Type}|{row.Body}");
        }

        return documents;
    }

    private static async Task<List<string>> FilesAsync(IArchiveReader reader)
    {
        List<string> files = [];
        await foreach (ArchiveFileInfo info in reader.ReadFileIndexAsync(None))
        {
            await using Stream stream = await reader.OpenFileAsync(
                info.Container,
                info.Name,
                None
            );
            using MemoryStream copy = new();
            await stream.CopyToAsync(copy, None);
            files.Add(
                $"{info.Container}|{info.Name}|{info.Size}|{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(copy.ToArray()))}"
            );
        }

        return files;
    }

    private static AuditEntry Entry(int day, string actor) =>
        new(
            new DateTimeOffset(2026, 12, day, 9, 0, 0, TimeSpan.Zero),
            actor,
            "nasha",
            "project.update",
            "project",
            "p1",
            ["title"]
        );

    [Fact]
    public async Task A_populated_site_round_trips_into_an_empty_one_document_for_document()
    {
        string root = NewRoot();
        try
        {
            FakeConsole sourceConsole = new(true);
            using ServiceProvider source = ExportImportRoundTripFacts.Build(
                Path.Combine(root, "a"),
                sourceConsole
            );
            await ExportImportRoundTripFacts.InsertAsync(
                source,
                ExportImportRoundTripFacts.ProjectDoc()
            );
            await ExportImportRoundTripFacts.InsertAsync(
                source,
                ExportImportRoundTripFacts.PersonDoc()
            );
            byte[] big = new byte[3 * 1024 * 1024 + 17];
            new Random(7).NextBytes(big);
            SqliteBlobs sourceBlobs = source.GetRequiredService<SqliteBlobs>();
            await sourceBlobs.WriteAsync(
                "media",
                "nasha/n/big",
                new MemoryStream(big),
                new SqliteBlobWrite(),
                None
            );
            await sourceBlobs.WriteAsync(
                "media",
                "nasha/n/small",
                new MemoryStream([7, 7]),
                new SqliteBlobWrite(),
                None
            );
            IAuditLog sourceAudit = source.GetRequiredService<IAuditLog>();
            await sourceAudit.AppendAsync(Entry(1, "old-1"), None);
            await sourceAudit.AppendAsync(Entry(2, "old-1"), None);
            await sourceAudit.AppendAsync(Entry(2, "local:tester"), None);
            await ExecAsync(
                source,
                $"INSERT INTO secrets (name, value, updated_at) VALUES ('{SecretName}', '{SecretValue}', 'now')"
            );

            string first = await ExportAsync(
                source,
                Path.Combine(root, "first.sqlite")
            );

            byte[] bytes = await File.ReadAllBytesAsync(first);
            Assert.True(
                bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(SecretName)) < 0
            );
            Assert.True(
                bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(SecretValue)) < 0
            );
            if (!OperatingSystem.IsWindows())
            {
                Assert.Equal(
                    UnixFileMode.UserRead | UnixFileMode.UserWrite,
                    File.GetUnixFileMode(first)
                );
            }

            FakeConsole console = new(true);
            using ServiceProvider target = ExportImportRoundTripFacts.Build(
                Path.Combine(root, "b"),
                console
            );
            ImportCommand import = target.GetRequiredService<ImportCommand>();
            ExportHarness.Succeeded(
                await import.RunAsync(
                    [first],
                    ExportImportRoundTripFacts.Options(false),
                    None
                )
            );
            Assert.Equal(
                0,
                await ScalarAsync(target, "SELECT COUNT(*) FROM documents")
            );
            Assert.Equal(
                0,
                await ScalarAsync(target, "SELECT COUNT(*) FROM audit_log")
            );

            Result applied = await import.RunAsync(
                [first],
                ExportImportRoundTripFacts.Options(true),
                None
            );
            ExportHarness.Succeeded(applied);
            string text = console.OutWriter.ToString();
            Assert.Contains("Verify: 0 differences.", text);
            Assert.Contains("audit: 3 written, 0 left as they were", text);
            Assert.Equal(
                3,
                await ScalarAsync(
                    target,
                    "SELECT COUNT(*) FROM audit_log WHERE imported IS NOT NULL"
                )
            );
            long rows = await ScalarAsync(
                target,
                "SELECT COUNT(*) FROM audit_log"
            );

            ExportHarness.Succeeded(
                await import.RunAsync(
                    [first],
                    ExportImportRoundTripFacts.Options(true),
                    None
                )
            );
            Assert.Contains(
                "audit: 0 written, 3 left as they were",
                console.OutWriter.ToString()
            );
            Assert.Equal(
                3,
                await ScalarAsync(
                    target,
                    "SELECT COUNT(*) FROM audit_log WHERE imported IS NOT NULL"
                )
            );
            Assert.Equal(
                rows + 1,
                await ScalarAsync(target, "SELECT COUNT(*) FROM audit_log")
            );

            string second = await ExportAsync(
                target,
                Path.Combine(root, "second.sqlite")
            );
            await using IArchiveReader one = await OpenAsync(source, first);
            await using IArchiveReader two = await OpenAsync(target, second);
            ArchiveFileManifest manifestOne = (
                await one.ReadManifestAsync(None)
            )!;
            ArchiveFileManifest manifestTwo = (
                await two.ReadManifestAsync(None)
            )!;
            Assert.Equal(
                manifestOne.Parts.Documents!.Containers.Keys.Order(),
                manifestTwo.Parts.Documents!.Containers.Keys.Order()
            );
            foreach (
                KeyValuePair<string, ArchiveContainerCount> pair in manifestOne
                    .Parts
                    .Documents
                    .Containers
            )
            {
                ArchiveContainerCount other = manifestTwo
                    .Parts
                    .Documents!
                    .Containers[pair.Key];
                Assert.Equal(pair.Value.Count, other.Count);
                Assert.Equal(
                    pair.Value.Types.OrderBy(t => t.Key),
                    other.Types.OrderBy(t => t.Key)
                );
            }

            Assert.Equal(manifestOne.Parts.Files, manifestTwo.Parts.Files);
            Assert.Equal(await DocumentsAsync(one), await DocumentsAsync(two));
            List<string> files = await FilesAsync(one);
            Assert.Equal(files, await FilesAsync(two));
            Assert.Contains(files, file => file.Contains($"|{big.Length}|"));

            // The imported entries are the source's, whole, and marked.
            List<AuditRecord> brought = await ImportedRecordsAsync(target);

            List<AuditRecord> original = [];
            await foreach (
                AuditRecord record in one.ReadAuditEntriesAsync(None)
            )
            {
                original.Add(record);
            }

            Assert.Equal(3, original.Count);
            Assert.Equal(
                original.Select(Shape).Order(),
                brought.Select(Shape).Order()
            );
            Assert.All(brought, r =>
                Assert.Equal("local-nasha", r.Imported!.Source)
            );
            // Only the site's own entries are exported again.
            Assert.DoesNotContain(await ReadAuditIdsAsync(two), id =>
                original.Any(o => o.EntryId == id)
            );
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static string Shape(AuditRecord record) =>
        $"{record.EntryId}|{record.Entry.At:o}|{record.Entry.Actor}|{record.Entry.VesselId}|{record.Entry.Action}|{record.Entry.TargetType}|{record.Entry.TargetId}|{string.Join(',', record.Entry.ChangedFields)}";

    private static async Task<List<AuditRecord>> ImportedRecordsAsync(
        ServiceProvider site
    )
    {
        List<AuditRecord> records = [];
        SqliteDatabase database = site.GetRequiredService<SqliteDatabase>();
        await using SqliteConnection connection = await database.OpenAsync(
            None
        );
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText =
            $"{SqliteAuditLog.SelectColumns} FROM audit_log WHERE imported IS NOT NULL";
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(
            None
        );
        while (await reader.ReadAsync(None))
        {
            records.Add(SqliteAuditLog.ReadRecord(reader));
        }

        return records;
    }

    private static async Task<List<string>> ReadAuditIdsAsync(
        IArchiveReader reader
    )
    {
        List<string> ids = [];
        await foreach (AuditRecord record in reader.ReadAuditEntriesAsync(None))
        {
            ids.Add(record.EntryId);
        }

        return ids;
    }

    [Fact]
    public async Task The_target_owns_the_person_fields_once_a_document_exists()
    {
        string root = NewRoot();
        try
        {
            using ServiceProvider source = ExportImportRoundTripFacts.Build(
                Path.Combine(root, "a"),
                new FakeConsole(true)
            );
            await ExportImportRoundTripFacts.InsertAsync(
                source,
                ExportImportRoundTripFacts.ProjectDoc()
            );
            await ExportImportRoundTripFacts.InsertAsync(
                source,
                ExportImportRoundTripFacts.PersonDoc()
            );
            string archive = await ExportAsync(
                source,
                Path.Combine(root, "archive.sqlite")
            );

            FakeConsole console = new(true);
            using ServiceProvider target = ExportImportRoundTripFacts.Build(
                Path.Combine(root, "b"),
                console
            );
            await ExportImportRoundTripFacts.InsertAsync(
                target,
                ExportImportRoundTripFacts.PersonDoc("new-1")
            );
            ImportCommand import = target.GetRequiredService<ImportCommand>();
            string id = (string)ExportImportRoundTripFacts.ProjectDoc()["id"]!;

            ExportHarness.Succeeded(
                await import.RunAsync(
                    [archive],
                    ExportImportRoundTripFacts.Options(true),
                    None
                )
            );
            Assert.Contains("1 matched", console.OutWriter.ToString());
            Assert.Equal("new-1", await AssignedAsync(target, id));

            await ChangeAsync(target, id, "assignedTo", "new-2");
            Result again = await import.RunAsync(
                [archive],
                ExportImportRoundTripFacts.Options(true),
                None
            );
            ExportHarness.Succeeded(again);
            Assert.Equal("new-2", await AssignedAsync(target, id));

            await ChangeAsync(target, id, "title", "Edited here");
            Result refused = await import.RunAsync(
                [archive],
                ExportImportRoundTripFacts.Options(true),
                None
            );
            Assert.True(refused.IsFailure);

            ImportCommandOptions overwrite = new()
            {
                Environment = NashaEnvironment.Local,
                Apply = true,
                Overwrite = true,
            };
            ExportHarness.Succeeded(
                await import.RunAsync([archive], overwrite, None)
            );
            JsonObject body = JsonNode
                .Parse(
                    (await ExportImportRoundTripFacts.BodyAsync(target, id))!
                )!
                .AsObject();
            Assert.Equal("Mast", (string?)body["title"]);
            Assert.Equal("new-2", (string?)body["assignedTo"]);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static async Task<string?> AssignedAsync(
        ServiceProvider site,
        string id
    ) =>
        (string?)
            JsonNode
                .Parse((await ExportImportRoundTripFacts.BodyAsync(site, id))!)!
                .AsObject()["assignedTo"];

    private static async Task ChangeAsync(
        ServiceProvider site,
        string id,
        string field,
        string value
    )
    {
        JsonObject body = JsonNode
            .Parse((await ExportImportRoundTripFacts.BodyAsync(site, id))!)!
            .AsObject();
        body[field] = value;
        SqliteDatabase database = site.GetRequiredService<SqliteDatabase>();
        await using SqliteConnection connection = await database.OpenAsync(
            None
        );
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText =
            "UPDATE documents SET body = @body WHERE id = @id";
        command.Parameters.AddWithValue("@body", body.ToJsonString());
        command.Parameters.AddWithValue("@id", id);
        await command.ExecuteNonQueryAsync(None);
    }

    [Fact]
    public async Task Reassign_people_moves_imported_work_once_a_person_has_signed_in()
    {
        string root = NewRoot();
        try
        {
            using ServiceProvider source = ExportImportRoundTripFacts.Build(
                Path.Combine(root, "a"),
                new FakeConsole(true)
            );
            await ExportImportRoundTripFacts.InsertAsync(
                source,
                ExportImportRoundTripFacts.ProjectDoc()
            );
            await ExportImportRoundTripFacts.InsertAsync(
                source,
                ExportImportRoundTripFacts.PersonDoc()
            );
            string archive = await ExportAsync(
                source,
                Path.Combine(root, "archive.sqlite")
            );

            FakeConsole console = new(true);
            using ServiceProvider target = ExportImportRoundTripFacts.Build(
                Path.Combine(root, "b"),
                console
            );
            ImportCommand import = target.GetRequiredService<ImportCommand>();
            string id = (string)ExportImportRoundTripFacts.ProjectDoc()["id"]!;
            ExportHarness.Succeeded(
                await import.RunAsync(
                    [archive],
                    ExportImportRoundTripFacts.Options(true),
                    None
                )
            );
            Assert.Equal("old-1", await AssignedAsync(target, id));

            // Anna signs in later; the next dry run says who could move.
            await ExportImportRoundTripFacts.InsertAsync(
                target,
                ExportImportRoundTripFacts.PersonDoc("new-1")
            );
            ExportHarness.Succeeded(
                await import.RunAsync(
                    [archive],
                    ExportImportRoundTripFacts.Options(false),
                    None
                )
            );
            Assert.True(
                console
                    .OutWriter.ToString()
                    .Contains(
                        "1 documents already imported still name 1 people"
                    ),
                console.OutWriter.ToString()
            );

            string map = Path.Combine(root, "map.json");
            ExportHarness.Succeeded(
                await target
                    .GetRequiredService<PeopleMapCommand>()
                    .RunAsync(archive, map, None)
            );
            ReassignPeopleCommand reassign =
                target.GetRequiredService<ReassignPeopleCommand>();
            ExportHarness.Succeeded(
                await reassign.RunAsync(
                    new ReassignPeopleOptions
                    {
                        MapFile = map,
                        Environment = NashaEnvironment.Local,
                    },
                    None
                )
            );
            Assert.Equal("old-1", await AssignedAsync(target, id));

            ReassignPeopleOptions apply = new()
            {
                MapFile = map,
                Apply = true,
                Environment = NashaEnvironment.Local,
            };
            ExportHarness.Succeeded(await reassign.RunAsync(apply, None));
            Assert.Equal("new-1", await AssignedAsync(target, id));
            Assert.NotNull(
                await ExportImportRoundTripFacts.BodyAsync(
                    target,
                    "person:old-1"
                )
            );
            long audit = await ScalarAsync(
                target,
                $"SELECT COUNT(*) FROM audit_log WHERE action = '{AuditActions.PersonReassign}'"
            );
            Assert.Equal(1, audit);

            ExportHarness.Succeeded(await reassign.RunAsync(apply, None));
            Assert.Equal("new-1", await AssignedAsync(target, id));

            // The import after it finds everything the same.
            Result after = await import.RunAsync(
                [archive],
                ExportImportRoundTripFacts.Options(true),
                None
            );
            ExportHarness.Succeeded(after);
            Assert.Contains(
                "Verify: 0 differences.",
                console.OutWriter.ToString()
            );
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
