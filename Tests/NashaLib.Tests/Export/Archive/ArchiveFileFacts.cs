/*
 * Module Name
 *
 *      ArchiveFileFacts.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 4
 *      docs/architecture/export/sqlite-archive.md section 12
 *
 * Abstract
 *
 *      The archive file: the exact schema, the unfinished name and rename, the
 *      file mode, what the reader refuses, and that no secret is in it.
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
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using NashaLib.Common;
using NashaLib.Export;
using Xunit;

namespace NashaLib.Tests;

public sealed class ArchiveFileFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static readonly ArchiveFileStore _files = new();

    private static async Task ExecuteAsync(string path, string sql)
    {
        await using SqliteConnection connection = new(
            ArchiveFileStore.ConnectionString(path, SqliteOpenMode.ReadWrite)
        );
        await connection.OpenAsync(None);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(None);
    }

    private static async Task<Result<IArchiveReader>> OpenAsync(string path)
    {
        Result<IArchiveReader> opened = await _files.OpenAsync(path, None);
        return opened;
    }

    [Fact]
    public async Task TheWriterUsesTheUnfinishedNameUntilSealedThenRenames()
    {
        using ArchiveTempFolder folder = new();
        string path = folder.File("a.sqlite");
        Result<IArchiveWriter> created = await _files.CreateAsync(path, None);
        await using (IArchiveWriter writer = created.Value)
        {
            Assert.EndsWith(ArchiveFileFormat.UnfinishedSuffix, writer.Path);
            Assert.True(File.Exists(writer.Path));
            Assert.False(File.Exists(path));
            Result<string> sealedPath = await writer.SealAsync(
                ArchiveTestData.Manifest(0, 0, 0, 0, 0, 0),
                None
            );
            Assert.Equal(Path.GetFullPath(path), sealedPath.Value);
        }

        Assert.True(File.Exists(path));
        Assert.False(File.Exists(path + ArchiveFileFormat.UnfinishedSuffix));
    }

    [Fact]
    public async Task TheFileIsMode0600AndItsNewFolder0700()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using ArchiveTempFolder folder = new();
        string path = Path.Combine(folder.Folder, "exports", "a.sqlite");
        Result<IArchiveWriter> created = await _files.CreateAsync(path, None);
        await using IArchiveWriter writer = created.Value;
        await writer.AddDocumentsAsync(
            [ArchiveTestData.Document("logbook", "p1", "project")],
            None
        );
        string unfinished = writer.Path;
        Assert.Equal(
            UnixFileMode.UserRead | UnixFileMode.UserWrite,
            File.GetUnixFileMode(unfinished)
        );
        Assert.Equal(
            UnixFileMode.UserRead
                | UnixFileMode.UserWrite
                | UnixFileMode.UserExecute,
            File.GetUnixFileMode(Path.GetDirectoryName(path)!)
        );
        Result<string> sealedPath = await writer.SealAsync(
            ArchiveTestData.Manifest(1, 0, 0, 0, 0, 0),
            None
        );
        Assert.Equal(
            UnixFileMode.UserRead | UnixFileMode.UserWrite,
            File.GetUnixFileMode(sealedPath.Value)
        );
    }

    [Fact]
    public async Task CreateRefusesAnExistingFileAndALeftoverUnfinishedOne()
    {
        using ArchiveTempFolder folder = new();
        string path = await ArchiveTestData.SmallAsync(folder.File("a.sqlite"));

        Result<IArchiveWriter> again = await _files.CreateAsync(path, None);
        Assert.True(again.IsFailure);
        Assert.Equal(ErrorKind.Conflict, again.Error.Kind);

        string other = folder.File("b.sqlite");
        await File.WriteAllTextAsync(
            other + ArchiveFileFormat.UnfinishedSuffix,
            "x"
        );
        Result<IArchiveWriter> leftover = await _files.CreateAsync(other, None);
        Assert.True(leftover.IsFailure);
        Assert.Equal(ErrorKind.Conflict, leftover.Error.Kind);
    }

    [Fact]
    public async Task TheSchemaIsCreatedExactly()
    {
        using ArchiveTempFolder folder = new();
        string path = await ArchiveTestData.SmallAsync(folder.File("a.sqlite"));

        await using SqliteConnection connection = new(
            ArchiveFileStore.ConnectionString(path, SqliteOpenMode.ReadOnly)
        );
        await connection.OpenAsync(None);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText =
            "SELECT type || ' ' || name FROM sqlite_master "
            + "WHERE name NOT LIKE 'sqlite_autoindex%' ORDER BY 1";
        List<string> objects = [];
        await using (
            SqliteDataReader reader = await command.ExecuteReaderAsync(None)
        )
        {
            while (await reader.ReadAsync(None))
            {
                objects.Add(reader.GetString(0));
            }
        }

        Assert.Equal(
            [
                "index documents_by_type",
                "table audit_entries",
                "table documents",
                "table file_chunks",
                "table files",
                "table manifest",
                "table settings",
            ],
            objects
        );
        command.CommandText = "PRAGMA application_id";
        Assert.Equal(
            (long)ArchiveFileFormat.ApplicationId,
            (long)(await command.ExecuteScalarAsync(None))!
        );
        command.CommandText = "PRAGMA user_version";
        Assert.Equal(
            (long)ArchiveFileFormat.Version,
            (long)(await command.ExecuteScalarAsync(None))!
        );
        command.CommandText = "PRAGMA journal_mode";
        Assert.Equal("delete", await command.ExecuteScalarAsync(None));
    }

    [Fact]
    public async Task AFinishedFileHasNoJournalBesideIt()
    {
        using ArchiveTempFolder folder = new();
        string path = await ArchiveTestData.SmallAsync(folder.File("a.sqlite"));

        Assert.Equal(
            [Path.GetFileName(path)],
            Directory.GetFiles(folder.Folder).Select(Path.GetFileName)
        );
    }

    [Fact]
    public async Task TheReaderReadsWhatWasWrittenInKeyOrder()
    {
        using ArchiveTempFolder folder = new();
        string path = await ArchiveTestData.SmallAsync(folder.File("a.sqlite"));

        await using IArchiveReader reader = (await OpenAsync(path)).Value;
        List<string> ids = [];
        await foreach (
            ArchiveDocument document in reader.ReadDocumentsAsync(null, None)
        )
        {
            ids.Add(document.Id);
        }

        Assert.Equal(["p1", "p2", "t1"], ids);
        ArchiveFileInfo file = await reader
            .ReadFileIndexAsync(None)
            .SingleAsync();
        Assert.Equal("image/jpeg", file.ContentType);
        Assert.Equal("2026-11-02", file.Metadata["capture"]);
        Assert.Equal(5, file.Size);
        await using Stream content = await reader.OpenFileAsync(
            "media",
            "nasha/a",
            None
        );
        using StreamReader text = new(content, Encoding.ASCII);
        Assert.Equal("hello", await text.ReadToEndAsync(None));
        AuditRecord record = await reader
            .ReadAuditEntriesAsync(None)
            .FirstAsync();
        Assert.Equal("e1", record.EntryId);
        Assert.Equal("p1", record.Entry.ParentId);
        Assert.Equal(["title", "status"], record.Entry.ChangedFields);
        Assert.Equal(ArchiveTestData.Start, record.Entry.At);
        Assert.Null(record.Imported);
        ArchiveSettingRow setting = await reader
            .ReadSettingsAsync(None)
            .SingleAsync();
        Assert.Equal("Nasha:A", setting.Key);
    }

    [Fact]
    public async Task AnImportedAuditEntryIsNeverWritten()
    {
        using ArchiveTempFolder folder = new();
        Result<IArchiveWriter> created = await _files.CreateAsync(
            folder.File("a.sqlite"),
            None
        );
        await using IArchiveWriter writer = created.Value;
        AuditRecord imported = ArchiveTestData.Audit("e1") with
        {
            Imported = new ImportMark("prod-nasha", "a", ArchiveTestData.Start),
        };

        await Assert.ThrowsAsync<ArgumentException>(() =>
            writer.AddAuditEntriesAsync([imported], None)
        );
    }

    [Fact]
    public async Task ASealedWriterWritesNothingMore()
    {
        using ArchiveTempFolder folder = new();
        Result<IArchiveWriter> created = await _files.CreateAsync(
            folder.File("a.sqlite"),
            None
        );
        await using IArchiveWriter writer = created.Value;
        await writer.SealAsync(
            ArchiveTestData.Manifest(0, 0, 0, 0, 0, 0),
            None
        );

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            writer.AddSettingsAsync([new("k", "{}")], None)
        );
    }

    [Fact]
    public async Task AnUnfinishedFileIsRefusedByName()
    {
        using ArchiveTempFolder folder = new();
        Result<IArchiveWriter> created = await _files.CreateAsync(
            folder.File("a.sqlite"),
            None
        );
        await using IArchiveWriter writer = created.Value;
        await writer.AddSettingsAsync([new("k", "{}")], None);

        Result<IArchiveReader> byName = await OpenAsync(writer.Path);
        Assert.True(byName.IsFailure);
    }

    [Fact]
    public async Task AFileWithNoManifestRowOpensWithANullManifest()
    {
        using ArchiveTempFolder folder = new();
        string path = await ArchiveTestData.SmallAsync(folder.File("a.sqlite"));
        await ExecuteAsync(path, "DELETE FROM manifest");

        await using IArchiveReader reader = (await OpenAsync(path)).Value;
        Assert.Null(await reader.ReadManifestAsync(None));
    }

    [Fact]
    public async Task AMissingFileIsNotFound()
    {
        using ArchiveTempFolder folder = new();

        Result<IArchiveReader> opened = await OpenAsync(
            folder.File("no.sqlite")
        );

        Assert.Equal(ErrorKind.NotFound, opened.Error!.Kind);
    }

    [Fact]
    public async Task ATextFileIsRefused()
    {
        using ArchiveTempFolder folder = new();
        Directory.CreateDirectory(folder.Folder);
        string path = folder.File("a.sqlite");
        await File.WriteAllTextAsync(path, "this is not a database at all");

        Result<IArchiveReader> opened = await OpenAsync(path);

        Assert.Equal(ErrorKind.Validation, opened.Error!.Kind);
    }

    [Fact]
    public async Task AnotherApplicationIdIsRefused()
    {
        using ArchiveTempFolder folder = new();
        string path = await ArchiveTestData.SmallAsync(folder.File("a.sqlite"));
        await ExecuteAsync(path, "PRAGMA application_id = 12345");

        Result<IArchiveReader> opened = await OpenAsync(path);

        Assert.Contains("application_id", opened.Error!.Message);
    }

    [Fact]
    public async Task AnotherUserVersionIsRefused()
    {
        using ArchiveTempFolder folder = new();
        string path = await ArchiveTestData.SmallAsync(folder.File("a.sqlite"));
        await ExecuteAsync(path, "PRAGMA user_version = 2");

        Result<IArchiveReader> opened = await OpenAsync(path);

        Assert.Contains("version 2", opened.Error!.Message);
    }

    [Theory]
    [InlineData("CREATE TABLE extra (x TEXT)")]
    [InlineData("CREATE VIEW extra AS SELECT id FROM documents")]
    [InlineData("CREATE INDEX extra ON settings (body)")]
    [InlineData(
        "CREATE TRIGGER extra AFTER INSERT ON settings BEGIN SELECT 1; END"
    )]
    [InlineData("ALTER TABLE settings ADD COLUMN extra TEXT")]
    public async Task AnExtraOrChangedObjectIsRefused(string sql)
    {
        using ArchiveTempFolder folder = new();
        string path = await ArchiveTestData.SmallAsync(folder.File("a.sqlite"));
        await ExecuteAsync(path, sql);

        Result<IArchiveReader> opened = await OpenAsync(path);

        Assert.True(opened.IsFailure);
        Assert.Equal(ErrorKind.Validation, opened.Error.Kind);
    }

    [Fact]
    public async Task ADroppedTableIsRefused()
    {
        using ArchiveTempFolder folder = new();
        string path = await ArchiveTestData.SmallAsync(folder.File("a.sqlite"));
        await ExecuteAsync(path, "DROP TABLE audit_entries");

        Result<IArchiveReader> opened = await OpenAsync(path);

        Assert.Contains("audit_entries", opened.Error!.Message);
    }

    [Fact]
    public async Task TheReaderCannotWrite()
    {
        using ArchiveTempFolder folder = new();
        string path = await ArchiveTestData.SmallAsync(folder.File("a.sqlite"));
        byte[] before = await File.ReadAllBytesAsync(path);
        await using (IArchiveReader reader = (await OpenAsync(path)).Value)
        {
            await reader.CountAsync(None);
        }

        Assert.Equal(before, await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task ALocalDatabaseWithASecretLeavesNeitherNameNorValueInTheFile()
    {
        const string secretName = "Nasha--Pushover--ApiToken-ZQX81";
        const string secretValue = "s3cr3t-value-KJH72-never-exported";
        using TempSqliteFile local = new();
        SqliteDatabase database = local.NewDatabase();
        await using (
            SqliteConnection connection = await database.OpenAsync(None)
        )
        {
            await using SqliteCommand insert = connection.CreateCommand();
            insert.CommandText =
                "INSERT INTO secrets (name, value, updated_at) "
                + "VALUES (@n, @v, 'now');"
                + "INSERT INTO documents (vessel_id, id, type, etag, "
                + "updated_at, body) VALUES ('nasha', 'p1', 'project', 'e', "
                + "'now', '{\"id\":\"p1\",\"type\":\"project\"}')";
            insert.Parameters.AddWithValue("@n", secretName);
            insert.Parameters.AddWithValue("@v", secretValue);
            await insert.ExecuteNonQueryAsync(None);
        }

        SqliteExportDocumentSource source = new(
            "logbook",
            SqliteExportQueries.Logbook,
            database,
            TimeProvider.System
        );
        string path = Path.Combine(local.Folder, "archive.sqlite");
        Result<IArchiveWriter> created = await _files.CreateAsync(path, None);
        await using (IArchiveWriter writer = created.Value)
        {
            List<ArchiveDocument> documents = [];
            await foreach (
                ExportDocument document in source.ReadAsync("nasha", None)
            )
            {
                documents.Add(
                    new ArchiveDocument(
                        "logbook",
                        "nasha",
                        document.Id,
                        document.Type,
                        document.Json
                    )
                );
            }

            Assert.Single(documents);
            await writer.AddDocumentsAsync(documents, None);
            await writer.SealAsync(
                ArchiveTestData.Manifest(1, 0, 0, 0, 0, 0),
                None
            );
        }

        byte[] bytes = await File.ReadAllBytesAsync(path);
        Assert.False(Contains(bytes, Encoding.UTF8.GetBytes(secretName)));
        Assert.False(Contains(bytes, Encoding.UTF8.GetBytes(secretValue)));
        Assert.False(Contains(bytes, Encoding.UTF8.GetBytes("secrets")));
        Assert.True(Contains(bytes, Encoding.UTF8.GetBytes("\"p1\"")));
    }

    private static bool Contains(byte[] haystack, byte[] needle) =>
        haystack.AsSpan().IndexOf(needle) >= 0;
}
