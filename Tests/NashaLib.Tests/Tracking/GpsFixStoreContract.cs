/*
 * Module Name
 *
 *      GpsFixStoreContract.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/position-data.md section 3
 *
 * Abstract
 *
 *      The contract every IGpsFixStore keeps, run against InMemory and Sqlite
 *      by derived classes: duplicates ignored and counted, ordered time-range
 *      reads, counts by day, vessels kept apart, and a bad GPS fix refusing its
 *      whole batch.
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
using Microsoft.Data.Sqlite;
using NashaLib.Common;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public abstract class GpsFixStoreContract
{
    private static readonly DateTimeOffset _noon = new(
        2025,
        6,
        15,
        12,
        0,
        0,
        TimeSpan.Zero
    );

    private static CancellationToken None => CancellationToken.None;

    private IGpsFixStore? _store;

    protected IGpsFixStore Store => _store ??= CreateStore();

    internal abstract IGpsFixStore CreateStore();

    private static GpsFix MakeGpsFix(
        string gpsFixId,
        DateTimeOffset time,
        string source = "inreach-1",
        string vessel = Vessels.Nasha,
        double latitude = -41.5
    ) =>
        GpsFixFacts.MakeGpsFix(gpsFixId, time, source, vessel) with
        {
            Latitude = latitude,
        };

    [Fact]
    public async Task TheTimeBoundsOfAVesselWithNoGpsFixAreNull()
    {
        Assert.Null((await Store.TimeBoundsAsync(Vessels.Nasha, None)).Value);
    }

    [Fact]
    public async Task TheTimeBoundsAreTheOldestAndTheNewestGpsFixTimeOfThatVesselOnly()
    {
        await Store.WriteAsync(
            [
                MakeGpsFix("b", _noon.AddDays(2)),
                MakeGpsFix("a", _noon),
                MakeGpsFix("c", _noon.AddDays(1)),
                MakeGpsFix("s", _noon.AddDays(40), vessel: Vessels.Sim),
            ],
            None
        );

        GpsFixTimeBounds bounds = (
            await Store.TimeBoundsAsync(Vessels.Nasha, None)
        ).Value!;

        Assert.Equal(_noon, bounds.Oldest);
        Assert.Equal(_noon.AddDays(2), bounds.Newest);
    }

    [Fact]
    public async Task TheCountUpToIsInclusiveOfTheEndAndCountsOneVesselOnly()
    {
        await Store.WriteAsync(
            [
                MakeGpsFix("a", _noon),
                MakeGpsFix("b", _noon.AddHours(1)),
                MakeGpsFix("c", _noon.AddHours(2)),
                MakeGpsFix("s", _noon, vessel: Vessels.Sim),
            ],
            None
        );

        Assert.Equal(
            2,
            (
                await Store.CountUpToAsync(
                    Vessels.Nasha,
                    _noon.AddHours(1),
                    None
                )
            ).Value
        );
        Assert.Equal(
            0,
            (
                await Store.CountUpToAsync(
                    Vessels.Nasha,
                    _noon.AddSeconds(-1),
                    None
                )
            ).Value
        );
    }

    private async Task<GpsFix[]> ReadAllAsync(
        string vessel = Vessels.Nasha,
        string? source = null
    ) =>
        [
            .. (
                await Store.ReadAsync(
                    new GpsFixRangeQuery(
                        vessel,
                        DateTimeOffset.UnixEpoch,
                        DateTimeOffset.UnixEpoch.AddYears(200)
                    )
                    {
                        Source = source,
                    },
                    None
                )
            ).Value,
        ];

    [Fact]
    public async Task WritingNewGpsFixesCountsThemAsWritten()
    {
        GpsFixWriteCounts counts = (
            await Store.WriteAsync(
                [MakeGpsFix("1", _noon), MakeGpsFix("2", _noon.AddMinutes(1))],
                None
            )
        ).Value;

        Assert.Equal(new GpsFixWriteCounts(2, 0), counts);
        Assert.Equal(2, (await ReadAllAsync()).Length);
    }

    [Fact]
    public async Task AnEmptyBatchWritesNothing()
    {
        Assert.Equal(
            new GpsFixWriteCounts(0, 0),
            (await Store.WriteAsync([], None)).Value
        );
    }

    [Fact]
    public async Task AGpsFixAlreadyStoredIsIgnoredAndCountedAndKeepsItsFirstValues()
    {
        await Store.WriteAsync([MakeGpsFix("1", _noon, latitude: -41.5)], None);

        GpsFixWriteCounts again = (
            await Store.WriteAsync(
                [
                    MakeGpsFix("1", _noon, latitude: -10.0),
                    MakeGpsFix("2", _noon.AddMinutes(1)),
                ],
                None
            )
        ).Value;

        Assert.Equal(new GpsFixWriteCounts(1, 1), again);
        Assert.Equal(-41.5, (await ReadAllAsync())[0].Latitude);
    }

    [Fact]
    public async Task TheSameGpsFixTwiceInOneBatchIsWrittenOnce()
    {
        GpsFixWriteCounts counts = (
            await Store.WriteAsync(
                [MakeGpsFix("1", _noon), MakeGpsFix("1", _noon)],
                None
            )
        ).Value;

        Assert.Equal(new GpsFixWriteCounts(1, 1), counts);
    }

    [Fact]
    public async Task ARerunOfTheSameBatchWritesNothingNew()
    {
        GpsFix[] batch = new[]
        {
            MakeGpsFix("1", _noon),
            MakeGpsFix("2", _noon.AddHours(13)),
            MakeGpsFix("3", _noon.AddDays(2)),
        };
        await Store.WriteAsync(batch, None);

        Assert.Equal(
            new GpsFixWriteCounts(0, 3),
            (await Store.WriteAsync(batch, None)).Value
        );
    }

    [Fact]
    public async Task TwoSourcesWithTheSameGpsFixIdDoNotCollide()
    {
        GpsFixWriteCounts counts = (
            await Store.WriteAsync(
                [
                    MakeGpsFix("42", _noon, source: "inreach-1"),
                    MakeGpsFix("42", _noon, source: "inreach-2"),
                ],
                None
            )
        ).Value;

        Assert.Equal(new GpsFixWriteCounts(2, 0), counts);
        Assert.Single(await ReadAllAsync(source: "inreach-2"));
    }

    [Fact]
    public async Task TheSameGpsFixIdOnTheTwoVesselsDoesNotCollide()
    {
        GpsFixWriteCounts counts = (
            await Store.WriteAsync(
                [
                    MakeGpsFix("42", _noon),
                    MakeGpsFix("42", _noon, vessel: Vessels.Sim),
                ],
                None
            )
        ).Value;

        Assert.Equal(new GpsFixWriteCounts(2, 0), counts);
        Assert.Single(await ReadAllAsync(Vessels.Nasha));
        Assert.Single(await ReadAllAsync(Vessels.Sim));
    }

    [Fact]
    public async Task ReadsComeBackOldestFirstWhateverTheWriteOrder()
    {
        await Store.WriteAsync(
            [
                MakeGpsFix("c", _noon.AddHours(2)),
                MakeGpsFix("a", _noon),
                MakeGpsFix("b", _noon.AddHours(1)),
            ],
            None
        );

        Assert.Equal(
            ["a", "b", "c"],
            (await ReadAllAsync()).Select(gpsFix => gpsFix.SourceGpsFixId)
        );
    }

    [Fact]
    public async Task GpsFixesAtTheSameTimeComeBackInIdOrder()
    {
        await Store.WriteAsync(
            [
                MakeGpsFix("b", _noon),
                MakeGpsFix("a", _noon),
                MakeGpsFix("c", _noon),
            ],
            None
        );

        Assert.Equal(
            ["a", "b", "c"],
            (await ReadAllAsync()).Select(gpsFix => gpsFix.SourceGpsFixId)
        );
    }

    [Fact]
    public async Task ATimeRangeIncludesItsStartAndExcludesItsEnd()
    {
        await Store.WriteAsync(
            [
                MakeGpsFix("a", _noon),
                MakeGpsFix("b", _noon.AddMinutes(1)),
                MakeGpsFix("c", _noon.AddMinutes(2)),
            ],
            None
        );

        IReadOnlyList<GpsFix> found = (
            await Store.ReadAsync(
                new GpsFixRangeQuery(Vessels.Nasha, _noon, _noon.AddMinutes(2)),
                None
            )
        ).Value;

        Assert.Equal(["a", "b"], found.Select(gpsFix => gpsFix.SourceGpsFixId));
    }

    [Fact]
    public async Task ATimeRangeReachesAcrossDays()
    {
        DateTimeOffset late = new(2025, 6, 15, 23, 59, 59, TimeSpan.Zero);
        await Store.WriteAsync(
            [
                MakeGpsFix("a", late),
                MakeGpsFix("b", late.AddSeconds(1)),
                MakeGpsFix("c", late.AddDays(1)),
            ],
            None
        );

        IReadOnlyList<GpsFix> found = (
            await Store.ReadAsync(
                new GpsFixRangeQuery(Vessels.Nasha, late, late.AddDays(1)),
                None
            )
        ).Value;

        Assert.Equal(["a", "b"], found.Select(gpsFix => gpsFix.SourceGpsFixId));
    }

    [Fact]
    public async Task AReadCanBeNarrowedToOneSourceAndStaysInItsVessel()
    {
        await Store.WriteAsync(
            [
                MakeGpsFix("a", _noon),
                MakeGpsFix("b", _noon, source: "inreach-2"),
                MakeGpsFix("c", _noon, vessel: Vessels.Sim),
            ],
            None
        );

        Assert.Equal(
            ["a"],
            (await ReadAllAsync(source: "inreach-1")).Select(gpsFix =>
                gpsFix.SourceGpsFixId
            )
        );
        Assert.Equal(2, (await ReadAllAsync()).Length);
    }

    [Fact]
    public async Task EveryFieldComesBackAsItWentIn()
    {
        GpsFix gpsFix = MakeGpsFix(
            "1",
            new DateTimeOffset(2025, 6, 15, 22, 8, 45, 123, TimeSpan.Zero)
        );
        await Store.WriteAsync([gpsFix], None);

        Assert.Equal(gpsFix, Assert.Single(await ReadAllAsync()));
    }

    [Fact]
    public async Task CountsAreBySourceAndUtcDay()
    {
        DateTimeOffset lastSecond = new(2025, 6, 15, 23, 59, 59, TimeSpan.Zero);
        await Store.WriteAsync(
            [
                MakeGpsFix("1", lastSecond),
                MakeGpsFix("2", lastSecond.AddSeconds(1)),
                MakeGpsFix("3", lastSecond.AddSeconds(2)),
                MakeGpsFix("4", lastSecond, source: "inreach-2"),
                MakeGpsFix("5", lastSecond, vessel: Vessels.Sim),
            ],
            None
        );

        IReadOnlyList<GpsFixCount> counts = (
            await Store.CountAsync(Vessels.Nasha, null, None)
        ).Value;

        Assert.Equal(
            [
                new GpsFixCount(Vessels.Nasha, "inreach-1", "2025-06-15", 1),
                new GpsFixCount(Vessels.Nasha, "inreach-1", "2025-06-16", 2),
                new GpsFixCount(Vessels.Nasha, "inreach-2", "2025-06-15", 1),
            ],
            counts
        );
        Assert.Equal(
            2,
            (await Store.CountAsync(Vessels.Nasha, "inreach-1", None))
                .Value
                .Count
        );
        Assert.Empty(
            (await Store.CountAsync(Vessels.Nasha, "nobody", None)).Value
        );
    }

    [Fact]
    public async Task DeletingAVesselRemovesOnlyItsGpsFixes()
    {
        await Store.WriteAsync(
            [
                MakeGpsFix("1", _noon, vessel: Vessels.Sim),
                MakeGpsFix("2", _noon.AddDays(3), vessel: Vessels.Sim),
                MakeGpsFix("3", _noon),
            ],
            None
        );

        int deleted = (await Store.DeleteVesselAsync(Vessels.Sim, None)).Value;

        Assert.Equal(2, deleted);
        Assert.Empty(await ReadAllAsync(Vessels.Sim));
        Assert.Single(await ReadAllAsync(Vessels.Nasha));
        Assert.Equal(
            0,
            (await Store.DeleteVesselAsync(Vessels.Sim, None)).Value
        );
    }

    [Fact]
    public async Task DeletingAnUnknownVesselIsNotFound()
    {
        Result<int> result = await Store.DeleteVesselAsync("pirate", None);

        Assert.Equal(ErrorKind.NotFound, result.Error!.Kind);
    }

    [Fact]
    public async Task ABadGpsFixRefusesTheWholeBatchAndWritesNothing()
    {
        GpsFix bad = MakeGpsFix("2", _noon.AddMinutes(1)) with
        {
            Latitude = 91,
        };

        Result<GpsFixWriteCounts> result = await Store.WriteAsync(
            [MakeGpsFix("1", _noon), bad],
            None
        );

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Empty(await ReadAllAsync());
    }

    [Fact]
    public async Task AGpsFixFromBefore1970IsRefused()
    {
        Result<GpsFixWriteCounts> result = await Store.WriteAsync(
            [
                MakeGpsFix(
                    "1",
                    new DateTimeOffset(1969, 6, 1, 0, 0, 0, TimeSpan.Zero)
                ),
            ],
            None
        );

        Assert.True(result.IsFailure);
    }

    [Fact]
    public async Task TheStoreIsReady()
    {
        Assert.True((await Store.CheckReadyAsync(None)).IsSuccess);
    }
}

public sealed class InMemoryGpsFixStoreContractFacts : GpsFixStoreContract
{
    internal override IGpsFixStore CreateStore() => new InMemoryGpsFixStore();
}

public sealed class SqliteGpsFixStoreContractFacts
    : GpsFixStoreContract,
        IDisposable
{
    private readonly TempSqliteFile _file = new();

    internal override IGpsFixStore CreateStore() =>
        new SqliteGpsFixStore(_file.NewDatabase());

    public void Dispose() => _file.Dispose();
}

public sealed class SqliteGpsFixStoreFacts : IDisposable
{
    private readonly TempSqliteFile _file = new();

    public void Dispose() => _file.Dispose();

    [Fact]
    public async Task GpsFixesOutliveTheStoreThatWroteThemAndAreSharedByTwoOfThem()
    {
        await new SqliteGpsFixStore(_file.NewDatabase()).WriteAsync(
            [GpsFixFacts.MakeGpsFix("1")],
            CancellationToken.None
        );

        SqliteGpsFixStore second = new(_file.NewDatabase());

        Assert.Equal(
            new GpsFixWriteCounts(0, 1),
            (
                await second.WriteAsync(
                    [GpsFixFacts.MakeGpsFix("1")],
                    CancellationToken.None
                )
            ).Value
        );
        Assert.Single(
            (
                await second.CountAsync(
                    Vessels.Nasha,
                    null,
                    CancellationToken.None
                )
            ).Value
        );
    }

    [Fact]
    public async Task TheLogbookTablesAreUntouchedByTheGpsFixesTable()
    {
        SqliteDatabase database = _file.NewDatabase();
        await new SqliteGpsFixStore(database).WriteAsync(
            [GpsFixFacts.MakeGpsFix("1")],
            CancellationToken.None
        );

        await using SqliteConnection connection = await database.OpenAsync(
            CancellationToken.None
        );
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText =
            "SELECT name FROM sqlite_master WHERE type = 'table' ORDER BY name";
        await using SqliteDataReader reader =
            await command.ExecuteReaderAsync();
        List<string> tables = new();
        while (await reader.ReadAsync())
        {
            tables.Add(reader.GetString(0));
        }

        Assert.Equal(
            [
                "audit_log",
                "blob_chunks",
                "blobs",
                "documents",
                "gps_fixes",
                "secrets",
            ],
            tables.Where(name =>
                !name.StartsWith("sqlite_", StringComparison.Ordinal)
            )
        );
    }
}
