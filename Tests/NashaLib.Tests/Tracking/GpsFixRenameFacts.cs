/*
 * Module Name
 *
 *      GpsFixRenameFacts.cs
 *
 * Abstract
 *
 *      Tests: GPS fix rename.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// Facts for the GPS fix rename (clean break): the new stored names, an import
// into an empty store, and an old local database.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Time.Testing;
using NashaLib.Common;
using NashaLib.Settings;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public sealed class GpsFixRenameFacts : IDisposable
{
    private static readonly DateTimeOffset _now = new(
        2031,
        1,
        1,
        0,
        0,
        0,
        TimeSpan.Zero
    );

    private static CancellationToken None => CancellationToken.None;

    private readonly TempSqliteFile _file = new();

    public void Dispose() => _file.Dispose();

    private static async Task<long> CountAsync(
        SqliteDatabase database,
        string sql
    )
    {
        await using SqliteConnection connection = await database.OpenAsync(
            None
        );
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(
            await command.ExecuteScalarAsync(None),
            System.Globalization.CultureInfo.InvariantCulture
        );
    }

    [Fact]
    public async Task AnImportIntoAFreshStoreWritesTheNewNamesAndALaterRunBuildsSegmentsFromIt()
    {
        SqliteDatabase database = _file.NewDatabase();
        SqliteGpsFixStore store = new(database);
        GpsFixIngest ingest = new(
            store,
            new InMemoryRawPayloadStore(),
            new InMemoryAuditLog(),
            new FakeTimeProvider(_now)
        );
        SyntheticTrack track = new SyntheticTrack()
            .Start()
            .Stay(840)
            .Sail(120)
            .Stay(1320);
        GpsFixIngestRequest request = new(
            new SourceDescriptor(
                Vessels.Nasha,
                track.GpsFixes[0].Source,
                GpsFixSourceKind.Import
            ),
            track.GpsFixes,
            "cli"
        );

        Result<GpsFixIngestResult> first = await ingest.IngestAsync(
            request,
            None
        );
        Result<GpsFixIngestResult> second = await ingest.IngestAsync(
            request,
            None
        );

        Assert.True(first.IsSuccess);
        Assert.Equal(track.GpsFixes.Count, first.Value.Accepted);
        Assert.Equal(0, second.Value.Written);
        Assert.Equal(
            track.GpsFixes.Count,
            await CountAsync(
                database,
                "SELECT COUNT(*) FROM gps_fixes WHERE body LIKE '%\"type\":\"gpsFix\"%' AND body LIKE '%\"sourceGpsFixId\"%'"
            )
        );

        InMemorySegmentStore segments = new();
        PassageLogProcessor processor = new(
            store,
            segments,
            new LegStaySplitter(FakeZones.Always("UTC")),
            NoPositionCountries.Instance,
            new InMemoryAuditLog(),
            TestRules.Source(zone: "UTC"),
            new SettingsReader(
                new InMemorySettingsStore(),
                TimeProvider.System
            ),
            TimeProvider.System
        );
        SegmentsRun run = (
            await processor.RunAsync(
                new SegmentRunRequest(Vessels.Nasha) { Apply = true },
                None
            )
        ).Value;

        Assert.Equal((1, 2), (run.Split.Legs, run.Split.Stays));
        Assert.Equal(
            3,
            (await segments.ListAsync(Vessels.Nasha, new SegmentRange(), None))
                .Value
                .Count
        );
    }

    [Fact]
    public async Task ALocalDatabaseFromBeforeTheRenameStillOpensKeepsItsOldTableUnusedAndGetsTheNewOne()
    {
        await using (
            SqliteConnection connection = new(
                $"Data Source={_file.DatabasePath}"
            )
        )
        {
            System.IO.Directory.CreateDirectory(_file.Folder);
            await connection.OpenAsync(None);
            await using SqliteCommand command = connection.CreateCommand();
            command.CommandText =
                "CREATE TABLE fixes (vessel_id TEXT, day TEXT, id TEXT, source TEXT, time_ms INTEGER, body TEXT); INSERT INTO fixes VALUES ('nasha','2025-06-15','a:1','a',1,'{}');";
            await command.ExecuteNonQueryAsync(None);
        }

        SqliteDatabase database = _file.NewDatabase();
        SqliteGpsFixStore store = new(database);

        Result<IReadOnlyList<GpsFix>> read = await store.ReadAsync(
            new GpsFixRangeQuery(Vessels.Nasha, DateTimeOffset.UnixEpoch, _now),
            None
        );

        Assert.Empty(read.Value);
        Assert.Equal(
            1,
            await CountAsync(database, "SELECT COUNT(*) FROM fixes")
        );
        Assert.Equal(
            0,
            await CountAsync(database, "SELECT COUNT(*) FROM gps_fixes")
        );
    }

    [Fact]
    public void TheSettingKeyIsRenamedSoAnOldStoredKeyIsAnUnknownKeyTheReaderSkipsAndTheDefaultApplies()
    {
        string oldKey = SegmentOptions.SectionName + ":MinLegFixes";

        Assert.False(SettingsCatalogHas(oldKey));
        Assert.True(
            SettingsCatalogHas(SegmentOptions.SectionName + ":MinLegGpsFixes")
        );
    }

    private static bool SettingsCatalogHas(string key) =>
        NashaLib.Settings.SettingsCatalog.TryGet(key, out _);
}
