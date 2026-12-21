/*
 * Module Name
 *
 *      ReadingsStoreContract.cs
 *
 * Reference
 *
 *      docs/architecture/readings/readings.md section 3
 *      docs/architecture/readings/readings.md section 4
 *
 * Abstract
 *
 *      The facts every readings store keeps, run for memory and SQLite: a
 *      reading is written once by its id, history pages newest first without
 *      gaps, deleting a series leaves none of its readings and none of
 *      another's, a reading expires by its time-to-live and a series does
 *      not, and an update that loses a race is applied again.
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
using NashaLib.Common;
using NashaLib.Readings;
using Xunit;

namespace NashaLib.Tests;

public abstract class ReadingsStoreContract
{
    private static readonly CancellationToken _none = CancellationToken.None;

    private static readonly DateTimeOffset _now = ReadingFixtures.Now;

    private const string Other = "m-bbbbbbbb";

    protected FixedTimeProvider Clock { get; } = new(_now);

    protected abstract IReadingsStore Create();

    private static ReadingSeries Series(string id = ReadingFixtures.SeriesId) =>
        ReadingFixtures.Series() with
        {
            Id = id,
            Name = $"Meter {id}",
        };

    private static Reading ReadingAt(
        int minutes,
        string seriesId = ReadingFixtures.SeriesId,
        double? value = null,
        ReadingSource source = ReadingSource.Manual
    ) =>
        new(
            Vessels.Nasha,
            seriesId,
            value ?? minutes,
            _now.AddMinutes(minutes),
            source,
            null
        );

    private static async Task<List<Reading>> AllAsync(
        IReadingsStore store,
        string seriesId = ReadingFixtures.SeriesId,
        int pageSize = 7
    )
    {
        List<Reading> all = [];
        string? cursor = null;
        do
        {
            ReadingPage page = await store.ListReadingsAsync(
                new ReadingsQuery(Vessels.Nasha, seriesId)
                {
                    After = cursor,
                    Limit = pageSize,
                },
                _none
            );
            all.AddRange(page.Items);
            cursor = page.NextCursor;
        } while (cursor is not null);

        return all;
    }

    [Fact]
    public async Task ASeriesIsCreatedOnceAndListedOldestFirst()
    {
        IReadingsStore store = Create();
        ReadingSeries later = Series(Other) with { CreatedAt = _now };

        Assert.True((await store.CreateSeriesAsync(later, _none)).IsSuccess);
        Assert.True((await store.CreateSeriesAsync(Series(), _none)).IsSuccess);
        Result<ReadingSeries> again = await store.CreateSeriesAsync(
            Series() with
            {
                Name = "Changed",
            },
            _none
        );

        Assert.Equal(ErrorKind.Conflict, again.Error?.Kind);
        Assert.Equal(
            [ReadingFixtures.SeriesId, Other],
            (await store.ListSeriesAsync(Vessels.Nasha, _none)).Select(series =>
                series.Id
            )
        );
        Assert.Empty(await store.ListSeriesAsync(Vessels.Sim, _none));
        Assert.Equal(
            Series(),
            await store.GetSeriesAsync(
                Vessels.Nasha,
                ReadingFixtures.SeriesId,
                _none
            )
        );
        Assert.Null(
            await store.GetSeriesAsync(Vessels.Nasha, "m-zzzzzzzz", _none)
        );
    }

    [Fact]
    public async Task ASeriesKeepsItsFeedLatestAndHistoryMark()
    {
        IReadingsStore store = Create();
        ReadingSeries full = Series() with
        {
            Audience = SeriesAudience.Owner,
            Feed = new SeriesFeed("propulsion.port.runTime", 0.000277778, 0),
            Latest = new LatestReading(
                1340.5,
                _now,
                ReadingSource.Push,
                "propulsion.port.runTime"
            ),
            LastHistory = new HistoryMark(_now, 1340.5, 1.25),
        };

        await store.CreateSeriesAsync(full, _none);

        Assert.Equal(
            full,
            await store.GetSeriesAsync(
                Vessels.Nasha,
                ReadingFixtures.SeriesId,
                _none
            )
        );
    }

    [Fact]
    public async Task AReadingIsWrittenOnceByItsId()
    {
        IReadingsStore store = Create();

        bool first = await store.AddReadingAsync(ReadingAt(1), 3600, _none);
        bool repeat = await store.AddReadingAsync(
            ReadingAt(1) with
            {
                Value = 999,
            },
            3600,
            _none
        );

        Assert.True(first);
        Assert.False(repeat);
        Assert.Equal([1], (await AllAsync(store)).Select(r => r.Value));
    }

    [Fact]
    public async Task HistoryPagesNewestFirstWithoutGapsOrRepeats()
    {
        IReadingsStore store = Create();
        for (int minute = 1; minute <= 20; minute++)
        {
            await store.AddReadingAsync(ReadingAt(minute), 3600, _none);
        }

        List<Reading> all = await AllAsync(store, pageSize: 7);

        Assert.Equal(
            Enumerable.Range(1, 20).Reverse().Select(minute => (double)minute),
            all.Select(reading => reading.Value)
        );
    }

    [Fact]
    public async Task TwoReadingsAtTheSameTimeFromTwoSourcesBothPage()
    {
        IReadingsStore store = Create();
        await store.AddReadingAsync(ReadingAt(1), 3600, _none);
        await store.AddReadingAsync(
            ReadingAt(1, source: ReadingSource.Push) with
            {
                Value = 9,
            },
            3600,
            _none
        );
        await store.AddReadingAsync(ReadingAt(2), 3600, _none);

        List<Reading> all = await AllAsync(store, pageSize: 1);

        Assert.Equal(3, all.Count);
        Assert.Equal(3, all.Select(reading => reading.Id).Distinct().Count());
    }

    [Fact]
    public async Task HistoryCanBeCutToATimeRange()
    {
        IReadingsStore store = Create();
        for (int minute = 1; minute <= 10; minute++)
        {
            await store.AddReadingAsync(ReadingAt(minute), 3600, _none);
        }

        ReadingPage page = await store.ListReadingsAsync(
            new ReadingsQuery(Vessels.Nasha, ReadingFixtures.SeriesId)
            {
                From = _now.AddMinutes(3),
                To = _now.AddMinutes(5),
            },
            _none
        );

        Assert.Equal([5, 4, 3], page.Items.Select(reading => reading.Value));
        Assert.Null(page.NextCursor);
    }

    [Fact]
    public async Task ADeleteLeavesNoneOfTheSeriesReadingsAndNoneOfAnothers()
    {
        IReadingsStore store = Create();
        await store.CreateSeriesAsync(Series(), _none);
        await store.CreateSeriesAsync(Series(Other), _none);
        for (int minute = 1; minute <= 250; minute++)
        {
            await store.AddReadingAsync(ReadingAt(minute), 3600, _none);
        }

        for (int minute = 1; minute <= 5; minute++)
        {
            await store.AddReadingAsync(ReadingAt(minute, Other), 3600, _none);
        }

        Result deleted = await store.DeleteSeriesAsync(
            Vessels.Nasha,
            ReadingFixtures.SeriesId,
            _none
        );

        Assert.True(deleted.IsSuccess);
        Assert.Empty(await AllAsync(store, pageSize: 100));
        Assert.Equal(5, (await AllAsync(store, Other)).Count);
        Assert.Null(
            await store.GetSeriesAsync(
                Vessels.Nasha,
                ReadingFixtures.SeriesId,
                _none
            )
        );
        Assert.NotNull(await store.GetSeriesAsync(Vessels.Nasha, Other, _none));
    }

    [Fact]
    public async Task ADeleteOfASeriesThatIsGoneIsNotFoundAndTouchesNothing()
    {
        IReadingsStore store = Create();
        await store.CreateSeriesAsync(Series(Other), _none);
        await store.AddReadingAsync(ReadingAt(1, Other), 3600, _none);

        Result deleted = await store.DeleteSeriesAsync(
            Vessels.Nasha,
            ReadingFixtures.SeriesId,
            _none
        );

        Assert.Equal(ErrorKind.NotFound, deleted.Error?.Kind);
        Assert.Single(await AllAsync(store, Other));
    }

    [Fact]
    public async Task AReadingExpiresByItsTimeToLiveAndTheSeriesDoesNot()
    {
        IReadingsStore store = Create();
        await store.CreateSeriesAsync(Series(), _none);
        await store.AddReadingAsync(ReadingAt(1), 3600, _none);

        Clock.Advance(TimeSpan.FromSeconds(3599));
        int before = (await AllAsync(store)).Count;
        Clock.Advance(TimeSpan.FromSeconds(1));
        int after = (await AllAsync(store)).Count;
        Clock.Advance(TimeSpan.FromDays(400));

        Assert.Equal(1, before);
        Assert.Equal(0, after);
        Assert.NotNull(
            await store.GetSeriesAsync(
                Vessels.Nasha,
                ReadingFixtures.SeriesId,
                _none
            )
        );
    }

    [Fact]
    public async Task AnExpiredReadingCanBeWrittenAgain()
    {
        IReadingsStore store = Create();
        await store.AddReadingAsync(ReadingAt(1), 60, _none);
        Clock.Advance(TimeSpan.FromSeconds(61));

        bool again = await store.AddReadingAsync(ReadingAt(1), 60, _none);

        Assert.True(again);
    }

    [Fact]
    public async Task ACorrectionReplacesTheValueOfAStoredReadingOnly()
    {
        IReadingsStore store = Create();
        Reading stored = ReadingAt(1);
        await store.AddReadingAsync(stored, 3600, _none);

        bool replaced = await store.ReplaceReadingValueAsync(
            Vessels.Nasha,
            stored.Id,
            7.5,
            _none
        );
        bool missing = await store.ReplaceReadingValueAsync(
            Vessels.Nasha,
            ReadingAt(2).Id,
            1,
            _none
        );

        Assert.True(replaced);
        Assert.False(missing);
        Assert.Equal([7.5], (await AllAsync(store)).Select(r => r.Value));
        // The expiry is the one it was written with.
        Clock.Advance(TimeSpan.FromSeconds(3600));
        Assert.Empty(await AllAsync(store));
    }

    [Fact]
    public async Task AnUpdateAppliesTheChangeAndAnUnchangedOneWritesNothing()
    {
        IReadingsStore store = Create();
        await store.CreateSeriesAsync(Series(), _none);

        Result<ReadingSeries> renamed = await store.UpdateSeriesAsync(
            Vessels.Nasha,
            ReadingFixtures.SeriesId,
            current => current with { Name = "Renamed" },
            _none
        );
        Result<ReadingSeries> same = await store.UpdateSeriesAsync(
            Vessels.Nasha,
            ReadingFixtures.SeriesId,
            current => current,
            _none
        );
        Result<ReadingSeries> refused = await store.UpdateSeriesAsync(
            Vessels.Nasha,
            ReadingFixtures.SeriesId,
            _ => Error.Validation("No."),
            _none
        );
        Result<ReadingSeries> missing = await store.UpdateSeriesAsync(
            Vessels.Nasha,
            "m-zzzzzzzz",
            current => current,
            _none
        );

        Assert.Equal("Renamed", renamed.Value.Name);
        Assert.Equal("Renamed", same.Value.Name);
        Assert.Equal(ErrorKind.Validation, refused.Error?.Kind);
        Assert.Equal(ErrorKind.NotFound, missing.Error?.Kind);
        Assert.Equal(
            "Renamed",
            (
                await store.GetSeriesAsync(
                    Vessels.Nasha,
                    ReadingFixtures.SeriesId,
                    _none
                )
            )!.Name
        );
    }

    [Fact]
    public async Task AnUpdateThatLosesARaceIsAppliedAgainOnTheNewestSeries()
    {
        IReadingsStore store = Create();
        await store.CreateSeriesAsync(Series(), _none);
        int runs = 0;

        Result<ReadingSeries> result = await store.UpdateSeriesAsync(
            Vessels.Nasha,
            ReadingFixtures.SeriesId,
            current =>
            {
                runs++;
                if (runs == 1)
                {
                    // Another writer lands between the read and the write.
                    store
                        .UpdateSeriesAsync(
                            Vessels.Nasha,
                            ReadingFixtures.SeriesId,
                            other => other with { Unit = "min" },
                            _none
                        )
                        .GetAwaiter()
                        .GetResult();
                }

                return current with
                {
                    Name = "Mine",
                };
            },
            _none
        );

        Assert.Equal(2, runs);
        Assert.Equal("Mine", result.Value.Name);
        Assert.Equal("min", result.Value.Unit);
    }

    [Fact]
    public async Task TheMetaStartsAtVersionOneAndAChangeIsKept()
    {
        IReadingsStore store = Create();

        ReadingsMeta start = await store.GetMetaAsync(Vessels.Nasha, _none);
        Result<ReadingsMeta> changed = await store.UpdateMetaAsync(
            Vessels.Nasha,
            meta =>
                meta with
                {
                    RecordedPathsVersion = 2,
                    Seen = [new SeenPath("a.b", _now)],
                },
            _none
        );

        Assert.Equal(1, start.RecordedPathsVersion);
        Assert.Empty(start.Seen);
        Assert.True(changed.IsSuccess);
        ReadingsMeta read = await store.GetMetaAsync(Vessels.Nasha, _none);
        Assert.Equal(2, read.RecordedPathsVersion);
        Assert.Equal([new SeenPath("a.b", _now)], read.Seen);
        Assert.Equal(
            1,
            (await store.GetMetaAsync(Vessels.Sim, _none)).RecordedPathsVersion
        );
    }

    private static Reading PointAt(
        int minutes,
        double avg,
        double? min = null,
        double? max = null,
        string seriesId = ReadingFixtures.SeriesId
    ) =>
        new(
            Vessels.Nasha,
            seriesId,
            avg,
            _now.AddMinutes(minutes),
            ReadingSource.Push,
            "a.b"
        )
        {
            IsPoint = true,
            Min = min,
            Max = max,
        };

    private static async Task<List<Reading>> PointsAsync(
        IReadingsStore store,
        string seriesId = ReadingFixtures.SeriesId,
        int pageSize = 7
    )
    {
        List<Reading> all = [];
        string? cursor = null;
        do
        {
            ReadingPage page = await store.ListReadingsAsync(
                new ReadingsQuery(Vessels.Nasha, seriesId)
                {
                    After = cursor,
                    Limit = pageSize,
                    Points = true,
                },
                _none
            );
            all.AddRange(page.Items);
            cursor = page.NextCursor;
        } while (cursor is not null);

        return all;
    }

    [Fact]
    public async Task AGaugeHourHoldsItsPointsAndARepeatWritesNothing()
    {
        IReadingsStore store = Create();

        bool first = await store.AddPointAsync(
            PointAt(-3, 4, 3, 5),
            3600,
            _none
        );
        bool repeat = await store.AddPointAsync(
            PointAt(-3, 4, 3, 5),
            3600,
            _none
        );
        bool changed = await store.AddPointAsync(
            PointAt(-3, 4.5, 3, 5),
            3600,
            _none
        );

        Assert.True(first);
        Assert.False(repeat);
        Assert.True(changed);
        Reading kept = Assert.Single(await PointsAsync(store));
        Assert.Equal((3, 4.5, 5), (kept.Min, kept.Value, kept.Max));
        Assert.Equal(
            ReadingIds.ForPoint(ReadingFixtures.SeriesId, kept.At),
            kept.Id
        );
    }

    [Fact]
    public async Task GaugePointsPageNewestFirstAcrossTheHourBoundaryWithoutGaps()
    {
        IReadingsStore store = Create();
        // The clock reads 12:00, so these run from 11:40 to 12:19.
        for (int minute = -20; minute < 20; minute++)
        {
            await store.AddPointAsync(
                PointAt(minute, minute + 100),
                3600,
                _none
            );
        }

        List<Reading> all = await PointsAsync(store, pageSize: 7);

        Assert.Equal(
            Enumerable.Range(-20, 40).Reverse().Select(minute => minute + 100d),
            all.Select(point => point.Value)
        );
        Assert.Equal(40, all.Select(point => point.Id).Distinct().Count());
    }

    [Fact]
    public async Task GaugePointsCanBeCutToATimeRange()
    {
        IReadingsStore store = Create();
        for (int minute = -90; minute <= 0; minute += 10)
        {
            await store.AddPointAsync(PointAt(minute, minute), 3600, _none);
        }

        ReadingPage page = await store.ListReadingsAsync(
            new ReadingsQuery(Vessels.Nasha, ReadingFixtures.SeriesId)
            {
                From = _now.AddMinutes(-60),
                To = _now.AddMinutes(-30),
                Points = true,
            },
            _none
        );

        Assert.Equal([-30, -40, -50, -60], page.Items.Select(p => p.Value));
    }

    [Fact]
    public async Task ACorrectionWidensTheMinuteAndTheHourExpiresWithItsPoints()
    {
        IReadingsStore store = Create();
        Reading point = PointAt(-5, 4, 3.5, 4.5);
        await store.AddPointAsync(point, 3600, _none);

        bool replaced = await store.ReplaceReadingValueAsync(
            Vessels.Nasha,
            point.Id,
            6,
            _none
        );
        bool missing = await store.ReplaceReadingValueAsync(
            Vessels.Nasha,
            PointAt(-9, 1).Id,
            6,
            _none
        );

        Assert.True(replaced);
        Assert.False(missing);
        Reading kept = Assert.Single(await PointsAsync(store));
        Assert.Equal((3.5, 6, 6), (kept.Min, kept.Value, kept.Max));
        Clock.Advance(TimeSpan.FromSeconds(3600));
        Assert.Empty(await PointsAsync(store));
    }

    [Theory]
    [InlineData(1, 1, 4.5)]
    [InlineData(4, 3.5, 4.5)]
    [InlineData(3.5, 3.5, 4.5)]
    [InlineData(6, 3.5, 6)]
    [InlineData(2, 2, 4.5)]
    public async Task ACorrectedPointStaysBetweenItsMinAndMax(
        double corrected,
        double min,
        double max
    )
    {
        IReadingsStore store = Create();
        Reading point = PointAt(-5, 4, 3.5, 4.5);
        await store.AddPointAsync(point, 3600, _none);

        await store.ReplaceReadingValueAsync(
            Vessels.Nasha,
            point.Id,
            corrected,
            _none
        );

        Reading kept = Assert.Single(await PointsAsync(store));
        Assert.Equal((min, corrected, max), (kept.Min, kept.Value, kept.Max));
    }

    [Fact]
    public async Task ADeleteLeavesNoHourDocumentsAndNoRunsOfTheSeries()
    {
        IReadingsStore store = Create();
        await store.CreateSeriesAsync(Series(), _none);
        await store.CreateSeriesAsync(Series(Other), _none);
        for (int minute = -130; minute < 0; minute++)
        {
            await store.AddPointAsync(PointAt(minute, minute), 3600, _none);
            await store.AddPointAsync(
                PointAt(minute, minute, seriesId: Other),
                3600,
                _none
            );
        }

        await store.AddReadingAsync(ReadingAt(1), 3600, _none);
        await store.DeleteSeriesAsync(
            Vessels.Nasha,
            ReadingFixtures.SeriesId,
            _none
        );

        Assert.Empty(await PointsAsync(store));
        Assert.Empty(await AllAsync(store));
        Assert.Equal(130, (await PointsAsync(store, Other, 500)).Count);
    }

    [Fact]
    public async Task AnotherVesselsDataIsNeverSeen()
    {
        IReadingsStore store = Create();
        await store.CreateSeriesAsync(Series(), _none);
        await store.AddReadingAsync(ReadingAt(1), 3600, _none);

        ReadingPage page = await store.ListReadingsAsync(
            new ReadingsQuery(Vessels.Sim, ReadingFixtures.SeriesId),
            _none
        );

        Assert.Empty(page.Items);
        Assert.Empty(await store.ListSeriesAsync(Vessels.Sim, _none));
    }
}

public sealed class InMemoryReadingsStoreFacts : ReadingsStoreContract
{
    protected override IReadingsStore Create() =>
        new InMemoryReadingsStore(Clock);
}

public sealed class SqliteReadingsStoreFacts
    : ReadingsStoreContract,
        IDisposable
{
    private readonly TempSqliteFile _file = new();

    protected override IReadingsStore Create() =>
        new DocumentReadingsStore(
            new SqliteReadingDocuments(_file.NewDatabase(), Clock)
        );

    [Fact]
    public async Task ExpiredRowsAreDeletedWhenTheTableIsFirstOpened()
    {
        IReadingsStore first = Create();
        await first.AddReadingAsync(
            ReadingFixtures.Series() is { } series
                ? new Reading(
                    Vessels.Nasha,
                    series.Id,
                    1,
                    ReadingFixtures.Now,
                    ReadingSource.Manual,
                    null
                )
                : throw new InvalidOperationException(),
            60,
            CancellationToken.None
        );
        Clock.Advance(TimeSpan.FromMinutes(5));

        // A new store on the same file is what a restart is.
        IReadingsStore restarted = Create();
        ReadingPage page = await restarted.ListReadingsAsync(
            new ReadingsQuery(Vessels.Nasha, ReadingFixtures.SeriesId),
            CancellationToken.None
        );

        Assert.Empty(page.Items);
        Assert.Equal(0, RowCount());
    }

    private int RowCount()
    {
        using Microsoft.Data.Sqlite.SqliteConnection connection = _file
            .NewDatabase()
            .OpenAsync(CancellationToken.None)
            .Result;
        using Microsoft.Data.Sqlite.SqliteCommand command =
            connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM reading_documents";
        return Convert.ToInt32(command.ExecuteScalar());
    }

    public void Dispose() => _file.Dispose();
}
