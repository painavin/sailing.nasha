/*
 * Module Name
 *
 *      ReadingsGaugeEventFacts.cs
 *
 * Reference
 *
 *      docs/architecture/readings/readings.md section 3
 *      docs/architecture/readings/readings.md section 6
 *
 * Abstract
 *
 *      Gauges and events: the writer's rules with the edge cases (a value on
 *      each limit, the minute and hour boundaries, a repeated or out-of-order
 *      point, an event exactly at its limits), the API for each kind, and the
 *      feed entry points for one-minute summaries and runs.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Readings;
using Xunit;

namespace NashaLib.Tests;

public sealed class ReadingsGaugeEventFacts
{
    private static readonly DateTimeOffset _now = ReadingFixtures.Now;

    private static CancellationToken None => CancellationToken.None;

    private static ReadingSeries Gauge(
        double? latest = null,
        DateTimeOffset? at = null
    ) =>
        ReadingFixtures.Series(latest, ReadingSource.Push, at) with
        {
            Kind = SeriesKind.Gauge,
        };

    private static ReadingSeries Event(
        double? latest = null,
        DateTimeOffset? at = null
    ) =>
        ReadingFixtures.Series(latest, ReadingSource.Push, at) with
        {
            Kind = SeriesKind.Event,
        };

    private static ReadingInput Point(
        double avg,
        DateTimeOffset at,
        double? min = null,
        double? max = null,
        ReadingSource source = ReadingSource.Push
    ) => new(avg, at, source, "a.b") { Min = min, Max = max };

    // ---- the writer: gauges

    [Theory]
    [InlineData(-99_999_999.99, true)]
    [InlineData(99_999_999.99, true)]
    [InlineData(100_000_000, false)]
    [InlineData(-100_000_000, false)]
    [InlineData(-4.5, true)]
    [InlineData(double.NaN, false)]
    public void AGaugeValueIsHeldToItsLimitsOnBothSides(
        double value,
        bool accepted
    )
    {
        Result<WriteDecision> decision = ReadingFixtures
            .Writer()
            .Decide(Gauge(), Point(value, _now));

        Assert.Equal(accepted, decision.IsSuccess);
    }

    [Fact]
    public void AManualGaugePointInTheLatestsMinuteMovesTheLatestToo()
    {
        ReadingsWriter writer = ReadingFixtures.Writer();
        ReadingSeries series = Gauge(3, _now.AddMinutes(-2));

        WriteDecision same = writer
            .Decide(
                series,
                Point(4, _now.AddMinutes(-2), source: ReadingSource.Manual)
            )
            .Value;
        WriteDecision older = writer
            .Decide(
                series,
                Point(4, _now.AddMinutes(-3), source: ReadingSource.Manual)
            )
            .Value;
        WriteDecision feed = writer
            .Decide(series, Point(4, _now.AddMinutes(-2)))
            .Value;

        Assert.True(same.WriteHistory);
        Assert.True(same.MoveLatest);
        Assert.True(older.WriteHistory);
        Assert.False(older.MoveLatest);
        Assert.False(feed.MoveLatest);
    }

    [Fact]
    public void AGaugePointKeepsMinAvgMaxAndAPlainValueIsAllThree()
    {
        ReadingsWriter writer = ReadingFixtures.Writer();

        Reading summary = writer
            .Decide(Gauge(), Point(3.5, _now.AddSeconds(-90), 3.1, 4.2))
            .Value.Reading;
        Reading plain = writer
            .Decide(Gauge(), Point(3.5, _now.AddSeconds(-90)))
            .Value.Reading;

        Assert.Equal(
            (3.1, 3.5, 4.2),
            (summary.Min, summary.Value, summary.Max)
        );
        Assert.Equal((3.5, 3.5, 3.5), (plain.Min, plain.Value, plain.Max));
        Assert.True(summary.IsPoint);
        Assert.Equal(_now.AddSeconds(-120), summary.At);
        Assert.Equal("reading:m-aaaaaaaa:g20261221T1158", summary.Id);
    }

    [Theory]
    [InlineData(4.0, 3.0, 5.0, true)]
    [InlineData(4.0, 4.0, 4.0, true)]
    [InlineData(4.0, 4.01, 5.0, false)]
    [InlineData(4.0, 3.0, 3.99, false)]
    public void TheMinimumMayNotBeAboveTheAverageNorTheMaximumBelowIt(
        double avg,
        double min,
        double max,
        bool accepted
    ) =>
        Assert.Equal(
            accepted,
            ReadingFixtures
                .Writer()
                .Decide(Gauge(), Point(avg, _now, min, max))
                .IsSuccess
        );

    [Fact]
    public void AGaugeMovesItsLatestOnTheMinuteAndAPointInTheSameMinuteIsDropped()
    {
        ReadingsWriter writer = ReadingFixtures.Writer();
        DateTimeOffset first = _now.AddHours(-2);
        ReadingSeries series = ReadingsWriter.Apply(
            Gauge(),
            writer.Decide(Gauge(), Point(3, first)).Value
        );

        WriteDecision sameMinute = writer
            .Decide(series, Point(3.1, first.AddSeconds(59)))
            .Value;
        WriteDecision nextMinute = writer
            .Decide(series, Point(3.2, first.AddSeconds(60)))
            .Value;

        Assert.True(sameMinute.IsNoOp);
        Assert.True(nextMinute.WriteHistory);
        Assert.True(nextMinute.MoveLatest);
    }

    [Fact]
    public void ALongerLatestIntervalKeepsEveryPointButMovesTheLatestLess()
    {
        ReadingsWriter writer = ReadingFixtures.Writer(
            options: new ReadingsOptions { LatestIntervalSeconds = 300 }
        );
        DateTimeOffset first = _now.AddHours(-2);
        ReadingSeries series = ReadingsWriter.Apply(
            Gauge(),
            writer.Decide(Gauge(), Point(3, first)).Value
        );

        WriteDecision inside = writer
            .Decide(series, Point(3.1, first.AddMinutes(4)))
            .Value;
        WriteDecision on = writer
            .Decide(series, Point(3.2, first.AddMinutes(5)))
            .Value;

        Assert.True(inside.WriteHistory);
        Assert.False(inside.MoveLatest);
        Assert.True(on.MoveLatest);
    }

    [Fact]
    public void AnOlderGaugePointIsKeptWithoutMovingTheLatestAndARepeatIsTheSamePoint()
    {
        ReadingsWriter writer = ReadingFixtures.Writer();
        ReadingSeries series = Gauge(5, _now.AddMinutes(-1));

        WriteDecision older = writer
            .Decide(series, Point(2, _now.AddHours(-3)))
            .Value;
        WriteDecision again = writer
            .Decide(series, Point(2, _now.AddHours(-3)))
            .Value;

        Assert.True(older.WriteHistory);
        Assert.False(older.MoveLatest);
        Assert.Equal(older.Reading.Id, again.Reading.Id);
    }

    [Fact]
    public void AManualGaugeReadingIsASingleValueWithNoLowerRule()
    {
        ReadingSeries series = Gauge(5, _now.AddHours(-1));

        WriteDecision decision = ReadingFixtures
            .Writer()
            .Decide(series, ReadingFixtures.Manual(-3))
            .Value;

        Assert.True(decision.WriteHistory);
        Assert.True(decision.MoveLatest);
        Assert.False(decision.LowerThanLatest);
    }

    // ---- the writer: events

    [Theory]
    [InlineData(0, true)]
    [InlineData(86_400, true)]
    [InlineData(86_400.01, false)]
    [InlineData(-0.01, false)]
    [InlineData(40, true)]
    public void AnEventLengthIsFromZeroToTwentyFourHours(
        double length,
        bool accepted
    )
    {
        Result<WriteDecision> decision = ReadingFixtures
            .Writer()
            .Decide(Event(), ReadingFixtures.Manual(length));

        Assert.Equal(accepted, decision.IsSuccess);
    }

    [Fact]
    public void AnEventStartFiveMinutesAheadIsAcceptedAndOneSecondMoreIsNot()
    {
        ReadingsWriter writer = ReadingFixtures.Writer();

        Assert.True(
            writer
                .Decide(Event(), ReadingFixtures.Manual(5, _now.AddMinutes(5)))
                .IsSuccess
        );
        Assert.True(
            writer
                .Decide(
                    Event(),
                    ReadingFixtures.Manual(5, _now.AddMinutes(5).AddSeconds(1))
                )
                .IsFailure
        );
    }

    [Fact]
    public void EveryRunIsKeptOnceByItsStartAndOnlyANewerOneMovesTheLatest()
    {
        ReadingsWriter writer = ReadingFixtures.Writer();
        ReadingSeries series = Event(40, _now.AddMinutes(-10));

        WriteDecision newer = writer
            .Decide(series, ReadingFixtures.Manual(12, _now.AddMinutes(-5)))
            .Value;
        WriteDecision older = writer
            .Decide(series, ReadingFixtures.Manual(12, _now.AddHours(-3)))
            .Value;
        WriteDecision same = writer
            .Decide(series, ReadingFixtures.Manual(12, _now.AddMinutes(-10)))
            .Value;

        Assert.True(newer.WriteHistory && newer.MoveLatest);
        Assert.True(older.WriteHistory && !older.MoveLatest);
        Assert.True(same.WriteHistory && !same.MoveLatest);
        Assert.Equal(40, ReadingsWriter.Apply(series, older).Latest!.Value);
        Assert.Equal(12, ReadingsWriter.Apply(series, newer).Latest!.Value);
    }

    [Fact]
    public void ACorrectionKeepsEachKindsOwnRange()
    {
        Assert.Equal(
            -2,
            ReadingsWriter
                .Correct(Gauge(5), -2, isOwner: true)
                .Value.Latest!.Value
        );
        Assert.True(ReadingsWriter.Correct(Event(5), 86_401, true).IsFailure);
        Assert.Equal(
            86_400,
            ReadingsWriter.Correct(Event(5), 86_400, true).Value.Latest!.Value
        );
        Assert.True(
            ReadingsWriter
                .Correct(ReadingFixtures.Series(5), -2, true)
                .IsFailure
        );
    }

    // ---- the API

    private static NashaPrincipal Who(LogbookCaller caller) =>
        ReadingsApiFixture.As(caller);

    private static async Task<ReadingsApiFixture> WithKindsAsync()
    {
        ReadingsApiFixture fixture = new();
        NashaPrincipal owner = Who(LogbookCaller.Owner);
        await fixture.SaveAsync(
            owner,
            "m-gaugeaaa",
            ReadingsApiFixture.Request(
                "Fridge",
                "C",
                SeriesAudience.Public
            ) with
            {
                Kind = SeriesKind.Gauge,
            }
        );
        return fixture;
    }

    [Fact]
    public async Task TheOwnerMakesGaugesAndEventsAndAKindNeverChanges()
    {
        ReadingsApiFixture fixture = new();
        NashaPrincipal owner = Who(LogbookCaller.Owner);

        Result<SeriesWriteResult> gauge = await fixture.SaveAsync(
            owner,
            "m-cccccccc",
            ReadingsApiFixture.Request("Fridge", "C") with
            {
                Kind = SeriesKind.Gauge,
            }
        );
        Result<SeriesWriteResult> run = await fixture.SaveAsync(
            owner,
            "m-dddddddd",
            ReadingsApiFixture.Request("Bilge", "s") with
            {
                Kind = SeriesKind.Event,
            }
        );
        Result<SeriesWriteResult> change = await fixture.SaveAsync(
            owner,
            "m-cccccccc",
            ReadingsApiFixture.Request("Fridge", "C") with
            {
                Kind = SeriesKind.Event,
            }
        );

        Assert.Equal(SeriesKind.Gauge, gauge.Value.Series.Kind);
        Assert.Equal(SeriesKind.Event, run.Value.Series.Kind);
        Assert.Contains("kind", change.Error!.FieldErrors!.Keys);
    }

    [Fact]
    public async Task AnEditorAddsAGaugeValueAndTheHistoryReturnsPointsWithMinAndMax()
    {
        ReadingsApiFixture fixture = await WithKindsAsync();
        NashaPrincipal editor = Who(LogbookCaller.Editor);
        for (int minute = 1; minute <= 3; minute++)
        {
            await fixture.AddAsync(
                editor,
                "m-gaugeaaa",
                minute,
                at: _now.AddMinutes(-minute)
            );
        }

        ReadingsReadResult result = (
            await fixture.GetAsync(editor, "m-gaugeaaa")
        ).Value;

        Assert.Equal(1, result.Body.Series.Single().Value);
        ReadingResponse[] points = [.. result.Body.History!.Items];
        Assert.Equal([1, 2, 3], points.Select(point => point.Value));
        Assert.All(points, point => Assert.Equal(point.Value, point.Min));
        Assert.All(points, point => Assert.Equal(point.Value, point.Max));
        Assert.Equal(
            ["reading.add", "reading.add", "reading.add"],
            fixture.Audit.Entries.Select(entry => entry.Action).Skip(1)
        );
    }

    [Fact]
    public async Task AGaugeHistoryPagesAcrossHourDocumentsNewestFirst()
    {
        ReadingsApiFixture fixture = await WithKindsAsync();
        NashaPrincipal editor = Who(LogbookCaller.Editor);
        // Seventy minutes of points, which spans two hour documents.
        for (int minute = 1; minute <= 70; minute++)
        {
            await fixture.Recorder.AddAsync(
                Vessels.Nasha,
                "m-gaugeaaa",
                ReadingFixtures.Manual(minute, _now.AddMinutes(-minute)),
                None
            );
        }

        string? cursor = null;
        System.Collections.Generic.List<double> seen = [];
        do
        {
            ReadingHistoryResponse page = (
                await fixture.GetAsync(
                    editor,
                    "m-gaugeaaa",
                    limit: "25",
                    cursor: cursor
                )
            )
                .Value
                .Body
                .History!;
            seen.AddRange(page.Items.Select(point => point.Value));
            cursor = page.NextCursor;
        } while (cursor is not null);

        Assert.Equal(
            Enumerable.Range(1, 70).Select(minute => (double)minute),
            seen
        );
    }

    [Fact]
    public async Task AnEventRunIsAddedByStartAndLengthAndTheTileCountsTheLast24Hours()
    {
        ReadingsApiFixture fixture = new();
        NashaPrincipal owner = Who(LogbookCaller.Owner);
        await fixture.SaveAsync(
            owner,
            "m-bilgebil",
            ReadingsApiFixture.Request(
                "Bilge pump",
                "s",
                SeriesAudience.Public
            ) with
            {
                Kind = SeriesKind.Event,
            }
        );
        NashaPrincipal editor = Who(LogbookCaller.Editor);
        await fixture.AddAsync(editor, "m-bilgebil", 40, at: _now.AddHours(-1));
        await fixture.AddAsync(
            editor,
            "m-bilgebil",
            25,
            at: _now.AddHours(-30)
        );
        await fixture.AddAsync(
            editor,
            "m-bilgebil",
            61,
            at: _now.AddMinutes(-5)
        );
        Result<SeriesResponse> negative = await fixture.AddAsync(
            editor,
            "m-bilgebil",
            -1
        );
        Result<SeriesResponse> tooLong = await fixture.AddAsync(
            editor,
            "m-bilgebil",
            86_401
        );

        ReadingsReadResult anonymous = (
            await fixture.GetAsync(NashaPrincipal.Anonymous)
        ).Value;

        SeriesResponse tile = anonymous.Body.Series.Single();
        Assert.Equal(61, tile.Value);
        Assert.Equal(_now.AddMinutes(-5), tile.At);
        Assert.Equal(2, tile.RunsLast24Hours);
        Assert.Equal(ErrorKind.Validation, negative.Error?.Kind);
        Assert.Equal(ErrorKind.Validation, tooLong.Error?.Kind);
    }

    [Fact]
    public async Task ACorrectionOnAGaugeIsKeptAndCounterTilesCarryNoRunCount()
    {
        ReadingsApiFixture fixture = await WithKindsAsync();
        await fixture.SeedAsync();
        NashaPrincipal editor = Who(LogbookCaller.Editor);
        await fixture.AddAsync(
            editor,
            "m-gaugeaaa",
            4,
            at: _now.AddMinutes(-2)
        );

        SeriesResponse corrected = (
            await fixture.CorrectAsync(editor, "m-gaugeaaa", -1.5)
        ).Value;
        ReadingsReadResult all = (await fixture.GetAsync(editor)).Value;

        Assert.Equal(-1.5, corrected.Value);
        Assert.Equal(
            -1.5,
            all.Body.Series.Single(series => series.Id == "m-gaugeaaa").Value
        );
        Assert.All(
            all.Body.Series.Where(series => series.Kind == SeriesKind.Counter),
            series => Assert.Null(series.RunsLast24Hours)
        );
    }

    [Theory]
    [InlineData(LogbookCaller.Anonymous, false)]
    [InlineData(LogbookCaller.Lookout, false)]
    [InlineData(LogbookCaller.Crew, false)]
    [InlineData(LogbookCaller.Editor, true)]
    [InlineData(LogbookCaller.Owner, true)]
    public async Task OnlyAnEditorOrTheOwnerAddsToAGaugeOrAnEvent(
        LogbookCaller caller,
        bool allowed
    )
    {
        ReadingsApiFixture fixture = await WithKindsAsync();

        Result<SeriesResponse> add = await fixture.AddAsync(
            Who(caller),
            "m-gaugeaaa",
            4
        );

        Assert.Equal(allowed, add.IsSuccess);
    }

    [Fact]
    public async Task ADeleteRemovesTheHourDocumentsAndTheRuns()
    {
        ReadingsApiFixture fixture = await WithKindsAsync();
        NashaPrincipal owner = Who(LogbookCaller.Owner);
        await fixture.SaveAsync(
            owner,
            "m-bilgebil",
            ReadingsApiFixture.Request("Bilge", "s") with
            {
                Kind = SeriesKind.Event,
            }
        );
        for (int minute = 1; minute <= 130; minute++)
        {
            await fixture.Recorder.AddAsync(
                Vessels.Nasha,
                "m-gaugeaaa",
                ReadingFixtures.Manual(minute, _now.AddMinutes(-minute)),
                None
            );
        }

        await fixture.AddAsync(owner, "m-bilgebil", 3, at: _now.AddHours(-1));
        Result removed = await fixture.DeleteAsync(owner, "m-gaugeaaa");

        Assert.True(removed.IsSuccess);
        Assert.Empty(
            (
                await fixture.Store.ListReadingsAsync(
                    new ReadingsQuery(Vessels.Nasha, "m-gaugeaaa"),
                    None
                )
            ).Items
        );
        Assert.Single(
            (
                await fixture.Store.ListReadingsAsync(
                    new ReadingsQuery(Vessels.Nasha, "m-bilgebil"),
                    None
                )
            ).Items
        );
    }

    // ---- the feed

    [Fact]
    public async Task AOneMinuteSummaryReachesAGaugeScaledAndARepeatWritesNothing()
    {
        ReadingsApiFixture fixture = new();
        await fixture.Store.CreateSeriesAsync(
            Gauge() with
            {
                Id = "m-gaugeaaa",
                Feed = new SeriesFeed(
                    "environment.inside.temperature",
                    1,
                    -273.15
                ),
            },
            None
        );
        FeedPoint point = new(
            "environment.inside.temperature",
            _now.AddMinutes(-3),
            276.65,
            277.15,
            278.15
        );

        FeedOutcome first = (
            await fixture.Feed.ApplyPointsAsync(Vessels.Nasha, [point], None)
        ).Value;
        FeedOutcome again = (
            await fixture.Feed.ApplyPointsAsync(Vessels.Nasha, [point], None)
        ).Value;

        ReadingPage history = await fixture.Store.ListReadingsAsync(
            new ReadingsQuery(Vessels.Nasha, "m-gaugeaaa") { Points = true },
            None
        );
        Reading stored = history.Items.Single();
        Assert.Equal(1, first.Written);
        Assert.Equal(0, again.Written);
        Assert.Equal(1, again.Thinned);
        Assert.Equal(
            (3.5, 4.0, 5.0),
            (
                Math.Round(stored.Min!.Value, 2),
                Math.Round(stored.Value, 2),
                Math.Round(stored.Max!.Value, 2)
            )
        );
    }

    [Fact]
    public async Task APlainSignalKValueForAGaugeIsOnePointAndForAnEventIsRejected()
    {
        ReadingsApiFixture fixture = new();
        await fixture.Store.CreateSeriesAsync(
            Gauge() with
            {
                Id = "m-gaugeaaa",
                Feed = new SeriesFeed("a.gauge", 1, 0),
            },
            None
        );
        await fixture.Store.CreateSeriesAsync(
            Event() with
            {
                Id = "m-bilgebil",
                Name = "Bilge",
                Feed = new SeriesFeed("a.event", 1, 0),
            },
            None
        );
        SignalKDelta Delta(string path) =>
            new([
                new SignalKUpdate(
                    _now.AddMinutes(-1),
                    [
                        new SignalKValue(
                            path,
                            JsonDocument.Parse("3.5").RootElement.Clone()
                        ),
                    ]
                ),
            ]);

        FeedOutcome outcome = (
            await fixture.Feed.ApplyAsync(
                Vessels.Nasha,
                [Delta("a.gauge"), Delta("a.event")],
                None
            )
        ).Value;

        Assert.Equal(1, outcome.Written);
        Assert.Equal(1, outcome.Rejected);
    }

    [Fact]
    public async Task ARunFromTheBoatIsKeptOnceByItsStart()
    {
        ReadingsApiFixture fixture = new();
        await fixture.Store.CreateSeriesAsync(
            Event() with
            {
                Id = "m-bilgebil",
                Feed = new SeriesFeed("bilge.pump", 1, 0),
            },
            None
        );
        FeedRun run = new("bilge.pump", _now.AddMinutes(-30), 41);

        FeedOutcome first = (
            await fixture.Feed.ApplyRunsAsync(Vessels.Nasha, [run], None)
        ).Value;
        FeedOutcome again = (
            await fixture.Feed.ApplyRunsAsync(Vessels.Nasha, [run], None)
        ).Value;
        FeedOutcome bad = (
            await fixture.Feed.ApplyRunsAsync(
                Vessels.Nasha,
                [run with { LengthSeconds = -1, Start = _now.AddMinutes(-2) }],
                None
            )
        ).Value;

        ReadingPage runs = await fixture.Store.ListReadingsAsync(
            new ReadingsQuery(Vessels.Nasha, "m-bilgebil"),
            None
        );
        Assert.Equal(1, first.Written);
        Assert.Equal(0, again.Rejected);
        Assert.Equal(1, bad.Rejected);
        Assert.Equal(41, runs.Items.Single().Value);
    }
}
