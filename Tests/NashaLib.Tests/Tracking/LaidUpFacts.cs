/*
 * Module Name
 *
 *      LaidUpFacts.cs
 *
 *      Open item #123: the Laid up Stay kind. The detector acts on a real split
 *      (tracker on and tracker off), the detector's hide is the default, the
 *      Owner's show survives a Reprocess and a run, an Owner's kind beats the
 *      detector, the night counters leave a Laid up Stay out, the Owner alone
 *      sets the kind, and the public answer carries a Laid up Stay only when it
 *      is shown. Made-up data only.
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
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Logbook;
using NashaLib.Settings;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public sealed class LaidUpSplitFacts
{
    private static LegStaySplit Split(
        SyntheticTrack track,
        int laidUpNights = 60
    ) =>
        new LegStaySplitter(FakeZones.Always("UTC")).Split(
            Vessels.Nasha,
            track.GpsFixes,
            new SplitRules(
                new SegmentOptions { LaidUpNights = laidUpNights },
                "UTC"
            )
        );

    // Hourly GPS fixes, so a stay of many days is a few thousand points, then a
    // sail to close it.
    private static SyntheticTrack TrackerOn(int days) =>
        new SyntheticTrack()
            .Start()
            .Stay(days * 24 * 60, stepMinutes: 60)
            .Sail(120);

    [Theory]
    [InlineData(59, StayKind.Marina, true)]
    [InlineData(60, StayKind.LaidUp, false)]
    [InlineData(61, StayKind.LaidUp, false)]
    public void TrackerOnAStayOfThresholdNightsIsLaidUpAndHiddenAndOneNightShortIsNot(
        int days,
        StayKind expected,
        bool visible
    )
    {
        Segment stay = Assert.Single(Split(TrackerOn(days)).Segments, segment =>
            segment.Kind == SegmentKind.Stay
        );

        Assert.Equal(expected, stay.StayKind);
        Assert.Equal(visible, stay.PublicVisible);
        Assert.Equal(
            expected == StayKind.LaidUp
                ? ValueSource.Detected
                : ValueSource.Default,
            stay.StayKindSource
        );
    }

    [Fact]
    public void TrackerOffASatStillGapThatExtendsTheStayCountsTheSameNights()
    {
        SyntheticTrack track = new SyntheticTrack()
            .Start()
            .Stay(120)
            .Ping(TimeSpan.FromDays(60))
            .Stay(120)
            .Sail(120);

        Segment stay = Assert.Single(Split(track).Segments, segment =>
            segment.Kind == SegmentKind.Stay
        );

        Assert.True(stay.GapCount > 0);
        Assert.Equal(
            (StayKind.LaidUp, false),
            (stay.StayKind!.Value, stay.PublicVisible)
        );
    }

    [Fact]
    public void TheSettingMovesTheThreshold()
    {
        SyntheticTrack track = TrackerOn(5);

        Assert.Equal(
            StayKind.Marina,
            Assert
                .Single(Split(track).Segments, segment =>
                    segment.Kind == SegmentKind.Stay
                )
                .StayKind
        );
        Assert.Equal(
            StayKind.LaidUp,
            Assert
                .Single(Split(track, laidUpNights: 5).Segments, segment =>
                    segment.Kind == SegmentKind.Stay
                )
                .StayKind
        );
        Assert.Equal(
            StayKind.Marina,
            Assert
                .Single(Split(track, laidUpNights: 6).Segments, segment =>
                    segment.Kind == SegmentKind.Stay
                )
                .StayKind
        );
    }

    [Fact]
    public void AnOpenStayIsJudgedOnItsSpanSoFarAndAShortOneIsNeverHidden()
    {
        SyntheticTrack openTrack = new SyntheticTrack()
            .Start()
            .Stay(7 * 24 * 60, stepMinutes: 60);
        LegStaySplit split = Split(openTrack, laidUpNights: 5);

        Segment stay = Assert.Single(split.Segments, segment =>
            segment.Kind == SegmentKind.Stay
        );
        Assert.True(stay.Open);
        Assert.Equal(StayKind.LaidUp, stay.StayKind);
        Assert.All(
            Split(new SyntheticTrack().Start().Stay(840).Sail(120).Stay(1320))
                .Segments.Where(segment => segment.Kind == SegmentKind.Stay),
            shortStay => Assert.True(shortStay.PublicVisible)
        );
    }
}

public sealed class StoreKeepsOwnersShowFacts
{
    private static Segment Laid(
        bool visible,
        ValueSource source = ValueSource.Detected,
        StayKind kind = StayKind.LaidUp
    ) =>
        SegmentStoreContract.Make(0, SegmentKind.Stay) with
        {
            StayKind = kind,
            StayKindSource = source,
            PublicVisible = visible,
        };

    [Fact]
    public void AStoredShowIsKeptAndAStoredHideIsKept()
    {
        Assert.True(
            SegmentChecks
                .KeepOwnerChoices(Laid(false), Laid(true))
                .PublicVisible
        );
        Assert.False(
            SegmentChecks
                .KeepOwnerChoices(Laid(false), Laid(false))
                .PublicVisible
        );
    }

    [Fact]
    public void AStayThatHasJustTurnedLaidUpIsHiddenEvenThoughItWasPublic()
    {
        Segment stored = SegmentStoreContract.Make(0, SegmentKind.Stay) with
        {
            StayKind = StayKind.Marina,
            StayKindSource = ValueSource.Default,
            PublicVisible = true,
        };

        Assert.False(
            SegmentChecks.KeepOwnerChoices(Laid(false), stored).PublicVisible
        );
    }

    [Fact]
    public void AnOwnersKindBeatsTheDetectorAndKeepsTheStoredFlag()
    {
        Segment stored = Laid(true, ValueSource.Owner, StayKind.Anchor);

        Segment kept = SegmentChecks.KeepOwnerChoices(Laid(false), stored);

        Assert.Equal(
            (StayKind.Anchor, ValueSource.Owner, true),
            (
                kept.StayKind!.Value,
                kept.StayKindSource!.Value,
                kept.PublicVisible
            )
        );
    }

    [Fact]
    public void ALongStayThatLostItsLaidUpKindKeepsItsStoredFlag()
    {
        Segment incoming = Laid(true, ValueSource.Default, StayKind.Marina);

        Assert.True(
            SegmentChecks.KeepOwnerChoices(incoming, Laid(true)).PublicVisible
        );
        Assert.False(
            SegmentChecks.KeepOwnerChoices(incoming, Laid(false)).PublicVisible
        );
    }
}

public sealed class LaidUpReprocessFacts
{
    private static CancellationToken None => CancellationToken.None;

    private readonly InMemoryGpsFixStore _gpsFixes = new();

    private readonly LaidUpSplitter _splitter = new();

    // Answers what the real splitter would for a Laid up Stay: the kind, the
    // source Detected and the flag off.
    private sealed class LaidUpSplitter : ILegStaySplitter
    {
        public List<(int Start, int Hours)> Stays { get; set; } = [];

        public List<int> LaidUpStarts { get; set; } = [];

        public LegStaySplit Split(SplitRequest request)
        {
            List<Segment> segments =
            [
                .. Stays.Select(stay =>
                    LaidUpStarts.Contains(stay.Start)
                        ? SegmentStoreContract.Make(
                            stay.Start,
                            SegmentKind.Stay,
                            hours: stay.Hours
                        ) with
                        {
                            StayKind = StayKind.LaidUp,
                            StayKindSource = ValueSource.Detected,
                            PublicVisible = false,
                        }
                        : SegmentStoreContract.Make(
                            stay.Start,
                            SegmentKind.Stay,
                            hours: stay.Hours
                        )
                ),
            ];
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

    private static SegmentRunRequest Run(bool reprocess) =>
        new(Vessels.Nasha)
        {
            Apply = true,
            Reprocess = reprocess,
            ConfirmHiddenLoss = true,
        };

    private static async Task<Segment> OnlyStayAsync(ISegmentStore store) =>
        Assert.Single(
            (
                await store.ListAsync(Vessels.Nasha, new SegmentRange(), None)
            ).Value,
            segment => segment.Kind == SegmentKind.Stay
        );

    public static TheoryData<bool, bool> Modes() =>
        new()
        {
            { false, false },
            { true, false },
            { false, true },
            { true, true },
        };

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task ADetectorHiddenStayStaysHiddenThroughARunAndAReprocess(
        bool reprocess,
        bool cosmos
    )
    {
        (ISegmentStore store, PassageLogProcessor processor) = await StartAsync(
            cosmos
        );
        _splitter.Stays = [(0, 30)];
        _splitter.LaidUpStarts = [0];
        await processor.RunAsync(Run(false), None);
        Assert.False((await OnlyStayAsync(store)).PublicVisible);

        await processor.RunAsync(Run(reprocess), None);

        Segment after = await OnlyStayAsync(store);
        Assert.Equal(
            (StayKind.LaidUp, ValueSource.Detected, false),
            (
                after.StayKind!.Value,
                after.StayKindSource!.Value,
                after.PublicVisible
            )
        );
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task AnOwnersShowSurvivesALaterRunAndAReprocessAndAFurtherRun(
        bool reprocess,
        bool cosmos
    )
    {
        (ISegmentStore store, PassageLogProcessor processor) = await StartAsync(
            cosmos
        );
        _splitter.Stays = [(0, 30)];
        _splitter.LaidUpStarts = [0];
        await processor.RunAsync(Run(false), None);
        Segment stay = await OnlyStayAsync(store);
        await store.SetPublicVisibleAsync(Vessels.Nasha, stay.Id, true, None);

        await processor.RunAsync(Run(reprocess), None);
        Assert.True((await OnlyStayAsync(store)).PublicVisible);
        await processor.RunAsync(Run(false), None);

        Segment after = await OnlyStayAsync(store);
        Assert.Equal(
            (StayKind.LaidUp, ValueSource.Detected, true),
            (
                after.StayKind!.Value,
                after.StayKindSource!.Value,
                after.PublicVisible
            )
        );
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task AShowThenAHideIsHiddenAfterAReprocessAndTheDetectorsHideNeverTurnsPublicByItself(
        bool reprocess,
        bool cosmos
    )
    {
        (ISegmentStore store, PassageLogProcessor processor) = await StartAsync(
            cosmos
        );
        _splitter.Stays = [(0, 30)];
        _splitter.LaidUpStarts = [0];
        await processor.RunAsync(Run(false), None);
        Segment stay = await OnlyStayAsync(store);
        await store.SetPublicVisibleAsync(Vessels.Nasha, stay.Id, true, None);
        await store.SetPublicVisibleAsync(Vessels.Nasha, stay.Id, false, None);

        await processor.RunAsync(Run(reprocess), None);

        Assert.False((await OnlyStayAsync(store)).PublicVisible);
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task AStayThatTurnsLaidUpInALaterRunIsHiddenAndAnOwnersKindStillWins(
        bool reprocess,
        bool cosmos
    )
    {
        (ISegmentStore store, PassageLogProcessor processor) = await StartAsync(
            cosmos
        );
        _splitter.Stays = [(0, 30), (100, 30)];
        await processor.RunAsync(Run(false), None);
        List<Segment> before =
        [
            .. (
                await store.ListAsync(Vessels.Nasha, new SegmentRange(), None)
            ).Value.OrderBy(segment => segment.Start),
        ];
        Assert.All(before, segment => Assert.True(segment.PublicVisible));
        await store.SetStayKindAsync(
            Vessels.Nasha,
            before[0].Id,
            StayKind.Anchor,
            None
        );

        _splitter.LaidUpStarts = [0, 100];
        // A new GPS fix after the newest Stay, so the plain run reads it again,
        // as when a stay grows past the threshold.
        await _gpsFixes.WriteAsync(
            [
                new GpsFix(
                    Vessels.Nasha,
                    "sample",
                    GpsFixSourceKind.Import,
                    "g2",
                    SyntheticTrack.Origin.AddHours(131),
                    10,
                    20,
                    true
                ),
            ],
            None
        );
        await processor.RunAsync(Run(reprocess), None);

        List<Segment> after =
        [
            .. (
                await store.ListAsync(Vessels.Nasha, new SegmentRange(), None)
            ).Value.OrderBy(segment => segment.Start),
        ];
        // A plain run restarts at the newest segment, so the newest Stay is the
        // one that turns Laid up there.
        Assert.Equal(
            (StayKind.LaidUp, false),
            (after[1].StayKind!.Value, after[1].PublicVisible)
        );
        Assert.Equal(
            (StayKind.Anchor, ValueSource.Owner),
            (after[0].StayKind!.Value, after[0].StayKindSource!.Value)
        );
    }
}

public sealed class LaidUpCounterFacts
{
    private static readonly DateTimeOffset _since = new(
        2025,
        1,
        1,
        0,
        0,
        0,
        TimeSpan.Zero
    );

    private static Segment StayOf(int dayOffset, int nights, StayKind kind) =>
        LifetimeStatsCalculatorFacts.Seg(
            _since.AddDays(dayOffset).AddHours(12),
            _since.AddDays(dayOffset + nights).AddHours(12),
            0,
            SegmentKind.Stay
        ) with
        {
            StayKind = kind,
            StayKindSource = ValueSource.Default,
            StartTimeZone = "UTC",
            EndTimeZone = "UTC",
        };

    [Fact]
    public void ALaidUpStaysNightsCountInNoCounterAndTheOthersStillDo()
    {
        LifetimeStats stats = LifetimeStatsCalculator.Calculate(
            new LifetimeStatsRequest(
                [
                    StayOf(0, 3, StayKind.Anchor),
                    StayOf(10, 2, StayKind.Mooring),
                    StayOf(20, 4, StayKind.Marina),
                    StayOf(40, 400, StayKind.LaidUp),
                ],
                _since,
                _since.AddDays(1000)
            )
        );

        Assert.Equal(
            (3, 2, 4),
            (stats.NightsAtAnchor, stats.NightsOnMooring, stats.NightsInMarina)
        );
        Assert.Equal(0, stats.NightsOnPassage);
    }

    [Fact]
    public void AHiddenOrOpenLaidUpStayCountsInNoCounterEither()
    {
        Segment hidden = StayOf(0, 90, StayKind.LaidUp) with
        {
            PublicVisible = false,
            Open = true,
        };

        LifetimeStats stats = LifetimeStatsCalculator.Calculate(
            new LifetimeStatsRequest([hidden], _since, _since.AddDays(1000))
        );

        Assert.Equal(
            (0, 0, 0),
            (stats.NightsAtAnchor, stats.NightsOnMooring, stats.NightsInMarina)
        );
    }
}

public sealed class LaidUpApiAndPublicFacts
{
    private static CancellationToken None => CancellationToken.None;

    [Theory]
    [InlineData(LogbookCaller.Crew)]
    [InlineData(LogbookCaller.Editor)]
    [InlineData(LogbookCaller.Anonymous)]
    public async Task OnlyTheOwnerCanSetLaidUp(LogbookCaller caller)
    {
        InMemorySegmentStore segments = new();
        Segment stay = SegmentStoreContract.Make(0, SegmentKind.Stay);
        await segments.UpsertAsync(Vessels.Nasha, [stay], None);
        StayKindApi api = new(
            segments,
            new NoCache(),
            new NoRequests(),
            new InMemoryAuditLog(),
            new RunLock(
                new InMemoryProcessRunStore(),
                new InMemoryAuditLog(),
                TimeProvider.System
            ),
            new RoleGuard(),
            new FixedTimeProvider(SyntheticTrack.Origin)
        );

        Result<StayKindResponse> refused = await api.SetAsync(
            LogbookApiFixture.As(caller),
            stay.Id,
            new StayKindRequest(StayKind.LaidUp),
            None
        );
        Result<StayKindResponse> allowed = await api.SetAsync(
            LogbookApiFixture.Owner,
            stay.Id,
            new StayKindRequest(StayKind.LaidUp),
            None
        );

        Assert.Equal(ErrorKind.Forbidden, refused.Error!.Kind);
        Assert.Equal(
            new StayKindResponse(StayKind.LaidUp, ValueSource.Owner),
            allowed.Value
        );
        Assert.Equal(
            StayKind.LaidUp,
            Assert
                .Single(
                    (
                        await segments.ListAsync(
                            Vessels.Nasha,
                            new SegmentRange(),
                            None
                        )
                    ).Value
                )
                .StayKind
        );
    }

    private sealed class NoCache : IPublicAnswerCache
    {
        public void Clear() { }
    }

    private sealed class NoRequests : IProcessRequests
    {
        public Task RequestPressAsync(
            string vesselId,
            ProcessPress press,
            CancellationToken cancellationToken
        ) => Task.CompletedTask;

        public Task RequestAsync(
            string vesselId,
            int lateGpsFixes,
            CancellationToken cancellationToken
        ) => Task.CompletedTask;

        public Task RequestNowAsync(
            string vesselId,
            CancellationToken cancellationToken
        ) => Task.CompletedTask;
    }

    private static readonly DateTimeOffset _t0 = new(
        2026,
        1,
        1,
        0,
        0,
        0,
        TimeSpan.Zero
    );

    private static PublicLeg Leg(double day, double lat, double lon) =>
        new(
            _t0.AddDays(day),
            _t0.AddDays(day).AddHours(3),
            false,
            [
                .. Enumerable
                    .Range(0, 4)
                    .Select(stepIdx => new GpsFix(
                        Vessels.Nasha,
                        "sample",
                        GpsFixSourceKind.Import,
                        $"g{day}-{stepIdx}",
                        _t0.AddDays(day).AddHours(stepIdx),
                        lat + stepIdx * 0.05,
                        lon,
                        true
                    )),
            ],
            true
        );

    private static PublicStaySegment LaidUpStay(
        double day,
        string place,
        bool visible
    ) =>
        new(
            _t0.AddDays(day),
            _t0.AddDays(day + 70),
            false,
            10,
            -20,
            50,
            StayKind.LaidUp,
            visible
        )
        {
            Place = place,
        };

    private static PublicPassagesResult Build(
        params PublicStaySegment[] stays
    ) =>
        PublicPassagesBuilder.Build(
            new PublicPassagesRequest(
                [Leg(1, 0, -30), Leg(100, -40, -50)],
                [],
                new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero),
                new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero)
            )
            {
                Stays =
                [
                    .. stays,
                    new PublicStaySegment(
                        _t0.AddDays(101),
                        _t0.AddDays(102),
                        false,
                        -40,
                        -50,
                        50,
                        StayKind.Marina,
                        true
                    )
                    {
                        Place = "Newest Cove",
                    },
                ],
            }
        );

    [Fact]
    public void AHiddenLaidUpStayIsNeverInThePublicAnswerAndNeverNamesAPublicLeg()
    {
        PublicPassagesResult result = Build(
            LaidUpStay(2, "Hidden Yard", visible: false)
        );

        Assert.DoesNotContain(result.Stays, stay =>
            stay.Place == "Hidden Yard" || stay.Kind == StayKind.LaidUp
        );
        Assert.DoesNotContain(result.Passages, passage =>
            passage.Title is not null
            && passage.Title.Contains("Hidden Yard", StringComparison.Ordinal)
        );
    }

    [Fact]
    public void ALaidUpStayTheOwnerShowedIsPublicWithItsKindAndNamesTheLegBeforeIt()
    {
        PublicPassagesResult result = Build(
            LaidUpStay(2, "Shown Yard", visible: true)
        );

        Assert.Equal(StayKind.LaidUp, Assert.Single(result.Stays).Kind);
        Assert.Equal(
            "To Shown Yard",
            Assert
                .Single(result.Passages, passage =>
                    passage.StartedAt == _t0.AddDays(1)
                )
                .Title
        );
    }
}
