/*
 * Module Name
 *
 *      LocalExportFacts.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 4
 *
 * Abstract
 *
 *      The Local stores: SQLite documents in id order per vessel (an expired reading and a table not made yet included), and the local blob folders with their content type and metadata.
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
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Time.Testing;
using NashaLib.Common;
using NashaLib.Export;
using Xunit;

namespace NashaLib.Tests;

public sealed class LocalExportFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static async Task Insert(
        SqliteDatabase database,
        string sql,
        params (string Name, object Value)[] values
    )
    {
        await using SqliteConnection connection = await database.OpenAsync(
            None
        );
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        foreach ((string name, object value) in values)
        {
            command.Parameters.AddWithValue(name, value);
        }

        await command.ExecuteNonQueryAsync(None);
    }

    private static async Task<List<ExportDocument>> ReadAll(
        IExportDocumentSource source,
        string vessel = "nasha"
    )
    {
        List<ExportDocument> found = [];
        await foreach (
            ExportDocument document in source.ReadAsync(vessel, None)
        )
        {
            found.Add(document);
        }

        return found;
    }

    [Fact]
    public async Task LogbookRowsComeBackInIdOrderForTheVesselOnly()
    {
        using TempSqliteFile file = new();
        SqliteDatabase database = file.NewDatabase();
        foreach (
            (string vessel, string id) in new[]
            {
                ("nasha", "b"),
                ("nasha", "a"),
                ("sim", "c"),
            }
        )
        {
            await Insert(
                database,
                "INSERT INTO documents (vessel_id, id, type, etag, updated_at, body) VALUES (@v, @i, 'task', 'e', 'now', @b)",
                ("@v", vessel),
                ("@i", id),
                (
                    "@b",
                    $"{{\"id\":\"{id}\",\"type\":\"task\",\"vesselId\":\"{vessel}\"}}"
                )
            );
        }

        SqliteExportDocumentSource source = new(
            "logbook",
            SqliteExportQueries.Logbook,
            database,
            new FakeTimeProvider()
        );

        Assert.Equal(["a", "b"], (await ReadAll(source)).Select(d => d.Id));
        Assert.Equal(2, await source.CountAsync("nasha", None));
        Assert.Equal(1, await source.CountAsync("sim", None));
    }

    [Fact]
    public async Task ATableNotMadeYetIsEmptyNotAnError()
    {
        using TempSqliteFile file = new();
        SqliteExportDocumentSource source = new(
            "readings",
            SqliteExportQueries.Readings,
            file.NewDatabase(),
            new FakeTimeProvider()
        );

        Assert.Empty(await ReadAll(source));
        Assert.Equal(0, await source.CountAsync("nasha", None));
    }

    [Fact]
    public async Task ExpiredReadingsAreLeftOutAndTheOneExpiringNowIsToo()
    {
        using TempSqliteFile file = new();
        SqliteDatabase database = file.NewDatabase();
        FakeTimeProvider clock = new(ExportHarness.Start);
        await Insert(
            database,
            "CREATE TABLE reading_documents (vessel_id TEXT, id TEXT, version TEXT, type TEXT, series_id TEXT, at INTEGER, expires_at INTEGER, body TEXT)"
        );
        long now = ExportHarness.Start.ToUnixTimeMilliseconds();
        foreach (
            (string id, object? expires) in new (string, object?)[]
            {
                ("keep-null", DBNull.Value),
                ("keep-later", now + 1),
                ("gone-now", now),
                ("gone-before", now - 1),
            }
        )
        {
            await Insert(
                database,
                "INSERT INTO reading_documents VALUES ('nasha', @i, 'v', 'reading', 's', 0, @e, @b)",
                ("@i", id),
                ("@e", expires ?? DBNull.Value),
                ("@b", $"{{\"id\":\"{id}\",\"type\":\"reading\"}}")
            );
        }

        SqliteExportDocumentSource source = new(
            "readings",
            SqliteExportQueries.Readings,
            database,
            clock
        );

        Assert.Equal(
            ["keep-later", "keep-null"],
            (await ReadAll(source)).Select(d => d.Id)
        );
        Assert.Equal(2, await source.CountAsync("nasha", None));
    }

    [Fact]
    public async Task GpsFixesAreReadByDayThenId()
    {
        using TempSqliteFile file = new();
        SqliteDatabase database = file.NewDatabase();
        foreach (
            (string day, string id) in new[]
            {
                ("2026-12-02", "a"),
                ("2026-12-01", "z"),
            }
        )
        {
            await Insert(
                database,
                "INSERT INTO gps_fixes (vessel_id, day, id, source, time_ms, body) VALUES ('nasha', @d, @i, 's', 1, @b)",
                ("@d", day),
                ("@i", id),
                ("@b", $"{{\"id\":\"{id}\",\"type\":\"gpsFix\"}}")
            );
        }

        SqliteExportDocumentSource source = new(
            "telemetry",
            SqliteExportQueries.Telemetry,
            database,
            new FakeTimeProvider()
        );

        Assert.Equal(["z", "a"], (await ReadAll(source)).Select(d => d.Id));
    }

    [Fact]
    public async Task LocalBlobsKeepContentTypeMetadataAndTheRawPrefix()
    {
        string root = Path.Combine(
            Path.GetTempPath(),
            $"nasha-blobs-{Guid.NewGuid():N}"
        );
        try
        {
            LocalExportBlobs blobs = new(
                new Dictionary<string, LocalBlobRoot>
                {
                    ["media"] = new(Path.Combine(root, "media")),
                    ["raw"] = new(Path.Combine(root, "raw"), "raw/"),
                }
            );
            await blobs.UploadAsync(
                new ExportBlob(
                    "media",
                    "nasha/n/f",
                    0,
                    "image/png",
                    new Dictionary<string, string> { ["k"] = "v" }
                ),
                new MemoryStream([1, 2]),
                None
            );
            await blobs.UploadAsync(
                new ExportBlob(
                    "raw",
                    "raw/kml/2026/12/a.kml.gz",
                    0,
                    null,
                    new Dictionary<string, string>()
                ),
                new MemoryStream([3]),
                None
            );

            List<ExportBlob> media = [];
            await foreach (ExportBlob blob in blobs.ListAsync("media", None))
            {
                media.Add(blob);
            }

            ExportBlob only = Assert.Single(media);
            Assert.Equal("nasha/n/f", only.Name);
            Assert.Equal(2, only.Size);
            Assert.Equal("image/png", only.ContentType);
            Assert.Equal("v", only.Metadata["k"]);
            Assert.True(
                File.Exists(Path.Combine(root, "raw/kml/2026/12/a.kml.gz"))
            );
            ExportBlob raw = (
                await blobs.FindAsync("raw", "raw/kml/2026/12/a.kml.gz", None)
            )!;
            Assert.Null(raw.ContentType);
            Assert.Equal(
                await blobs.HashAsync(only, None),
                Convert.ToHexStringLower(
                    System.Security.Cryptography.SHA256.HashData(
                        new byte[] { 1, 2 }
                    )
                )
            );
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public async Task AFolderThatDoesNotExistListsNothingAndAStrayTempFileIsSkipped()
    {
        string root = Path.Combine(
            Path.GetTempPath(),
            $"nasha-blobs-{Guid.NewGuid():N}"
        );
        LocalExportBlobs blobs = new(
            new Dictionary<string, LocalBlobRoot> { ["media"] = new(root) }
        );
        List<ExportBlob> none = [];
        await foreach (ExportBlob blob in blobs.ListAsync("media", None))
        {
            none.Add(blob);
        }

        Assert.Empty(none);
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(Path.Combine(root, "x.tmp"), "t");
            await foreach (ExportBlob blob in blobs.ListAsync("media", None))
            {
                none.Add(blob);
            }

            Assert.Empty(none);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
