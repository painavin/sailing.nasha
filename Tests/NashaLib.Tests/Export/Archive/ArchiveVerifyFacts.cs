/*
 * Module Name
 *
 *      ArchiveVerifyFacts.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 4.2
 *      docs/architecture/export/sqlite-archive.md section 12
 *
 * Abstract
 *
 *      What the archive verifier finds: a changed count, a missing chunk, a
 *      missing manifest row and a damaged file.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using NashaLib.Common;
using NashaLib.Export;
using Xunit;

namespace NashaLib.Tests;

public sealed class ArchiveFileVerifyFacts
{
    private static CancellationToken None => CancellationToken.None;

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

    private static async Task<ArchiveVerification> VerifyAsync(string path)
    {
        Result<IArchiveReader> opened = await new ArchiveFileStore().OpenAsync(
            path,
            None
        );
        await using IArchiveReader reader = opened.Value;
        return await new ArchiveVerifier().VerifyAsync(reader, None);
    }

    [Fact]
    public async Task AGoodFileHasNoProblemsAndItsCensus()
    {
        using ArchiveTempFolder folder = new();
        string path = await ArchiveTestData.SmallAsync(folder.File("a.sqlite"));

        ArchiveVerification result = await VerifyAsync(path);

        Assert.True(result.IsValid);
        Assert.Equal(3, result.Counts.Documents["logbook"].Count);
        Assert.Equal(2, result.Counts.Documents["logbook"].Types["project"]);
        Assert.Equal(1, result.Counts.Files);
        Assert.Equal(5, result.Counts.FileBytes);
        Assert.Equal(1, result.Counts.Settings);
        Assert.Equal(2, result.Counts.AuditEntries);
    }

    [Theory]
    [InlineData("DELETE FROM documents WHERE id = 'p1'", "logbook")]
    [InlineData("DELETE FROM documents WHERE id = 't1'", "task documents")]
    [InlineData("DELETE FROM settings", "settings")]
    [InlineData("DELETE FROM audit_entries WHERE entry_id = 'e1'", "audit")]
    [InlineData(
        "INSERT INTO documents VALUES ('telemetry','nasha','g1','gpsfix','{}')",
        "telemetry"
    )]
    public async Task AChangedCountIsFound(string sql, string expected)
    {
        using ArchiveTempFolder folder = new();
        string path = await ArchiveTestData.SmallAsync(folder.File("a.sqlite"));
        await ExecuteAsync(path, sql);

        ArchiveVerification result = await VerifyAsync(path);

        Assert.False(result.IsValid);
        Assert.Contains(result.Problems, problem => problem.Contains(expected));
    }

    [Fact]
    public async Task APartThatWasNotExportedButHasRowsIsFound()
    {
        using ArchiveTempFolder folder = new();
        ArchiveFileManifest manifest = ArchiveTestData.Manifest() with
        {
            Parts = ArchiveTestData.Manifest().Parts with { Audit = null },
        };
        string path = await ArchiveTestData.SmallAsync(
            folder.File("a.sqlite"),
            manifest
        );

        ArchiveVerification result = await VerifyAsync(path);

        Assert.Contains(result.Problems, p => p.Contains("audit entries"));
    }

    [Fact]
    public async Task AMissingChunkIsFound()
    {
        using ArchiveTempFolder folder = new();
        string path = await ArchiveTestData.SmallAsync(folder.File("a.sqlite"));
        await ExecuteAsync(path, "DELETE FROM file_chunks");

        ArchiveVerification result = await VerifyAsync(path);

        Assert.Contains(result.Problems, p => p.Contains("media/nasha/a"));
    }

    [Fact]
    public async Task AChunkWithNoFilesRowIsFound()
    {
        using ArchiveTempFolder folder = new();
        string path = await ArchiveTestData.SmallAsync(folder.File("a.sqlite"));
        await ExecuteAsync(path, "DELETE FROM files");

        ArchiveVerification result = await VerifyAsync(path);

        Assert.Contains(result.Problems, p => p.Contains("no files row"));
    }

    [Fact]
    public async Task AFilesRowWithAWrongSizeIsFound()
    {
        using ArchiveTempFolder folder = new();
        string path = await ArchiveTestData.SmallAsync(folder.File("a.sqlite"));
        await ExecuteAsync(path, "UPDATE files SET size = 6");

        ArchiveVerification result = await VerifyAsync(path);

        Assert.Contains(result.Problems, p => p.Contains("media/nasha/a"));
    }

    [Fact]
    public async Task AMissingManifestRowIsAnUnfinishedExport()
    {
        using ArchiveTempFolder folder = new();
        string path = await ArchiveTestData.SmallAsync(folder.File("a.sqlite"));
        await ExecuteAsync(path, "DELETE FROM manifest");

        ArchiveVerification result = await VerifyAsync(path);

        Assert.Null(result.Manifest);
        Assert.Contains(result.Problems, p => p.Contains("unfinished"));
    }

    [Fact]
    public async Task ADamagedFileIsRefused()
    {
        using ArchiveTempFolder folder = new();
        string path = folder.File("a.sqlite");
        Result<IArchiveWriter> created =
            await new ArchiveFileStore().CreateAsync(path, None);
        await using (IArchiveWriter writer = created.Value)
        {
            byte[] data = new byte[1024 * 1024];
            await writer.AddFileAsync(
                "media",
                "big",
                null,
                new System.Collections.Generic.Dictionary<string, string>(),
                new MemoryStream(data),
                None
            );
            await writer.SealAsync(
                ArchiveTestData.Manifest(0, 0, 1, data.Length, 0, 0),
                None
            );
        }

        string final = Path.GetFullPath(path);
        await using (
            FileStream file = new(final, FileMode.Open, FileAccess.ReadWrite)
        )
        {
            file.SetLength(file.Length / 2);
        }

        Result<IArchiveReader> opened = await new ArchiveFileStore().OpenAsync(
            final,
            None
        );
        if (opened.IsSuccess)
        {
            await using IArchiveReader reader = opened.Value;
            Assert.NotEqual("ok", await reader.IntegrityCheckAsync(None));
        }
        else
        {
            Assert.Equal(ErrorKind.Validation, opened.Error.Kind);
        }
    }
}
