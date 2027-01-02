/*
 * Module Name
 *
 *      StayKindFacts.cs
 *
 * Abstract
 *
 *      The kind and the eye of a Stay: the detector is the one
 *      place the guess is made, the kind and the flag live on the stored Stay,
 *      an Owner's choice survives an upsert and a reprocess by id and by overlap,
 *      a malformed stored kind fails the read, and only the Owner can set it.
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
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Logbook;
using NashaLib.Settings;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public sealed class StayKindDetectorFacts
{
    private static readonly DateTimeOffset _t0 = new(
        2026,
        1,
        1,
        12,
        0,
        0,
        TimeSpan.Zero
    );

    // A Stay from noon on day 0 to noon the given number of days later: that
    // many local midnights in UTC.
    private static Segment StayOf(int nights, bool open = false) =>
        SegmentStoreContract.Make(0, SegmentKind.Stay) with
        {
            Start = _t0,
            End = _t0.AddDays(nights),
            Open = open,
        };

    [Fact]
    public void AShortStayIsAMarinaByDefault()
    {
        Assert.Equal(
            (StayKind.Marina, ValueSource.Default),
            StayKindDetector.Guess(
                StayOf(3),
                new SegmentOptions(),
                TimeZoneInfo.Utc
            )
        );
    }

    [Theory]
    [InlineData(59, false)]
    [InlineData(60, true)]
    [InlineData(61, true)]
    public void AStayIsLaidUpAtTheThresholdNightsAndNotBelow(
        int nights,
        bool laidUp
    )
    {
        (StayKind kind, ValueSource source) = StayKindDetector.Guess(
            StayOf(nights),
            new SegmentOptions(),
            TimeZoneInfo.Utc
        );

        Assert.Equal(
            laidUp
                ? (StayKind.LaidUp, ValueSource.Detected)
                : (StayKind.Marina, ValueSource.Default),
            (kind, source)
        );
    }

    [Fact]
    public void TheThresholdComesFromTheOptions()
    {
        Assert.Equal(
            StayKind.LaidUp,
            StayKindDetector
                .Guess(
                    StayOf(5),
                    new SegmentOptions { LaidUpNights = 5 },
                    TimeZoneInfo.Utc
                )
                .Kind
        );
        Assert.Equal(
            StayKind.Marina,
            StayKindDetector
                .Guess(
                    StayOf(5),
                    new SegmentOptions { LaidUpNights = 6 },
                    TimeZoneInfo.Utc
                )
                .Kind
        );
        Assert.Equal(
            StayKind.Marina,
            StayKindDetector
                .Guess(
                    StayOf(100),
                    new SegmentOptions { LaidUpNights = 3_650 },
                    TimeZoneInfo.Utc
                )
                .Kind
        );
    }

    [Fact]
    public void AnOpenStayIsJudgedOnItsSpanSoFar()
    {
        Assert.Equal(
            StayKind.Marina,
            StayKindDetector
                .Guess(
                    StayOf(59, open: true),
                    new SegmentOptions(),
                    TimeZoneInfo.Utc
                )
                .Kind
        );
        Assert.Equal(
            StayKind.LaidUp,
            StayKindDetector
                .Guess(
                    StayOf(60, open: true),
                    new SegmentOptions(),
                    TimeZoneInfo.Utc
                )
                .Kind
        );
    }

    [Fact]
    public void NightsAreCountedInTheStaysOwnZone()
    {
        // Noon UTC to noon UTC 60 days later is 60 midnights in UTC; in a zone
        // a day ahead the same span still has 60 (a whole number of days).
        Assert.Equal(
            StayKind.LaidUp,
            StayKindDetector
                .Guess(
                    StayOf(60),
                    new SegmentOptions(),
                    TimeZoneInfo.FindSystemTimeZoneById("Pacific/Auckland")
                )
                .Kind
        );
        // A span ending just before the 60th midnight does not reach it.
        Segment shortOfIt = StayOf(60) with
        {
            End = _t0.AddDays(59).AddHours(11),
        };
        Assert.Equal(
            StayKind.Marina,
            StayKindDetector
                .Guess(shortOfIt, new SegmentOptions(), TimeZoneInfo.Utc)
                .Kind
        );
    }

    [Fact]
    public void OnlyTheDetectorsLaidUpHidesByDefault()
    {
        Assert.True(
            StayKindDetector.HidesByDefault(
                StayKind.LaidUp,
                ValueSource.Detected
            )
        );
        Assert.False(
            StayKindDetector.HidesByDefault(StayKind.LaidUp, ValueSource.Owner)
        );
        Assert.False(
            StayKindDetector.HidesByDefault(
                StayKind.Marina,
                ValueSource.Detected
            )
        );
        Assert.False(StayKindDetector.HidesByDefault(null, null));
    }

    [Fact]
    public void TheSplitterWritesTheGuessOnEveryNewStayAndNothingOnALeg()
    {
        SyntheticTrack track = new SyntheticTrack()
            .Start()
            .Stay(840)
            .Sail(120)
            .Stay(1320);

        LegStaySplit split = new LegStaySplitter(FakeZones.Always("UTC")).Split(
            Vessels.Nasha,
            track.GpsFixes,
            new SplitRules(new SegmentOptions(), "UTC")
        );

        Assert.Equal(2, split.Stays);
        Assert.All(
            split.Segments.Where(segment => segment.Kind == SegmentKind.Stay),
            stay =>
                Assert.Equal(
                    StayKindDetector.Guess(
                        stay,
                        new SegmentOptions(),
                        TimeZoneInfo.Utc
                    ),
                    (stay.StayKind!.Value, stay.StayKindSource!.Value)
                )
        );
        Assert.All(
            split.Segments.Where(segment => segment.Kind == SegmentKind.Leg),
            leg => Assert.Null(leg.StayKind)
        );
    }

    [Fact]
    public void TheGuessIsMadeInTheDetectorAndNowhereElse()
    {
        string root = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(root, "Libs")))
        {
            root = Path.GetDirectoryName(root)
                ?? throw new InvalidOperationException(
                    "The repository root was not found."
                );
        }

        List<string> files =
        [
            .. Directory
                .EnumerateFiles(
                    Path.Combine(root, "Libs"),
                    "*.cs",
                    SearchOption.AllDirectories
                )
                .Where(file =>
                    !file.Contains(
                        $"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}",
                        StringComparison.Ordinal
                    )
                ),
        ];

        // The splitter asks the detector; the store's tolerant read (a Stay
        // with no kind) is the only other place a default is named.
        Assert.DoesNotContain(
            "StayKind.Marina",
            File.ReadAllText(
                files.Single(file =>
                    file.EndsWith(
                        "LegStaySplitter.cs",
                        StringComparison.Ordinal
                    )
                )
            ),
            StringComparison.Ordinal
        );
        Assert.Contains(
            "StayKindDetector.Guess",
            File.ReadAllText(
                files.Single(file =>
                    file.EndsWith(
                        "LegStaySplitter.cs",
                        StringComparison.Ordinal
                    )
                )
            ),
            StringComparison.Ordinal
        );
        List<string?> namingMarina = files
            .Where(file =>
                File.ReadAllText(file)
                    .Contains("StayKind.Marina", StringComparison.Ordinal)
            )
            .Select(Path.GetFileName)
            .ToList();
        Assert.Equal(
            new List<string?>
            {
                "ISegmentStore.cs",
                "StayKindDetector.cs",
                "SegmentsApi.cs",
                "PublicPassageSource.cs",
                "LifetimeStatsCalculator.cs",
            }
                .Order(StringComparer.Ordinal)
                .ToList(),
            namingMarina.Order(StringComparer.Ordinal).ToList()
        );
    }
}

public sealed class StayKindStoredFacts
{
    private static CancellationToken None => CancellationToken.None;

    private readonly FakeLogbookDocuments _documents = new();

    private CosmosSegmentStore Store => new(_documents);

    private async Task<(Segment Stay, JsonObject Body, string ETag)> SeedAsync()
    {
        Segment stay = SegmentStoreContract.Make(0, SegmentKind.Stay);
        await Store.UpsertAsync(Vessels.Nasha, [stay], None);
        StoredDocument document = (
            await _documents.ReadAsync(Vessels.Nasha, stay.Id, None)
        )!;
        return (stay, (JsonObject)document.Body.DeepClone(), document.ETag);
    }

    private async Task WriteAsync(Segment stay, JsonObject body, string etag) =>
        await _documents.ReplaceAsync(Vessels.Nasha, body, etag, None);

    [Fact]
    public async Task AnOldStoredStayWithNeitherFieldReadsAsMarinaDefaultAndIsNotRewrittenByAnUnchangedUpsert()
    {
        (Segment stay, JsonObject body, string etag) = await SeedAsync();
        body.Remove("stayKind");
        body.Remove("stayKindSource");
        await WriteAsync(stay, body, etag);

        Segment read = Assert.Single(
            (
                await Store.ListAsync(Vessels.Nasha, new SegmentRange(), None)
            ).Value
        );
        Result<SegmentWriteCounts> again = await Store.UpsertAsync(
            Vessels.Nasha,
            [stay],
            None
        );

        Assert.Equal(
            (StayKind.Marina, ValueSource.Default),
            (read.StayKind!.Value, read.StayKindSource!.Value)
        );
        Assert.Equal(new SegmentWriteCounts(0, 0, 1), again.Value);
    }

    [Theory]
    [InlineData("stayKind", "Dock")]
    [InlineData("stayKind", 7)]
    [InlineData("stayKind", "")]
    [InlineData("stayKindSource", "Robot")]
    [InlineData("stayKindSource", 9)]
    public async Task AStoredKindOrSourceThatIsNoneOfTheAllowedValuesFailsTheRead(
        string field,
        object value
    )
    {
        (Segment stay, JsonObject body, string etag) = await SeedAsync();
        body[field] = JsonValue.Create(value);
        await WriteAsync(stay, body, etag);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Store.ListAsync(Vessels.Nasha, new SegmentRange(), None)
        );
    }

    [Theory]
    [InlineData("stayKind")]
    [InlineData("stayKindSource")]
    public async Task AStayWithOnlyOneOfTheTwoFieldsFailsTheRead(string kept)
    {
        (Segment stay, JsonObject body, string etag) = await SeedAsync();
        body.Remove(kept == "stayKind" ? "stayKindSource" : "stayKind");
        await WriteAsync(stay, body, etag);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Store.ListAsync(Vessels.Nasha, new SegmentRange(), None)
        );
    }

    [Fact]
    public async Task AReprocessReadsTheKindTolerantlyAndCountsAnUnreadableOneAsLostSoItAsksFirst()
    {
        (Segment stay, JsonObject body, string etag) = await SeedAsync();
        body["stayKind"] = "Dock";
        await WriteAsync(stay, body, etag);
        InMemoryGpsFixStore gpsFixes = new();
        await gpsFixes.WriteAsync(
            new SyntheticTrack()
                .Start()
                .Stay(840)
                .Sail(120)
                .Stay(1320)
                .GpsFixes,
            None
        );
        PassageLogProcessor processor = new(
            gpsFixes,
            Store,
            new LegStaySplitter(FakeZones.Always("UTC")),
            NoPositionCountries.Instance,
            new InMemoryAuditLog(),
            TestRules.Source(null, "UTC"),
            new SettingsReader(
                new InMemorySettingsStore(),
                TimeProvider.System
            ),
            TimeProvider.System
        );

        SegmentsRun dry = (
            await processor.RunAsync(
                new SegmentRunRequest(Vessels.Nasha) { Reprocess = true },
                None
            )
        ).Value;
        Result<SegmentsRun> refused = await processor.RunAsync(
            new SegmentRunRequest(Vessels.Nasha)
            {
                Reprocess = true,
                Apply = true,
            },
            None
        );

        Assert.Equal(1, dry.StayKindsLost);
        Assert.Equal(ErrorKind.Validation, refused.Error!.Kind);
        Assert.Contains(
            "1 stay kind you set would be lost",
            refused.Error.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AStoredStayWithSpeedsStillReadsThemAndOneWithNullsReadsNull()
    {
        (Segment stay, JsonObject body, string etag) = await SeedAsync();
        body["maxSogMps"] = 3.5;
        body["avgSogMps"] = 1.25;
        await WriteAsync(stay, body, etag);
        Segment numbers = Assert.Single(
            (
                await Store.ListAsync(Vessels.Nasha, new SegmentRange(), None)
            ).Value
        );

        StoredDocument current = (
            await _documents.ReadAsync(Vessels.Nasha, stay.Id, None)
        )!;
        JsonObject nulls = (JsonObject)current.Body.DeepClone();
        nulls["maxSogMps"] = null;
        nulls["avgSogMps"] = null;
        await WriteAsync(stay, nulls, current.ETag);
        Segment none = Assert.Single(
            (
                await Store.ListAsync(Vessels.Nasha, new SegmentRange(), None)
            ).Value
        );

        Assert.Equal((1.25, 3.5), (numbers.AvgSogMps, numbers.MaxSogMps));
        Assert.Equal((null, null), (none.AvgSogMps, none.MaxSogMps));
    }

    [Fact]
    public async Task TheVisibilityListCarriesTheKindAndItsSourceOfEveryStay()
    {
        (Segment stay, _, _) = await SeedAsync();
        await Store.SetStayKindAsync(
            Vessels.Nasha,
            stay.Id,
            StayKind.Mooring,
            None
        );

        StoredLegVisibility listed = Assert.Single(
            (await Store.ListVisibilityAsync(Vessels.Nasha, None)).Value
        );

        Assert.Equal(
            (StayKind.Mooring, ValueSource.Owner, false),
            (
                listed.StayKind!.Value,
                listed.StayKindSource!.Value,
                listed.StayKindUnreadable
            )
        );
    }
}

public sealed class StayKindReprocessFacts
{
    private static CancellationToken None => CancellationToken.None;

    private readonly InMemoryGpsFixStore _gpsFixes = new();

    private readonly LayoutSplitter _splitter = new();

    // Answers a layout chosen by the test, hours after the start of the made-up
    // track.
    private sealed class LayoutSplitter : ILegStaySplitter
    {
        public List<(int Start, int Hours)> Stays { get; set; } = [];

        public List<(int Start, int Hours)> Legs { get; set; } = [];

        public LegStaySplit Split(SplitRequest request)
        {
            SplitRules rules = request.Rules;
            List<Segment> segments =
            [
                .. Stays.Select(stay =>
                    SegmentStoreContract.Make(
                        stay.Start,
                        SegmentKind.Stay,
                        hours: stay.Hours
                    )
                ),
            ];
            segments.AddRange(
                Legs.Select(leg =>
                    SegmentStoreContract.Make(
                        leg.Start,
                        SegmentKind.Leg,
                        hours: leg.Hours
                    )
                )
            );
            return new LegStaySplit(
                segments,
                request.GpsFixes.Count,
                0,
                0,
                0,
                request.GpsFixes.Count,
                0,
                0,
                0
            );
        }
    }

    private async Task<(
        ISegmentStore Store,
        PassageLogProcessor Processor
    )> StartAsync(bool cosmos)
    {
        ISegmentStore store = cosmos
            ? new CosmosSegmentStore(new FakeLogbookDocuments())
            : new InMemorySegmentStore();
        await _gpsFixes.WriteAsync(
            [
                new GpsFix(
                    Vessels.Nasha,
                    "sample",
                    GpsFixSourceKind.Import,
                    "g1",
                    SyntheticTrack.Origin,
                    10,
                    20,
                    true
                ),
                // A later GPS fix, so the range covers the made-up segments.
                new GpsFix(
                    Vessels.Nasha,
                    "sample",
                    GpsFixSourceKind.Import,
                    "g2",
                    SyntheticTrack.Origin.AddHours(500),
                    10,
                    20,
                    true
                ),
            ],
            None
        );
        return (
            store,
            new PassageLogProcessor(
                _gpsFixes,
                store,
                _splitter,
                NoPositionCountries.Instance,
                new InMemoryAuditLog(),
                TestRules.Source(null, "UTC"),
                new SettingsReader(
                    new InMemorySettingsStore(),
                    TimeProvider.System
                ),
                TimeProvider.System
            )
        );
    }

    private static SegmentRunRequest Run(bool reprocess, bool confirm = true) =>
        new(Vessels.Nasha)
        {
            Apply = true,
            Reprocess = reprocess,
            ConfirmHiddenLoss = confirm,
        };

    private static async Task<List<Segment>> StaysAsync(ISegmentStore store) =>
        [
            .. (await store.ListAsync(Vessels.Nasha, new SegmentRange(), None))
                .Value.Where(segment => segment.Kind == SegmentKind.Stay)
                .OrderBy(segment => segment.Start),
        ];

    public static TheoryData<bool, bool> Modes() =>
        new() { { true, false }, { true, true } };

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task AnOwnersKindSurvivesARunAndAReprocessByIdAndADefaultKindIsGuessedAgain(
        bool reprocess,
        bool cosmos
    )
    {
        (ISegmentStore store, PassageLogProcessor processor) = await StartAsync(
            cosmos
        );
        _splitter.Stays = [(0, 30), (40, 30)];
        await processor.RunAsync(Run(false), None);
        List<Segment> first = await StaysAsync(store);
        await store.SetStayKindAsync(
            Vessels.Nasha,
            first[0].Id,
            StayKind.Anchor,
            None
        );
        // A detected kind (a future detector's guess) is not the Owner's: the
        // next run replaces it with the current guess.
        await store.UpsertAsync(
            Vessels.Nasha,
            [
                first[1] with
                {
                    StayKind = StayKind.Mooring,
                    StayKindSource = ValueSource.Detected,
                    DistanceM = 1,
                },
            ],
            None
        );

        SegmentsRun run = (
            await processor.RunAsync(Run(reprocess), None)
        ).Value;

        List<Segment> after = await StaysAsync(store);
        Assert.Equal(
            (StayKind.Anchor, ValueSource.Owner),
            (after[0].StayKind!.Value, after[0].StayKindSource!.Value)
        );
        Assert.Equal(
            (StayKind.Marina, ValueSource.Default),
            (after[1].StayKind!.Value, after[1].StayKindSource!.Value)
        );
        Assert.Equal((1, 0), (run.StayKindsKept, run.StayKindsLost));
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task AStaysOwnEyeSurvivesByIdAndAHiddenLegNeverHidesTheStaysAtItsEnds(
        bool reprocess,
        bool cosmos
    )
    {
        (ISegmentStore store, PassageLogProcessor processor) = await StartAsync(
            cosmos
        );
        _splitter.Stays = [(0, 30), (60, 30)];
        _splitter.Legs = [(30, 30)];
        await processor.RunAsync(Run(false), None);
        List<Segment> stays = await StaysAsync(store);
        Segment leg = (
            await store.ListAsync(Vessels.Nasha, new SegmentRange(), None)
        ).Value.Single(segment => segment.Kind == SegmentKind.Leg);
        await store.SetPublicVisibleAsync(
            Vessels.Nasha,
            stays[0].Id,
            false,
            None
        );
        await store.SetPublicVisibleAsync(Vessels.Nasha, leg.Id, false, None);

        SegmentsRun run = (
            await processor.RunAsync(Run(reprocess), None)
        ).Value;

        List<Segment> after = await StaysAsync(store);
        Assert.False(after[0].PublicVisible);
        Assert.True(after[1].PublicVisible);
        Assert.Equal(
            (1, 0, 0),
            (run.HiddenStaysKept, run.HiddenStaysLost, run.HiddenStaysByOverlap)
        );
        Assert.Equal((1, 0), (run.HiddenKept, run.HiddenLost));
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task AStayOverlappingAHiddenOrOwnerKindStayTakesItsChoiceAndAHiddenLegNeverReachesAStay(
        bool reprocess,
        bool cosmos
    )
    {
        (ISegmentStore store, PassageLogProcessor processor) = await StartAsync(
            cosmos
        );
        _splitter.Stays = [(0, 30)];
        _splitter.Legs = [(30, 10)];
        await processor.RunAsync(Run(false), None);
        Segment stay = (await StaysAsync(store))[0];
        await store.SetPublicVisibleAsync(Vessels.Nasha, stay.Id, false, None);
        await store.SetStayKindAsync(
            Vessels.Nasha,
            stay.Id,
            StayKind.Mooring,
            None
        );

        // The Stay starts later and ends later: a new id over the same time.
        _splitter.Stays = [(5, 30)];
        SegmentsRun run = (
            await processor.RunAsync(Run(reprocess), None)
        ).Value;

        Segment moved = Assert.Single(await StaysAsync(store), segment =>
            segment.Start == SyntheticTrack.Origin.AddHours(5)
        );
        Assert.False(moved.PublicVisible);
        Assert.Equal(
            (StayKind.Mooring, ValueSource.Owner),
            (moved.StayKind!.Value, moved.StayKindSource!.Value)
        );
        Assert.Equal(
            (1, 1),
            (run.HiddenStaysByOverlap, run.StayKindsByOverlap)
        );
        Assert.Equal((1, 1), (run.HiddenStaysLost, run.StayKindsLost));
    }

    [Fact]
    public async Task WhenTwoOwnerKindStaysOverlapTheOneWithTheLargerOverlapWins()
    {
        (ISegmentStore store, PassageLogProcessor processor) = await StartAsync(
            false
        );
        _splitter.Stays = [(0, 10), (20, 30)];
        await processor.RunAsync(Run(false), None);
        List<Segment> stays = await StaysAsync(store);
        await store.SetStayKindAsync(
            Vessels.Nasha,
            stays[0].Id,
            StayKind.Anchor,
            None
        );
        await store.SetStayKindAsync(
            Vessels.Nasha,
            stays[1].Id,
            StayKind.Mooring,
            None
        );

        _splitter.Stays = [(5, 30)];
        await processor.RunAsync(Run(true), None);

        Segment merged = Assert.Single(await StaysAsync(store));
        Assert.Equal(
            (StayKind.Mooring, ValueSource.Owner),
            (merged.StayKind!.Value, merged.StayKindSource!.Value)
        );
    }

    [Fact]
    public async Task AnUnmatchedOwnerKindOrHiddenStayWarnsWithTheCountAndAnApplyNeedsConfirmation()
    {
        (ISegmentStore store, PassageLogProcessor processor) = await StartAsync(
            false
        );
        _splitter.Stays = [(0, 10), (100, 10), (200, 10)];
        await processor.RunAsync(Run(false), None);
        List<Segment> stays = await StaysAsync(store);
        await store.SetStayKindAsync(
            Vessels.Nasha,
            stays[0].Id,
            StayKind.Anchor,
            None
        );
        await store.SetStayKindAsync(
            Vessels.Nasha,
            stays[1].Id,
            StayKind.Mooring,
            None
        );
        await store.SetPublicVisibleAsync(
            Vessels.Nasha,
            stays[2].Id,
            false,
            None
        );

        // None of the three starts at the same time any more, and none overlaps
        // another.
        _splitter.Stays = [(300, 10)];
        SegmentsRun dry = (
            await processor.RunAsync(
                new SegmentRunRequest(Vessels.Nasha) { Reprocess = true },
                None
            )
        ).Value;
        Result<SegmentsRun> refused = await processor.RunAsync(
            Run(true, confirm: false),
            None
        );
        Result<SegmentsRun> confirmed = await processor.RunAsync(
            Run(true),
            None
        );

        Assert.Equal(new OwnerChoiceLoss(0, 1, 2), dry.Loss);
        Assert.Equal(ErrorKind.Validation, refused.Error!.Kind);
        Assert.Equal(
            PassageLogProcessor.LossMessage(new OwnerChoiceLoss(0, 1, 2)),
            refused.Error.Message
        );
        Assert.Contains(
            "1 hidden stay and 2 stay kinds you set would be lost",
            refused.Error.Message,
            StringComparison.Ordinal
        );
        Assert.True(confirmed.IsSuccess);
        Assert.Equal(
            (StayKind.Marina, ValueSource.Default),
            (
                Assert.Single(await StaysAsync(store)).StayKind!.Value,
                Assert.Single(await StaysAsync(store)).StayKindSource!.Value
            )
        );
    }

    [Fact]
    public void TheLegOnlyMessageIsTheOldOneWordForWord()
    {
        Assert.Equal(
            PassageLogProcessor.HiddenLossMessage(2),
            PassageLogProcessor.LossMessage(new OwnerChoiceLoss(2, 0, 0))
        );
    }
}

public sealed class StayKindApiFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static readonly DateTimeOffset _now = SyntheticTrack.Origin.AddDays(
        2
    );

    private readonly InMemorySegmentStore _segments = new();

    private readonly InMemoryAuditLog _audit = new();

    private readonly RecordingCache _cache = new();

    private readonly RecordingRequests _requests = new();

    private StayKindApi Api =>
        new(
            _segments,
            _cache,
            _requests,
            _audit,
            new RunLock(
                new InMemoryProcessRunStore(),
                new InMemoryAuditLog(),
                TimeProvider.System
            ),
            new RoleGuard(),
            new FixedTimeProvider(_now)
        );

    private sealed class RecordingCache : IPublicAnswerCache
    {
        public int Count { get; private set; }

        public void Clear() => Count++;
    }

    private sealed class RecordingRequests : IProcessRequests
    {
        public int Count { get; private set; }

        public bool FailNext { get; set; }

        public Task RequestAsync(
            string vesselId,
            int lateGpsFixes,
            CancellationToken cancellationToken
        ) =>
            throw new InvalidOperationException(
                "A kind change is not batched."
            );

        public Task RequestPressAsync(
            string vesselId,
            ProcessPress press,
            CancellationToken cancellationToken
        )
        {
            Assert.False(press.Reprocess, "A kind change does not reprocess.");
            if (FailNext)
            {
                FailNext = false;
                throw new InvalidOperationException("the queue is down");
            }

            Count++;
            return Task.CompletedTask;
        }
    }

    private async Task<(Segment Leg, Segment Stay)> SeedAsync()
    {
        Segment leg = SegmentStoreContract.Make(5);
        Segment stay = SegmentStoreContract.Make(0, SegmentKind.Stay);
        await _segments.UpsertAsync(Vessels.Nasha, [stay, leg], None);
        return (leg, stay);
    }

    [Theory]
    [InlineData(LogbookCaller.Anonymous)]
    [InlineData(LogbookCaller.Guest)]
    [InlineData(LogbookCaller.Lookout)]
    [InlineData(LogbookCaller.Crew)]
    [InlineData(LogbookCaller.Editor)]
    public async Task OnlyTheOwnerCanSetTheKindAndTheRoleIsCheckedBeforeTheBodyIsLooked(
        LogbookCaller caller
    )
    {
        (_, Segment stay) = await SeedAsync();

        Result<StayKindResponse> result = await Api.SetAsync(
            LogbookApiFixture.As(caller),
            stay.Id,
            null,
            None
        );
        Result<StayKindResponse> withBody = await Api.SetAsync(
            LogbookApiFixture.As(caller),
            stay.Id,
            new StayKindRequest(StayKind.Anchor),
            None
        );

        Assert.Equal(ErrorKind.Forbidden, result.Error!.Kind);
        Assert.Equal(ErrorKind.Forbidden, withBody.Error!.Kind);
        Assert.Equal(
            StayKind.Marina,
            Assert
                .Single(
                    (
                        await _segments.ListAsync(
                            Vessels.Nasha,
                            new SegmentRange(),
                            None
                        )
                    ).Value,
                    segment => segment.Kind == SegmentKind.Stay
                )
                .StayKind
        );
        Assert.Empty(_audit.Entries);
        Assert.Equal((0, 0), (_cache.Count, _requests.Count));
    }

    [Fact]
    public async Task TheOwnerSetsTheKindWhichBecomesTheirsIsAuditedByFieldNameOnlyAndAsksForARecount()
    {
        (_, Segment stay) = await SeedAsync();

        Result<StayKindResponse> set = await Api.SetAsync(
            LogbookApiFixture.Owner,
            stay.Id,
            new StayKindRequest(StayKind.Anchor),
            None
        );
        Result<StayKindResponse> again = await Api.SetAsync(
            LogbookApiFixture.Owner,
            stay.Id,
            new StayKindRequest(StayKind.Anchor),
            None
        );

        Assert.Equal(
            new StayKindResponse(StayKind.Anchor, ValueSource.Owner),
            set.Value
        );
        Assert.Equal(set.Value, again.Value);
        Segment stored = (
            await _segments.ListAsync(Vessels.Nasha, new SegmentRange(), None)
        ).Value.Single(segment => segment.Kind == SegmentKind.Stay);
        Assert.Equal(
            (StayKind.Anchor, ValueSource.Owner),
            (stored.StayKind!.Value, stored.StayKindSource!.Value)
        );
        Assert.All(_audit.Entries, entry =>
            Assert.Equal(AuditActions.TrackingStayKind, entry.Action)
        );
        Assert.Equal(
            ["kind", "kind"],
            _audit.Entries.Select(entry => Assert.Single(entry.ChangedFields))
        );
        Assert.DoesNotContain(
            stay.Id,
            string.Join('|', _audit.Entries.Select(entry => entry.TargetId)),
            StringComparison.Ordinal
        );
        // Only the change drops the kept public answer; every call asks for the
        // recount (it is idempotent), so a retry after a failed queueing still
        // queues it.
        Assert.Equal((1, 2), (_cache.Count, _requests.Count));
    }

    [Fact]
    public async Task ARetryAfterTheRecountFailedToQueueStillQueuesIt()
    {
        (_, Segment stay) = await SeedAsync();
        _requests.FailNext = true;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Api.SetAsync(
                LogbookApiFixture.Owner,
                stay.Id,
                new StayKindRequest(StayKind.Mooring),
                None
            )
        );
        Result<StayKindResponse> retry = await Api.SetAsync(
            LogbookApiFixture.Owner,
            stay.Id,
            new StayKindRequest(StayKind.Mooring),
            None
        );

        Assert.True(retry.IsSuccess);
        Assert.Equal(1, _requests.Count);
    }

    [Fact]
    public async Task ALegAnUnknownIdAnIdOfTheWrongSizeAndABadBodyAreRefusedAndNothingChanges()
    {
        (Segment leg, Segment stay) = await SeedAsync();
        NashaPrincipal owner = LogbookApiFixture.Owner;

        Result<StayKindResponse> forLeg = await Api.SetAsync(
            owner,
            leg.Id,
            new StayKindRequest(StayKind.Anchor),
            None
        );
        Result<StayKindResponse> unknown = await Api.SetAsync(
            owner,
            "segment:nasha:stay:1",
            new StayKindRequest(StayKind.Anchor),
            None
        );
        Result<StayKindResponse> tooLong = await Api.SetAsync(
            owner,
            new string('x', StayKindRoutes.MaxSegmentIdLength + 1),
            new StayKindRequest(StayKind.Anchor),
            None
        );
        Result<StayKindResponse> noKind = await Api.SetAsync(
            owner,
            stay.Id,
            new StayKindRequest(null),
            None
        );
        Result<StayKindResponse> badKind = await Api.SetAsync(
            owner,
            stay.Id,
            new StayKindRequest((StayKind)9),
            None
        );
        Result<StayKindResponse> noBody = await Api.SetAsync(
            owner,
            stay.Id,
            null,
            None
        );

        Assert.All(new[] { forLeg, unknown, tooLong }, result =>
            Assert.Equal(ErrorKind.NotFound, result.Error!.Kind)
        );
        Assert.All(new[] { noKind, badKind, noBody }, result =>
            Assert.Equal(ErrorKind.Validation, result.Error!.Kind)
        );
        Assert.Empty(_audit.Entries);
        Assert.All(
            (
                await _segments.ListAsync(
                    Vessels.Nasha,
                    new SegmentRange(),
                    None
                )
            ).Value,
            segment =>
                Assert.Null(
                    segment.Kind == SegmentKind.Leg ? segment.StayKind : null
                )
        );
        Assert.Equal(
            StayKind.Marina,
            (await _segments.ListAsync(Vessels.Nasha, new SegmentRange(), None))
                .Value.Single(segment => segment.Kind == SegmentKind.Stay)
                .StayKind
        );
        Assert.Equal((0, 0), (_cache.Count, _requests.Count));
    }

    [Fact]
    public async Task ARefusedCallLeavesNoAuditEntryAndFreesTheLockForTheNextCall()
    {
        (Segment leg, Segment stay) = await SeedAsync();
        InMemoryProcessRunStore runs = new();
        StayKindApi api = new(
            _segments,
            _cache,
            _requests,
            _audit,
            new RunLock(
                runs,
                new InMemoryAuditLog(),
                new FixedTimeProvider(_now)
            ),
            new RoleGuard(),
            new FixedTimeProvider(_now)
        );

        Result<StayKindResponse> refused = await api.SetAsync(
            LogbookApiFixture.Owner,
            leg.Id,
            new StayKindRequest(StayKind.Anchor),
            None
        );
        Assert.Equal(ErrorKind.NotFound, refused.Error!.Kind);
        Assert.Empty(_audit.Entries);

        // The same frozen clock: the lock was released, so this is not Busy.
        Result<StayKindResponse> next = await api.SetAsync(
            LogbookApiFixture.Owner,
            stay.Id,
            new StayKindRequest(StayKind.Anchor),
            None
        );
        Assert.True(next.IsSuccess);
        AuditEntry entry = Assert.Single(_audit.Entries);
        Assert.Equal(AuditActions.TrackingStayKind, entry.Action);
        Assert.Equal(["kind"], entry.ChangedFields);
    }

    [Fact]
    public async Task AFailedAuditAppendAfterTheChangeFailsLoudly()
    {
        (_, Segment stay) = await SeedAsync();
        StayKindApi api = new(
            _segments,
            _cache,
            _requests,
            new ThrowingAuditLog(),
            new RunLock(
                new InMemoryProcessRunStore(),
                new InMemoryAuditLog(),
                TimeProvider.System
            ),
            new RoleGuard(),
            new FixedTimeProvider(_now)
        );

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            api.SetAsync(
                LogbookApiFixture.Owner,
                stay.Id,
                new StayKindRequest(StayKind.Anchor),
                None
            )
        );

        // The audit follows the change, so a failed append is loud but the
        // change stands.
        Assert.Equal(
            StayKind.Anchor,
            (await _segments.ListAsync(Vessels.Nasha, new SegmentRange(), None))
                .Value.Single(segment => segment.Kind == SegmentKind.Stay)
                .StayKind
        );
    }
}

// Bug: the night counters did not follow a kind change. The route queues a run
// at once, the queued run recounts, the answer is the new numbers.
public sealed class StayKindRecountFacts
{
    private sealed class NoCache : IPublicAnswerCache
    {
        public void Clear() { }
    }

    [Fact]
    public async Task AKindSetThroughTheRouteIsQueuedAtOnceAndTheQueuedRunMovesTheNightsToTheNewKind()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();
        await harness.Runner.RunAsync(
            Vessels.Nasha,
            harness.Request(),
            CancellationToken.None
        );
        StatsApi stats = new(
            harness.StatsStore,
            new TestOptionsMonitor<LifetimeStatsOptions>(
                new LifetimeStatsOptions()
            ),
            new TestOptionsMonitor<SiteOptions>(new SiteOptions()),
            harness.Time,
            TestRateLimiter.New()
        );
        LifetimeStatsResponse before = (
            await stats.GetLifetimeAsync("203.0.113.7", CancellationToken.None)
        ).Value;
        Assert.Equal(0, before.NightsAtAnchor);
        Assert.True(before.NightsInMarina > 0);
        Segment stay = (
            await harness.Segments.ListAsync(
                Vessels.Nasha,
                new SegmentRange(),
                CancellationToken.None
            )
        ).Value.First(segment => segment.Kind == SegmentKind.Stay);

        StayKindApi api = new(
            harness.Segments,
            new NoCache(),
            harness.Requests,
            harness.Audit,
            new RunLock(
                new InMemoryProcessRunStore(),
                new InMemoryAuditLog(),
                TimeProvider.System
            ),
            new RoleGuard(),
            harness.Time
        );
        Result<StayKindResponse> set = await api.SetAsync(
            LogbookApiFixture.Owner,
            stay.Id,
            new StayKindRequest(StayKind.Anchor),
            CancellationToken.None
        );

        Assert.True(set.IsSuccess, set.Error?.Message);
        Assert.Equal([(Vessels.Nasha, TimeSpan.Zero)], harness.Queue.Sent);
        ProcessHandling handled = await harness.Handler.HandleAsync(
            Vessels.Nasha,
            1,
            CancellationToken.None
        );
        LifetimeStatsResponse after = (
            await stats.GetLifetimeAsync("203.0.113.7", CancellationToken.None)
        ).Value;
        Assert.Equal(ProcessHandling.Handled, handled);
        Assert.True(after.NightsAtAnchor > 0);
        Assert.Equal(
            before.NightsInMarina,
            after.NightsAtAnchor + after.NightsOnMooring + after.NightsInMarina
        );
        Assert.True(after.NightsInMarina < before.NightsInMarina);
    }
}
