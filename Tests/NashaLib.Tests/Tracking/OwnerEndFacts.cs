/*
 * Module Name
 *
 *      OwnerEndFacts.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-processing.md section 5.3
 *      docs/architecture/tracking/gps-fix-privacy.md section 9
 *
 * Abstract
 *
 *      The Owner's end-of-Leg mark: the splitter's cut (a Laid up Stay with no
 *      midnight), the run and Reprocess carry-over, a later GPS fix, undo, and
 *      the Owner-only route (404 below Owner, audit, run lock, repeat, not the
 *      newest, already closed). Made-up data only.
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
using NashaLib.Settings;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public sealed class OwnerEndSplitFacts
{
    private static readonly SplitRules _rules = new(
        new SegmentOptions(),
        "UTC"
    );

    private static LegStaySplit Split(
        SyntheticTrack track,
        params DateTimeOffset[] cuts
    ) =>
        new LegStaySplitter(FakeZones.Always("UTC")).Split(
            new SplitRequest(Vessels.Nasha, track.GpsFixes, _rules)
            {
                OwnerCuts = cuts,
            }
        );

    private static SyntheticTrack Underway() =>
        new SyntheticTrack().Start().Sail(120).Stay(30);

    [Fact]
    public void WithNoMarkTheLastLegStaysOpenAndThereIsNoStay()
    {
        LegStaySplit split = Split(Underway());

        Segment leg = Assert.Single(split.Segments);
        Assert.Equal((SegmentKind.Leg, true), (leg.Kind, leg.Open));
        Assert.Null(leg.OwnerEndAt);
    }

    [Fact]
    public void TheMarkClosesTheLegAtItsLastGpsFixAndStartsAnOpenLaidUpHiddenStayThere()
    {
        SyntheticTrack track = Underway();
        DateTimeOffset cut = track.GpsFixes[^1].Time;

        LegStaySplit split = Split(track, cut);

        Assert.Equal(2, split.Segments.Count);
        Segment leg = split.Segments[0];
        Segment stay = split.Segments[1];
        Assert.Equal((SegmentKind.Leg, false), (leg.Kind, leg.Open));
        Assert.Equal(cut, leg.End);
        Assert.Equal(cut, leg.OwnerEndAt);
        Assert.Equal((SegmentKind.Stay, true), (stay.Kind, stay.Open));
        Assert.Equal(cut, stay.Start);
        Assert.Equal(
            (StayKind.LaidUp, ValueSource.Owner, false),
            (
                stay.StayKind!.Value,
                stay.StayKindSource!.Value,
                stay.PublicVisible
            )
        );
        Assert.Null(stay.OwnerEndAt);
    }

    [Fact]
    public void TheStayExistsWithoutALocalMidnightOrTheStayMinutes()
    {
        SyntheticTrack track = Underway();

        Segment stay = Split(track, track.GpsFixes[^1].Time)
            .Segments.Single(segment => segment.Kind == SegmentKind.Stay);

        Assert.Equal(1, stay.GpsFixes);
        Assert.True(stay.End - stay.Start < new SegmentOptions().StayMin);
    }

    [Fact]
    public void ALaterGpsFixAfterTheCutEndsTheStayAndStartsANewLeg()
    {
        SyntheticTrack track = Underway();
        DateTimeOffset cut = track.GpsFixes[^1].Time;
        track.Sail(120);

        LegStaySplit split = Split(track, cut);

        Assert.Equal(
            [SegmentKind.Leg, SegmentKind.Stay, SegmentKind.Leg],
            split.Segments.Select(segment => segment.Kind)
        );
        Assert.Equal(
            [false, false, true],
            split.Segments.Select(segment => segment.Open)
        );
        Assert.Equal(cut, split.Segments[1].Start);
    }

    [Fact]
    public void ACutThatMatchesNoGpsFixChangesNothing()
    {
        SyntheticTrack track = Underway();

        LegStaySplit split = Split(track, track.Now.AddDays(3));

        Assert.Single(split.Segments);
    }

    [Fact]
    public void ALegWithFewerGpsFixesThanTheMinimumIsDroppedAndTheStayIsKept()
    {
        SyntheticTrack track = new SyntheticTrack().Start().Stay(5);
        SplitRules rules = new(
            new SegmentOptions { MinLegGpsFixes = 20 },
            "UTC"
        );

        LegStaySplit split = new LegStaySplitter(FakeZones.Always("UTC")).Split(
            new SplitRequest(Vessels.Nasha, track.GpsFixes, rules)
            {
                OwnerCuts = [track.GpsFixes[^1].Time],
            }
        );

        Assert.Equal(1, split.DroppedLegs);
        Assert.Equal(SegmentKind.Stay, Assert.Single(split.Segments).Kind);
    }
}

public sealed class OwnerEndRunFacts
{
    private static CancellationToken None => CancellationToken.None;

    private readonly InMemoryGpsFixStore _gpsFixes = new();

    private readonly InMemorySegmentStore _segments = new();

    private readonly PassageLogProcessor _processor;

    public OwnerEndRunFacts()
    {
        _processor = new PassageLogProcessor(
            _gpsFixes,
            _segments,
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
    }

    private Task<Result<SegmentsRun>> RunAsync(bool reprocess = false) =>
        _processor.RunAsync(
            new SegmentRunRequest(Vessels.Nasha)
            {
                Apply = true,
                Reprocess = reprocess,
                ConfirmHiddenLoss = true,
            },
            None
        );

    private async Task<List<Segment>> StoredAsync() =>
        [
            .. (
                await _segments.ListAsync(
                    Vessels.Nasha,
                    new SegmentRange(),
                    None
                )
            ).Value.OrderBy(segment => segment.Start),
        ];

    private async Task<Segment> StartAsync(SyntheticTrack track)
    {
        await _gpsFixes.WriteAsync(track.GpsFixes, None);
        Assert.True((await RunAsync()).IsSuccess);
        return Assert.Single(await StoredAsync());
    }

    private async Task MarkAsync(Segment leg)
    {
        Result<bool> set = await new OwnerLegEnd(_segments).SetAsync(
            Vessels.Nasha,
            leg.Id,
            true,
            None
        );
        Assert.True(set.IsSuccess);
        Assert.True((await RunAsync()).IsSuccess);
    }

    private static SyntheticTrack Underway() =>
        new SyntheticTrack().Start().Sail(120).Stay(30);

    [Fact]
    public async Task TheMarkWithNoNewGpsFixClosesTheLegAndTheRunMakesTheStay()
    {
        Segment leg = await StartAsync(Underway());
        Assert.True(leg.Open);

        await MarkAsync(leg);

        List<Segment> stored = await StoredAsync();
        Assert.Equal(2, stored.Count);
        Assert.Equal((false, leg.End), (stored[0].Open, stored[0].End));
        Assert.NotNull(stored[0].OwnerEndAt);
        Assert.Equal(
            (SegmentKind.Stay, true, StayKind.LaidUp, ValueSource.Owner, false),
            (
                stored[1].Kind,
                stored[1].Open,
                stored[1].StayKind!.Value,
                stored[1].StayKindSource!.Value,
                stored[1].PublicVisible
            )
        );
        Assert.Null(stored[0].Checkpoint);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARunAndAReprocessAfterTheMarkKeepTheLegClosedAndTheStayAsItWas(
        bool reprocess
    )
    {
        Segment leg = await StartAsync(Underway());
        await MarkAsync(leg);
        List<Segment> before = await StoredAsync();

        Assert.True((await RunAsync(reprocess)).IsSuccess);
        Assert.True((await RunAsync(reprocess: true)).IsSuccess);

        List<Segment> after = await StoredAsync();
        Assert.Equal(
            before.Select(segment => (segment.Id, segment.Open)),
            after.Select(segment => (segment.Id, segment.Open))
        );
        Assert.Equal(before[0].OwnerEndAt, after[0].OwnerEndAt);
        Assert.Equal(
            (StayKind.LaidUp, ValueSource.Owner, false),
            (
                after[1].StayKind!.Value,
                after[1].StayKindSource!.Value,
                after[1].PublicVisible
            )
        );
    }

    [Fact]
    public async Task TheOwnersMarinaAndShowOnTheStaySurviveARunAndAReprocess()
    {
        Segment leg = await StartAsync(Underway());
        await MarkAsync(leg);
        Segment stay = (await StoredAsync())[1];
        Assert.True(
            (
                await _segments.SetStayKindAsync(
                    Vessels.Nasha,
                    stay.Id,
                    StayKind.Marina,
                    None
                )
            ).IsSuccess
        );
        await _segments.SetPublicVisibleAsync(
            Vessels.Nasha,
            stay.Id,
            true,
            None
        );

        await RunAsync();
        await RunAsync(reprocess: true);

        Segment kept = (await StoredAsync())[1];
        Assert.Equal(
            (StayKind.Marina, ValueSource.Owner, true),
            (
                kept.StayKind!.Value,
                kept.StayKindSource!.Value,
                kept.PublicVisible
            )
        );
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALaterGpsFixClosesTheStayAndStartsANewLegAndTheMarkedLegStaysClosed(
        bool reprocess
    )
    {
        SyntheticTrack track = Underway();
        Segment leg = await StartAsync(track);
        await MarkAsync(leg);
        track.Silence(TimeSpan.FromDays(2)).Sail(120);
        await _gpsFixes.WriteAsync(track.GpsFixes, None);

        Assert.True((await RunAsync(reprocess)).IsSuccess);

        List<Segment> stored = await StoredAsync();
        Assert.Equal(
            [SegmentKind.Leg, SegmentKind.Stay, SegmentKind.Leg],
            stored.Select(segment => segment.Kind)
        );
        Assert.Equal(
            [false, false, true],
            stored.Select(segment => segment.Open)
        );
        Assert.NotNull(stored[0].OwnerEndAt);
        Assert.Null(stored[2].OwnerEndAt);
    }

    // A long Leg built over several runs holds a checkpoint; it ends in
    // motion at the last GPS fix of the log.
    private async Task<(SyntheticTrack Track, Segment Leg)> LongLegAsync()
    {
        SyntheticTrack track = new SyntheticTrack().Start().Sail(2400);
        await _gpsFixes.WriteAsync(track.GpsFixes, None);
        Assert.True((await RunAsync()).IsSuccess);
        int written = track.GpsFixes.Count;
        track.Sail(1600);
        await _gpsFixes.WriteAsync(track.GpsFixes.Skip(written).ToList(), None);
        Assert.True((await RunAsync()).IsSuccess);
        Segment leg = Assert.Single(await StoredAsync());
        Assert.True(leg.Open);
        Assert.NotNull(leg.Checkpoint);
        return (track, leg);
    }

    private async Task AssertMarkedAsync(SyntheticTrack track)
    {
        List<Segment> stored = await StoredAsync();
        Assert.Equal(
            [(SegmentKind.Leg, false), (SegmentKind.Stay, true)],
            stored.Select(segment => (segment.Kind, segment.Open))
        );
        Assert.Equal(track.GpsFixes[^1].Time, stored[0].End);
        Assert.Equal(track.GpsFixes[^1].Time, stored[1].Start);
        Assert.Equal(
            (StayKind.LaidUp, ValueSource.Owner, false),
            (
                stored[1].StayKind!.Value,
                stored[1].StayKindSource!.Value,
                stored[1].PublicVisible
            )
        );
    }

    [Fact]
    public async Task ALongCheckpointedLegEndingAtTheLastGpsFixGetsItsStayFromTheQueuedRun()
    {
        (SyntheticTrack track, Segment leg) = await LongLegAsync();

        await MarkAsync(leg);

        await AssertMarkedAsync(track);
    }

    [Fact]
    public async Task ALongCheckpointedLegIsClosedByAReprocessWithTheMark()
    {
        (SyntheticTrack track, Segment leg) = await LongLegAsync();
        Assert.True(
            (
                await new OwnerLegEnd(_segments).SetAsync(
                    Vessels.Nasha,
                    leg.Id,
                    true,
                    None
                )
            ).IsSuccess
        );

        Assert.True((await RunAsync(reprocess: true)).IsSuccess);

        await AssertMarkedAsync(track);
    }

    [Fact]
    public async Task ALongCheckpointedLegWithNewGpsFixesAfterTheMarkIsClosedAndFollowedByAStayAndALeg()
    {
        (SyntheticTrack track, Segment leg) = await LongLegAsync();
        Assert.True(
            (
                await new OwnerLegEnd(_segments).SetAsync(
                    Vessels.Nasha,
                    leg.Id,
                    true,
                    None
                )
            ).IsSuccess
        );
        int written = track.GpsFixes.Count;
        track.Silence(TimeSpan.FromDays(2)).Sail(120);
        await _gpsFixes.WriteAsync(track.GpsFixes.Skip(written).ToList(), None);

        Assert.True((await RunAsync()).IsSuccess);

        List<Segment> stored = await StoredAsync();
        Assert.Equal(
            [
                (SegmentKind.Leg, false),
                (SegmentKind.Stay, false),
                (SegmentKind.Leg, true),
            ],
            stored.Select(segment => (segment.Kind, segment.Open))
        );
    }

    [Fact]
    public async Task UndoOnALongCheckpointedMarkedLegReopensItWithNoStay()
    {
        (SyntheticTrack track, Segment leg) = await LongLegAsync();
        await MarkAsync(leg);

        Result<bool> undone = await new OwnerLegEnd(_segments).SetAsync(
            Vessels.Nasha,
            leg.Id,
            false,
            None
        );
        Assert.True(undone.Value);
        await RunAsync();

        Segment reopened = Assert.Single(await StoredAsync());
        Assert.Equal((SegmentKind.Leg, true), (reopened.Kind, reopened.Open));
        Assert.Null(reopened.OwnerEndAt);
    }

    [Fact]
    public async Task UndoClearsTheMarkDeletesTheStayAndReopensTheLeg()
    {
        Segment leg = await StartAsync(Underway());
        await MarkAsync(leg);

        Result<bool> undone = await new OwnerLegEnd(_segments).SetAsync(
            Vessels.Nasha,
            leg.Id,
            false,
            None
        );
        Assert.True(undone.Value);
        await RunAsync();
        await RunAsync(reprocess: true);

        Segment reopened = Assert.Single(await StoredAsync());
        Assert.Equal((SegmentKind.Leg, true), (reopened.Kind, reopened.Open));
        Assert.Null(reopened.OwnerEndAt);
    }

    [Fact]
    public async Task ARepeatedMarkOrUndoChangesNothing()
    {
        Segment leg = await StartAsync(Underway());
        OwnerLegEnd end = new(_segments);

        Assert.True(
            (await end.SetAsync(Vessels.Nasha, leg.Id, true, None)).Value
        );
        Assert.False(
            (await end.SetAsync(Vessels.Nasha, leg.Id, true, None)).Value
        );
        await RunAsync();
        Assert.False(
            (await end.SetAsync(Vessels.Nasha, leg.Id, true, None)).Value
        );
        Assert.True(
            (await end.SetAsync(Vessels.Nasha, leg.Id, false, None)).Value
        );
        Assert.False(
            (await end.SetAsync(Vessels.Nasha, leg.Id, false, None)).Value
        );
    }

    [Fact]
    public async Task ALegThatIsNotTheNewestOrIsAlreadyClosedOrUnknownIsRefused()
    {
        SyntheticTrack track = new SyntheticTrack()
            .Start()
            .Sail(120)
            .Stay(60 * 30, stepMinutes: 60)
            .Sail(120)
            .Stay(30);
        await _gpsFixes.WriteAsync(track.GpsFixes, None);
        Assert.True((await RunAsync()).IsSuccess);
        List<Segment> stored = await StoredAsync();
        Segment first = stored.First(segment =>
            segment.Kind == SegmentKind.Leg
        );
        OwnerLegEnd end = new(_segments);

        Result<bool> notNewest = await end.SetAsync(
            Vessels.Nasha,
            first.Id,
            true,
            None
        );
        Result<bool> unknown = await end.SetAsync(
            Vessels.Nasha,
            Segment.IdOf(
                Vessels.Nasha,
                SegmentKind.Leg,
                SyntheticTrack.Origin.AddYears(5)
            ),
            true,
            None
        );
        Result<bool> stay = await end.SetAsync(
            Vessels.Nasha,
            stored.First(segment => segment.Kind == SegmentKind.Stay).Id,
            true,
            None
        );

        Assert.Equal(OwnerLegEnd.NotNewestMessage, notNewest.Error!.Message);
        Assert.Equal(ErrorKind.NotFound, unknown.Error!.Kind);
        Assert.Equal(ErrorKind.NotFound, stay.Error!.Kind);
        Assert.All(await StoredAsync(), segment =>
            Assert.Null(segment.OwnerEndAt)
        );
    }
}

public sealed class OwnerEndStoreFacts
{
    private static CancellationToken None => CancellationToken.None;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheMarkIsSetClearedAndKeptByAnUpsertAndRefreshInBothStores(
        bool cosmos
    )
    {
        ISegmentStore store = cosmos
            ? new CosmosSegmentStore(new FakeLogbookDocuments())
            : new InMemorySegmentStore();
        Segment leg = SegmentStoreContract.Make(5);
        Segment stay = SegmentStoreContract.Make(0, SegmentKind.Stay);
        await store.UpsertAsync(Vessels.Nasha, [stay, leg], None);
        DateTimeOffset mark = leg.End;

        Assert.True(
            (
                await store.SetOwnerEndAsync(Vessels.Nasha, leg.Id, mark, None)
            ).Value
        );
        Assert.False(
            (
                await store.SetOwnerEndAsync(Vessels.Nasha, leg.Id, mark, None)
            ).Value
        );
        await store.UpsertAsync(Vessels.Nasha, [leg], None);
        await store.UpsertAsync(
            Vessels.Nasha,
            [leg],
            new SegmentUpsertOptions { RefreshDerived = true },
            None
        );
        Assert.Equal(
            mark,
            (await store.ListVisibilityAsync(Vessels.Nasha, None))
                .Value.Single(item => item.Id == leg.Id)
                .OwnerEndAt
        );
        Assert.Equal(
            ErrorKind.NotFound,
            (await store.SetOwnerEndAsync(Vessels.Nasha, stay.Id, mark, None))
                .Error!
                .Kind
        );
        Assert.True(
            (
                await store.SetOwnerEndAsync(Vessels.Nasha, leg.Id, null, None)
            ).Value
        );
        Assert.Null(
            (await store.ListAsync(Vessels.Nasha, new SegmentRange(), None))
                .Value.Single(segment => segment.Id == leg.Id)
                .OwnerEndAt
        );
    }
}

public sealed class OwnerEndApiFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static readonly DateTimeOffset _now = new(
        2026,
        12,
        19,
        12,
        0,
        0,
        TimeSpan.Zero
    );

    private readonly InMemorySegmentStore _segments = new();

    private readonly InMemoryAuditLog _audit = new();

    private readonly InMemoryProcessRunStore _runs = new();

    private readonly Counter _cache = new();

    private readonly Counter _requests = new();

    private sealed class Counter : IPublicAnswerCache, IProcessRequests
    {
        public int Count { get; private set; }

        public void Clear() => Count++;

        public Task RequestAsync(
            string vesselId,
            int lateGpsFixes,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("The mark is not batched.");

        public Task RequestPressAsync(
            string vesselId,
            ProcessPress press,
            CancellationToken cancellationToken
        )
        {
            Assert.False(press.Reprocess, "A mark does not reprocess.");
            Count++;
            return Task.CompletedTask;
        }
    }

    private OwnerEndApi Api(IAuditLog? audit = null) =>
        new(
            new OwnerLegEnd(_segments),
            _cache,
            _requests,
            audit ?? _audit,
            new RunLock(
                _runs,
                new InMemoryAuditLog(),
                new FixedTimeProvider(_now)
            ),
            new RoleGuard(),
            new FixedTimeProvider(_now)
        );

    private async Task<Segment> SeedOpenLegAsync()
    {
        Segment leg = SegmentStoreContract.Make(5) with { Open = true };
        await _segments.UpsertAsync(Vessels.Nasha, [leg], None);
        return leg;
    }

    [Theory]
    [InlineData(LogbookCaller.Guest, ErrorKind.NotFound)]
    [InlineData(LogbookCaller.Lookout, ErrorKind.NotFound)]
    [InlineData(LogbookCaller.Crew, ErrorKind.NotFound)]
    [InlineData(LogbookCaller.Editor, ErrorKind.NotFound)]
    [InlineData(LogbookCaller.Anonymous, ErrorKind.Forbidden)]
    public async Task ARoleBelowOwnerIsToldNotFoundAnAnonymousCallerForbiddenAndNothingChanges(
        LogbookCaller caller,
        ErrorKind expected
    )
    {
        Segment leg = await SeedOpenLegAsync();

        Result<OwnerEndResponse> access = await Api()
            .SetAsync(LogbookApiFixture.As(caller), leg.Id, null, None);
        Result<OwnerEndResponse> withBody = await Api()
            .SetAsync(
                LogbookApiFixture.As(caller),
                leg.Id,
                new OwnerEndRequest(true),
                None
            );

        Assert.Equal(expected, access.Error!.Kind);
        Assert.Equal(expected, withBody.Error!.Kind);
        Assert.Equal(
            expected == ErrorKind.NotFound,
            Api().CheckAccess(LogbookApiFixture.As(caller)).Error!.Kind
                == ErrorKind.NotFound
        );
        Assert.Null(
            (await _segments.ListAsync(Vessels.Nasha, new SegmentRange(), None))
                .Value.Single()
                .OwnerEndAt
        );
        Assert.Empty(_audit.Entries);
        Assert.Equal(0, _requests.Count);
    }

    [Fact]
    public async Task TheOwnerEndsTheLegWhichIsAuditedByFieldNameOnlyAndAsksForARun()
    {
        Segment leg = await SeedOpenLegAsync();

        Result<OwnerEndResponse> ended = await Api()
            .SetAsync(
                LogbookApiFixture.Owner,
                leg.Id,
                new OwnerEndRequest(true),
                None
            );
        Result<OwnerEndResponse> again = await Api()
            .SetAsync(
                LogbookApiFixture.Owner,
                leg.Id,
                new OwnerEndRequest(true),
                None
            );

        Assert.True(ended.Value.Ended);
        Assert.True(again.IsSuccess);
        Assert.NotNull(
            (await _segments.ListAsync(Vessels.Nasha, new SegmentRange(), None))
                .Value.Single()
                .OwnerEndAt
        );
        Assert.Equal(2, _audit.Entries.Count);
        AuditEntry entry = _audit.Entries[0];
        Assert.Equal(AuditActions.TrackingLegEnd, entry.Action);
        Assert.Equal(["ended"], entry.ChangedFields);
        Assert.Equal(2, _requests.Count);
    }

    [Fact]
    public async Task ABodyWithoutTheFlagIsRefusedAndAnUnknownOrOverlongIdIsNotFound()
    {
        Segment leg = await SeedOpenLegAsync();

        Result<OwnerEndResponse> empty = await Api()
            .SetAsync(
                LogbookApiFixture.Owner,
                leg.Id,
                new OwnerEndRequest(null),
                None
            );
        Result<OwnerEndResponse> long_ = await Api()
            .SetAsync(
                LogbookApiFixture.Owner,
                new string('x', OwnerEndRoutes.MaxSegmentIdLength + 1),
                new OwnerEndRequest(true),
                None
            );

        Assert.Equal(ErrorKind.Validation, empty.Error!.Kind);
        Assert.Equal(ErrorKind.NotFound, long_.Error!.Kind);
        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task ARunHoldingTheLockAnswersBusyAndChangesNothing()
    {
        Segment leg = await SeedOpenLegAsync();
        await _runs.TryWriteAsync(
            Vessels.Nasha,
            new TrackingRun(Vessels.Nasha, ProcessRunState.Running)
            {
                StartedAt = _now.AddMinutes(-1),
                LeaseUntil = _now.AddMinutes(5),
            },
            null,
            None
        );

        Result<OwnerEndResponse> refused = await Api()
            .SetAsync(
                LogbookApiFixture.Owner,
                leg.Id,
                new OwnerEndRequest(true),
                None
            );

        Assert.Equal(ErrorKind.Busy, refused.Error!.Kind);
        Assert.Null(
            (await _segments.ListAsync(Vessels.Nasha, new SegmentRange(), None))
                .Value.Single()
                .OwnerEndAt
        );
        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task ARefusedCallLeavesNoAuditEntryAndFreesTheLockForTheNextCall()
    {
        Segment leg = await SeedOpenLegAsync();
        Segment stay = SegmentStoreContract.Make(0, SegmentKind.Stay);
        await _segments.UpsertAsync(Vessels.Nasha, [stay], None);
        OwnerEndApi api = Api();

        Result<OwnerEndResponse> onStay = await api.SetAsync(
            LogbookApiFixture.Owner,
            stay.Id,
            new OwnerEndRequest(true),
            None
        );
        Result<OwnerEndResponse> unknown = await api.SetAsync(
            LogbookApiFixture.Owner,
            "segment:nasha:leg:none",
            new OwnerEndRequest(true),
            None
        );
        Assert.True(onStay.IsFailure);
        Assert.True(unknown.IsFailure);
        Assert.Empty(_audit.Entries);

        // The same frozen clock: the lock was released, so this is not Busy.
        Result<OwnerEndResponse> next = await api.SetAsync(
            LogbookApiFixture.Owner,
            leg.Id,
            new OwnerEndRequest(true),
            None
        );
        Assert.True(next.IsSuccess);
        AuditEntry entry = Assert.Single(_audit.Entries);
        Assert.Equal(AuditActions.TrackingLegEnd, entry.Action);
        Assert.Equal(["ended"], entry.ChangedFields);
    }

    [Fact]
    public async Task AFailedAuditAppendAfterTheChangeFailsLoudly()
    {
        Segment leg = await SeedOpenLegAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Api(new ThrowingAuditLog())
                .SetAsync(
                    LogbookApiFixture.Owner,
                    leg.Id,
                    new OwnerEndRequest(true),
                    None
                )
        );

        Assert.NotNull(
            (await _segments.ListAsync(Vessels.Nasha, new SegmentRange(), None))
                .Value.Single()
                .OwnerEndAt
        );
    }

    [Fact]
    public async Task AClosedLegIsRefusedWithPlainWords()
    {
        Segment leg = SegmentStoreContract.Make(5) with { Open = false };
        await _segments.UpsertAsync(Vessels.Nasha, [leg], None);

        Result<OwnerEndResponse> refused = await Api()
            .SetAsync(
                LogbookApiFixture.Owner,
                leg.Id,
                new OwnerEndRequest(true),
                None
            );

        Assert.Equal(OwnerLegEnd.NotOpenMessage, refused.Error!.Message);
    }
}
