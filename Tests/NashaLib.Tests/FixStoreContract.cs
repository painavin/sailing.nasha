/*
 * Module Name
 *
 *      FixStoreContract.cs
 *
 * Abstract
 *
 *      The contract every IFixStore keeps (decision #82), run against InMemory and Sqlite by derived classes:
 *      duplicates ignored and counted, ordered time-range reads, counts by day, vessels kept apart, and a bad
 *      fix refusing its whole batch.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using NashaLib.Domain;
using NashaLib.Domain.Tracking;
using NashaLib.Storage;
using NashaLib.Storage.InMemory;
using NashaLib.Storage.Sqlite;

using Xunit;

namespace NashaLib.Tests;

public abstract class FixStoreContract
{
    private static readonly DateTimeOffset _noon = new(2025, 6, 15, 12, 0, 0, TimeSpan.Zero);

    private static CancellationToken None => CancellationToken.None;

    private IFixStore? _store;

    protected IFixStore Store => _store ??= CreateStore();

    internal abstract IFixStore CreateStore();

    private static PositionFix Fix(string fixId, DateTimeOffset time, string source = "inreach-1", string vessel = Vessels.Nasha, double latitude = -41.5) =>
        PositionFixFacts.Fix(fixId, time, source, vessel) with { Latitude = latitude };

    private async Task<PositionFix[]> ReadAllAsync(string vessel = Vessels.Nasha, string? source = null) =>
        [.. (await Store.ReadAsync(
            new FixRangeQuery(vessel, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddYears(200)) { Source = source }, None)).Value];

    [Fact]
    public async Task WritingNewFixesCountsThemAsWritten()
    {
        var counts = (await Store.WriteAsync([Fix("1", _noon), Fix("2", _noon.AddMinutes(1))], None)).Value;

        Assert.Equal(new FixWriteCounts(2, 0), counts);
        Assert.Equal(2, (await ReadAllAsync()).Length);
    }

    [Fact]
    public async Task AnEmptyBatchWritesNothing()
    {
        Assert.Equal(new FixWriteCounts(0, 0), (await Store.WriteAsync([], None)).Value);
    }

    [Fact]
    public async Task AFixAlreadyStoredIsIgnoredAndCountedAndKeepsItsFirstValues()
    {
        await Store.WriteAsync([Fix("1", _noon, latitude: -41.5)], None);

        var again = (await Store.WriteAsync([Fix("1", _noon, latitude: -10.0), Fix("2", _noon.AddMinutes(1))], None)).Value;

        Assert.Equal(new FixWriteCounts(1, 1), again);
        Assert.Equal(-41.5, (await ReadAllAsync())[0].Latitude);
    }

    [Fact]
    public async Task TheSameFixTwiceInOneBatchIsWrittenOnce()
    {
        var counts = (await Store.WriteAsync([Fix("1", _noon), Fix("1", _noon)], None)).Value;

        Assert.Equal(new FixWriteCounts(1, 1), counts);
    }

    [Fact]
    public async Task ARerunOfTheSameBatchWritesNothingNew()
    {
        var batch = new[] { Fix("1", _noon), Fix("2", _noon.AddHours(13)), Fix("3", _noon.AddDays(2)) };
        await Store.WriteAsync(batch, None);

        Assert.Equal(new FixWriteCounts(0, 3), (await Store.WriteAsync(batch, None)).Value);
    }

    [Fact]
    public async Task TwoSourcesWithTheSameFixIdDoNotCollide()
    {
        var counts = (await Store.WriteAsync([Fix("42", _noon, source: "inreach-1"), Fix("42", _noon, source: "inreach-2")], None)).Value;

        Assert.Equal(new FixWriteCounts(2, 0), counts);
        Assert.Single(await ReadAllAsync(source: "inreach-2"));
    }

    [Fact]
    public async Task TheSameFixIdOnTheTwoVesselsDoesNotCollide()
    {
        var counts = (await Store.WriteAsync([Fix("42", _noon), Fix("42", _noon, vessel: Vessels.Sim)], None)).Value;

        Assert.Equal(new FixWriteCounts(2, 0), counts);
        Assert.Single(await ReadAllAsync(Vessels.Nasha));
        Assert.Single(await ReadAllAsync(Vessels.Sim));
    }

    [Fact]
    public async Task ReadsComeBackOldestFirstWhateverTheWriteOrder()
    {
        await Store.WriteAsync([Fix("c", _noon.AddHours(2)), Fix("a", _noon), Fix("b", _noon.AddHours(1))], None);

        Assert.Equal(["a", "b", "c"], (await ReadAllAsync()).Select(fix => fix.SourceFixId));
    }

    [Fact]
    public async Task FixesAtTheSameTimeComeBackInIdOrder()
    {
        await Store.WriteAsync([Fix("b", _noon), Fix("a", _noon), Fix("c", _noon)], None);

        Assert.Equal(["a", "b", "c"], (await ReadAllAsync()).Select(fix => fix.SourceFixId));
    }

    [Fact]
    public async Task ATimeRangeIncludesItsStartAndExcludesItsEnd()
    {
        await Store.WriteAsync([Fix("a", _noon), Fix("b", _noon.AddMinutes(1)), Fix("c", _noon.AddMinutes(2))], None);

        var found = (await Store.ReadAsync(new FixRangeQuery(Vessels.Nasha, _noon, _noon.AddMinutes(2)), None)).Value;

        Assert.Equal(["a", "b"], found.Select(fix => fix.SourceFixId));
    }

    [Fact]
    public async Task ATimeRangeReachesAcrossDays()
    {
        var late = new DateTimeOffset(2025, 6, 15, 23, 59, 59, TimeSpan.Zero);
        await Store.WriteAsync([Fix("a", late), Fix("b", late.AddSeconds(1)), Fix("c", late.AddDays(1))], None);

        var found = (await Store.ReadAsync(new FixRangeQuery(Vessels.Nasha, late, late.AddDays(1)), None)).Value;

        Assert.Equal(["a", "b"], found.Select(fix => fix.SourceFixId));
    }

    [Fact]
    public async Task AReadCanBeNarrowedToOneSourceAndStaysInItsVessel()
    {
        await Store.WriteAsync([Fix("a", _noon), Fix("b", _noon, source: "inreach-2"), Fix("c", _noon, vessel: Vessels.Sim)], None);

        Assert.Equal(["a"], (await ReadAllAsync(source: "inreach-1")).Select(fix => fix.SourceFixId));
        Assert.Equal(2, (await ReadAllAsync()).Length);
    }

    [Fact]
    public async Task EveryFieldComesBackAsItWentIn()
    {
        var fix = Fix("1", new DateTimeOffset(2025, 6, 15, 22, 8, 45, 123, TimeSpan.Zero));
        await Store.WriteAsync([fix], None);

        Assert.Equal(fix, Assert.Single(await ReadAllAsync()));
    }

    [Fact]
    public async Task CountsAreBySourceAndUtcDay()
    {
        var lastSecond = new DateTimeOffset(2025, 6, 15, 23, 59, 59, TimeSpan.Zero);
        await Store.WriteAsync(
            [
                Fix("1", lastSecond),
                Fix("2", lastSecond.AddSeconds(1)),
                Fix("3", lastSecond.AddSeconds(2)),
                Fix("4", lastSecond, source: "inreach-2"),
                Fix("5", lastSecond, vessel: Vessels.Sim),
            ],
            None);

        var counts = (await Store.CountAsync(Vessels.Nasha, null, None)).Value;

        Assert.Equal(
            [
                new FixCount(Vessels.Nasha, "inreach-1", "2025-06-15", 1),
                new FixCount(Vessels.Nasha, "inreach-1", "2025-06-16", 2),
                new FixCount(Vessels.Nasha, "inreach-2", "2025-06-15", 1),
            ],
            counts);
        Assert.Equal(2, (await Store.CountAsync(Vessels.Nasha, "inreach-1", None)).Value.Count);
        Assert.Empty((await Store.CountAsync(Vessels.Nasha, "nobody", None)).Value);
    }

    [Fact]
    public async Task DeletingAVesselRemovesOnlyItsFixes()
    {
        await Store.WriteAsync([Fix("1", _noon, vessel: Vessels.Sim), Fix("2", _noon.AddDays(3), vessel: Vessels.Sim), Fix("3", _noon)], None);

        var deleted = (await Store.DeleteVesselAsync(Vessels.Sim, None)).Value;

        Assert.Equal(2, deleted);
        Assert.Empty(await ReadAllAsync(Vessels.Sim));
        Assert.Single(await ReadAllAsync(Vessels.Nasha));
        Assert.Equal(0, (await Store.DeleteVesselAsync(Vessels.Sim, None)).Value);
    }

    [Fact]
    public async Task DeletingAnUnknownVesselIsNotFound()
    {
        var result = await Store.DeleteVesselAsync("pirate", None);

        Assert.Equal(ErrorKind.NotFound, result.Error!.Kind);
    }

    [Fact]
    public async Task ABadFixRefusesTheWholeBatchAndWritesNothing()
    {
        var bad = Fix("2", _noon.AddMinutes(1)) with { Latitude = 91 };

        var result = await Store.WriteAsync([Fix("1", _noon), bad], None);

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Empty(await ReadAllAsync());
    }

    [Fact]
    public async Task AFixFromBefore1970IsRefused()
    {
        var result = await Store.WriteAsync([Fix("1", new DateTimeOffset(1969, 6, 1, 0, 0, 0, TimeSpan.Zero))], None);

        Assert.True(result.IsFailure);
    }

    [Fact]
    public async Task TheStoreIsReady()
    {
        Assert.True((await Store.CheckReadyAsync(None)).IsSuccess);
    }
}

public sealed class InMemoryFixStoreContractFacts : FixStoreContract
{
    internal override IFixStore CreateStore() => new InMemoryFixStore();
}

public sealed class SqliteFixStoreContractFacts : FixStoreContract, IDisposable
{
    private readonly TempSqliteFile _file = new();

    internal override IFixStore CreateStore() => new SqliteFixStore(_file.NewDatabase());

    public void Dispose() => _file.Dispose();
}

public sealed class SqliteFixStoreFacts : IDisposable
{
    private readonly TempSqliteFile _file = new();

    public void Dispose() => _file.Dispose();

    [Fact]
    public async Task FixesOutliveTheStoreThatWroteThemAndAreSharedByTwoOfThem()
    {
        await new SqliteFixStore(_file.NewDatabase()).WriteAsync([PositionFixFacts.Fix("1")], CancellationToken.None);

        var second = new SqliteFixStore(_file.NewDatabase());

        Assert.Equal(new FixWriteCounts(0, 1), (await second.WriteAsync([PositionFixFacts.Fix("1")], CancellationToken.None)).Value);
        Assert.Single((await second.CountAsync(Vessels.Nasha, null, CancellationToken.None)).Value);
    }

    [Fact]
    public async Task TheLogbookTablesAreUntouchedByTheFixesTable()
    {
        var database = _file.NewDatabase();
        await new SqliteFixStore(database).WriteAsync([PositionFixFacts.Fix("1")], CancellationToken.None);

        await using var connection = await database.OpenAsync(CancellationToken.None);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' ORDER BY name";
        await using var reader = await command.ExecuteReaderAsync();
        var tables = new System.Collections.Generic.List<string>();
        while (await reader.ReadAsync())
        {
            tables.Add(reader.GetString(0));
        }

        Assert.Equal(["audit_log", "documents", "fixes"], tables.Where(name => !name.StartsWith("sqlite_", StringComparison.Ordinal)));
    }
}
