/*
 * Module Name
 *
 *      ReadingsFeedFacts.cs
 *
 * Reference
 *
 *      docs/architecture/readings/readings.md section 6
 *      docs/architecture/boat/boat-checkin.md section 1
 *
 * Abstract
 *
 *      The boat's way in: deltas whose path is a series' feed reach the one
 *      writer scaled to the unit, a repeated check-in writes nothing twice, an
 *      out-of-order replay lands in the history without moving the latest, a
 *      path in no series only has its name noted (at most 200), and a boat
 *      reading below the latest is stored and flagged in the audit log.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Readings;
using Xunit;

namespace NashaLib.Tests;

public sealed class ReadingsFeedFacts
{
    private const string Path = "propulsion.port.runTime";

    private static readonly DateTimeOffset _now = ReadingFixtures.Now;

    private static CancellationToken None => CancellationToken.None;

    private static SignalKDelta Delta(
        string path,
        string json,
        DateTimeOffset? at = null
    ) =>
        new([
            new SignalKUpdate(
                at,
                [
                    new SignalKValue(
                        path,
                        JsonDocument.Parse(json).RootElement.Clone()
                    ),
                ]
            ),
        ]);

    private static async Task<ReadingsApiFixture> FedAsync()
    {
        ReadingsApiFixture fixture = new();
        await fixture.Store.CreateSeriesAsync(
            ReadingFixtures.Series() with
            {
                Id = ReadingsApiFixture.Port,
                Feed = new SeriesFeed(Path, 1.0 / 3600, 0),
            },
            None
        );
        return fixture;
    }

    private static async Task<List<Reading>> HistoryAsync(
        ReadingsApiFixture fixture
    ) =>
        [
            .. (
                await fixture.Store.ListReadingsAsync(
                    new ReadingsQuery(Vessels.Nasha, ReadingsApiFixture.Port),
                    None
                )
            ).Items,
        ];

    private static async Task<ReadingSeries> SeriesAsync(
        ReadingsApiFixture fixture
    ) =>
        (
            await fixture.Store.GetSeriesAsync(
                Vessels.Nasha,
                ReadingsApiFixture.Port,
                None
            )
        )!;

    [Fact]
    public async Task AFeedValueIsScaledToTheUnitAndKeepsThePathAsItsKey()
    {
        ReadingsApiFixture fixture = await FedAsync();

        FeedOutcome outcome = (
            await fixture.Feed.ApplyAsync(
                Vessels.Nasha,
                [Delta(Path, "7200", _now.AddSeconds(-30))],
                None
            )
        ).Value;

        Assert.Equal(1, outcome.Written);
        LatestReading latest = (await SeriesAsync(fixture)).Latest!;
        Assert.Equal(2, latest.Value);
        Assert.Equal(ReadingSource.Push, latest.Source);
        Assert.Equal(Path, latest.Key);
        Assert.Equal(Path, (await HistoryAsync(fixture)).Single().Key);
    }

    [Fact]
    public async Task ARepeatedCheckInWritesNothingTwice()
    {
        ReadingsApiFixture fixture = await FedAsync();
        SignalKDelta[] batch = [Delta(Path, "7200", _now.AddSeconds(-30))];
        await fixture.Feed.ApplyAsync(Vessels.Nasha, batch, None);

        FeedOutcome again = (
            await fixture.Feed.ApplyAsync(Vessels.Nasha, batch, None)
        ).Value;

        Assert.Equal(0, again.Written);
        Assert.Equal(1, again.Thinned);
        Assert.Single(await HistoryAsync(fixture));
    }

    [Fact]
    public async Task AReplayedBufferOutOfOrderLandsInHistoryWithoutMovingTheLatest()
    {
        ReadingsApiFixture fixture = await FedAsync();
        await fixture.Feed.ApplyAsync(
            Vessels.Nasha,
            [Delta(Path, "36000", _now.AddMinutes(-1))],
            None
        );

        FeedOutcome replay = (
            await fixture.Feed.ApplyAsync(
                Vessels.Nasha,
                [
                    Delta(Path, "18000", _now.AddHours(-5)),
                    Delta(Path, "25200", _now.AddHours(-3)),
                ],
                None
            )
        ).Value;

        Assert.Equal(2, replay.Written);
        Assert.Equal(10, (await SeriesAsync(fixture)).Latest!.Value);
        Assert.Equal(3, (await HistoryAsync(fixture)).Count);
    }

    [Fact]
    public async Task AValueThatIsNotANumberOrIsAheadOfTheClockIsRejectedNotFatal()
    {
        ReadingsApiFixture fixture = await FedAsync();

        FeedOutcome outcome = (
            await fixture.Feed.ApplyAsync(
                Vessels.Nasha,
                [
                    Delta(Path, "\"fast\""),
                    Delta(Path, "null"),
                    Delta(Path, "3600", _now.AddMinutes(6)),
                    Delta(Path, "3600", _now.AddMinutes(5)),
                ],
                None
            )
        ).Value;

        Assert.Equal(3, outcome.Rejected);
        Assert.Equal(1, outcome.Written);
    }

    [Fact]
    public async Task AUpdateWithNoTimestampIsTakenAsNow()
    {
        ReadingsApiFixture fixture = await FedAsync();

        await fixture.Feed.ApplyAsync(
            Vessels.Nasha,
            [Delta(Path, "3600")],
            None
        );

        Assert.Equal(_now, (await SeriesAsync(fixture)).Latest!.At);
    }

    [Fact]
    public async Task ABoatReadingBelowTheLatestIsStoredAndFlaggedInTheAuditLog()
    {
        ReadingsApiFixture fixture = await FedAsync();
        await fixture.Feed.ApplyAsync(
            Vessels.Nasha,
            [Delta(Path, "36000", _now.AddHours(-3))],
            None
        );

        await fixture.Feed.ApplyAsync(
            Vessels.Nasha,
            [Delta(Path, "3600", _now.AddMinutes(-1))],
            None
        );

        Assert.Equal(1, (await SeriesAsync(fixture)).Latest!.Value);
        AuditEntry entry = fixture.Audit.Entries.Single();
        Assert.Equal("reading.boat.lower", entry.Action);
        Assert.Equal("boat", entry.Actor);
        Assert.Equal(ReadingsApiFixture.Port, entry.TargetId);
    }

    [Fact]
    public async Task APathInNoSeriesOnlyHasItsNameNoted()
    {
        ReadingsApiFixture fixture = await FedAsync();

        FeedOutcome outcome = (
            await fixture.Feed.ApplyAsync(
                Vessels.Nasha,
                [Delta("environment.wind.speedTrue", "5.5")],
                None
            )
        ).Value;

        ReadingsMeta meta = await fixture.Store.GetMetaAsync(
            Vessels.Nasha,
            None
        );
        Assert.Equal(0, outcome.Written);
        Assert.Equal(
            ["environment.wind.speedTrue"],
            meta.Seen.Select(seen => seen.Path)
        );
        Assert.Empty(await HistoryAsync(fixture));
        Assert.DoesNotContain(
            "5.5",
            System.Text.Json.JsonSerializer.Serialize(meta)
        );
    }

    [Fact]
    public async Task TheSeenListKeepsTwoHundredAndDropsTheOldest()
    {
        ReadingsApiFixture fixture = await FedAsync();
        for (int number = 0; number < ReadingLimits.MaxSeenPaths + 5; number++)
        {
            fixture.Clock.Advance(TimeSpan.FromSeconds(1));
            await fixture.Feed.ApplyAsync(
                Vessels.Nasha,
                [Delta($"misc.path{number:D3}", "1")],
                None
            );
        }

        ReadingsMeta meta = await fixture.Store.GetMetaAsync(
            Vessels.Nasha,
            None
        );

        Assert.Equal(ReadingLimits.MaxSeenPaths, meta.Seen.Count);
        Assert.DoesNotContain(meta.Seen, seen => seen.Path == "misc.path000");
        Assert.Contains(meta.Seen, seen => seen.Path == "misc.path204");
    }

    [Fact]
    public void ASeenPathIsRewrittenOnlyAfterAnHour()
    {
        ReadingsMeta start = ReadingsMeta.Empty(Vessels.Nasha);
        ReadingsMeta first = ReadingsFeed.WithSeen(start, ["a.b"], _now);

        ReadingsMeta soon = ReadingsFeed.WithSeen(
            first,
            ["a.b"],
            _now.AddMinutes(59)
        );
        ReadingsMeta later = ReadingsFeed.WithSeen(
            first,
            ["a.b"],
            _now.AddHours(1)
        );

        Assert.Same(first, soon);
        Assert.Equal(_now.AddHours(1), later.Seen.Single().At);
    }

    [Fact]
    public async Task TheRecordedPathsAreEverySeriesFeedAndTheVersion()
    {
        ReadingsApiFixture fixture = await FedAsync();
        await fixture.Store.CreateSeriesAsync(
            ReadingFixtures.Series() with
            {
                Id = "m-cccccccc",
                Name = "Other",
                Feed = new SeriesFeed("electrical.alternators.0.current", 1, 0),
            },
            None
        );
        await fixture.Store.CreateSeriesAsync(
            ReadingFixtures.Series() with
            {
                Id = "m-dddddddd",
                Name = "Typed",
            },
            None
        );
        await fixture.Feed.RaiseVersionAsync(Vessels.Nasha, None);

        RecordedPaths recorded = await fixture.Feed.GetRecordedPathsAsync(
            Vessels.Nasha,
            None
        );

        Assert.Equal(2, recorded.Version);
        Assert.Equal(
            ["electrical.alternators.0.current", Path],
            recorded.Paths
        );
    }

    [Fact]
    public async Task AnUnknownVesselIsRefusedAndASeriesGoneMidBatchIsRejected()
    {
        ReadingsApiFixture fixture = await FedAsync();

        Result<FeedOutcome> unknown = await fixture.Feed.ApplyAsync(
            "nosuch",
            [],
            None
        );
        await fixture.Store.DeleteSeriesAsync(
            Vessels.Nasha,
            ReadingsApiFixture.Port,
            None
        );
        FeedOutcome gone = (
            await fixture.Feed.ApplyAsync(
                Vessels.Nasha,
                [Delta(Path, "1")],
                None
            )
        ).Value;

        Assert.Equal(ErrorKind.NotFound, unknown.Error?.Kind);
        Assert.Equal(0, gone.Written);
    }
}
