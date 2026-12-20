/*
 * Module Name
 *
 *      ReprocessFaultMatrixFacts.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-processing.md section 5.4
 *      docs/architecture/tracking/gps-fix-privacy.md section 9
 *
 * Abstract
 *
 *      A Reprocess writes the new segments first and removes the stale ones
 *      after, so a failure at any store call never empties the store or shows
 *      a hidden Leg.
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
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Logbook;
using NashaLib.Settings;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public sealed class ReprocessFaultMatrixFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static List<GpsFix> Track() =>
        new SyntheticTrack()
            .Start()
            .Stay(840)
            .Sail(120)
            .Stay(1320)
            .Sail(200)
            .Stay(900)
            .Sail(120)
            .Stay(1320)
            .Sail(200)
            .Stay(900)
            .Sail(120)
            .Stay(1320)
            .Sail(200)
            .Stay(900)
            .GpsFixes;

    // Several segments: the Owner hid the first Leg and the second Stay and set
    // the first Stay's kind; a stale hidden Leg (an old start) overlaps the
    // first Leg and a stale visible one overlaps the second.
    private static async Task<(
        PassageLogRig Rig,
        List<Segment> Before
    )> SeedAsync()
    {
        PassageLogRig rig = new();
        await rig.WriteAsync(Track());
        await rig.ReprocessAsync();
        await rig.HideLegAsync(0);
        await rig.KindOfStayAsync(0, StayKind.Mooring);
        List<Segment> stays =
        [
            .. (await rig.StoredAsync()).Where(segment =>
                segment.Kind == SegmentKind.Stay
            ),
        ];
        await rig.Inner.SetPublicVisibleAsync(
            Vessels.Nasha,
            stays[1].Id,
            false,
            None
        );
        List<Segment> before = await rig.StoredAsync();
        List<Segment> legs =
        [
            .. before.Where(segment => segment.Kind == SegmentKind.Leg),
        ];
        await rig.Inner.UpsertAsync(
            Vessels.Nasha,
            [
                legs[0] with
                {
                    Start = legs[0].Start.AddMinutes(1),
                    PublicVisible = false,
                },
                legs[1] with
                {
                    Start = legs[1].Start.AddMinutes(2),
                },
            ],
            None
        );
        Assert.True(before.Count >= 6, before.Count.ToString());
        return (rig, before);
    }

    // The anonymous public answer, with a delay, a zone far from the track and
    // a tiny hold-back so that a visible passage is not trivially held back.
    private static PublicPassageSource PublicSource(
        IGpsFixStore gpsFixes,
        ISegmentStore segments,
        TimeProvider time
    ) =>
        new(
            gpsFixes,
            segments,
            new TestOptionsMonitor<PublicTrackingOptions>(
                new PublicTrackingOptions
                {
                    HoldBackNm = 0.01,
                    PrivacyZones =
                    [
                        new PrivacyZoneOptions
                        {
                            Name = "Far zone",
                            Lat = 40,
                            Lon = 40,
                            RadiusNm = 5,
                        },
                    ],
                }
            ),
            new TestOptionsMonitor<LifetimeStatsOptions>(
                new LifetimeStatsOptions
                {
                    Since = new DateTimeOffset(
                        2000,
                        1,
                        1,
                        0,
                        0,
                        0,
                        TimeSpan.Zero
                    ),
                }
            ),
            TestRules.Source(),
            new SettingsReader(new InMemorySettingsStore(), time),
            time
        );

    private static bool Overlaps(
        DateTimeOffset start,
        DateTimeOffset end,
        Segment other
    ) => start < other.End && other.Start < end;

    // What each reader gets after a fault, a retry or a takeover: the public
    // answer never holds a hidden Leg or Stay, and the Owner's answer shows
    // every hidden item as hidden and the Stay kind the Owner set.
    private static Task AssertAnswersAsync(
        PassageLogRig rig,
        List<Segment> before
    ) => AssertAnswersAsync(rig.GpsFixes, rig.Inner, rig.Time, before);

    private static async Task AssertAnswersAsync(
        IGpsFixStore gpsFixes,
        ISegmentStore segments,
        TimeProvider time,
        List<Segment> before
    )
    {
        List<Segment> hidden =
        [
            .. before.Where(segment => !segment.PublicVisible),
        ];
        Assert.NotEmpty(hidden);

        Result<PublicPassageSet> publicAnswer = await PublicSource(
                gpsFixes,
                segments,
                time
            )
            .GetAsync(Vessels.Nasha, None);
        Assert.True(publicAnswer.IsSuccess, publicAnswer.Error?.Message);
        foreach (Segment was in hidden.Where(h => h.Kind == SegmentKind.Leg))
        {
            Assert.DoesNotContain(publicAnswer.Value.Passages, passage =>
                Overlaps(passage.StartedAt, passage.EndedAt, was)
            );
        }

        foreach (Segment was in hidden.Where(h => h.Kind == SegmentKind.Stay))
        {
            Assert.DoesNotContain(publicAnswer.Value.Stays, stay =>
                Overlaps(stay.StartedAt, stay.EndedAt, was)
            );
        }

        SegmentsApi api = new(
            segments,
            gpsFixes,
            new TestOptionsMonitor<SegmentOptions>(new SegmentOptions()),
            new RoleGuard(),
            time,
            new Microsoft.Extensions.Logging.Testing.FakeLogger<SegmentsApi>()
        );
        Result<SegmentListResponse> owner = await api.GetSegmentsAsync(
            LogbookApiFixture.Owner,
            new SegmentsQuery(),
            None
        );
        Assert.True(owner.IsSuccess, owner.Error?.Message);
        foreach (SegmentResponse shown in owner.Value.Segments)
        {
            bool overlapsHiddenLeg = hidden.Any(h =>
                h.Kind == SegmentKind.Leg
                && shown.Kind == "Leg"
                && Overlaps(shown.Start, shown.End, h)
            );
            if (hidden.Any(h => h.Id == shown.Id) || overlapsHiddenLeg)
            {
                Assert.False(shown.PublicVisible, shown.Id);
            }
        }

        Segment mooring = before.First(segment =>
            segment.StayKindSource == ValueSource.Owner
        );
        SegmentResponse kept = Assert.Single(owner.Value.Segments, shown =>
            shown.Id == mooring.Id
        );
        Assert.Equal("Mooring", kept.StayKind);
        Assert.Equal("Owner", kept.StayKindSource);
    }

    // Every id the Owner hid is still hidden, a Leg over a hidden Leg is
    // hidden, and the Owner's Stay kind is kept: the stored flags are what the
    // public answer and the Owner's answer are built from.
    private static async Task AssertChoicesKeptAsync(
        PassageLogRig rig,
        List<Segment> before
    )
    {
        List<Segment> stored = await rig.StoredAsync();
        Assert.NotEmpty(stored);
        foreach (Segment was in before.Where(segment => !segment.PublicVisible))
        {
            foreach (
                Segment now in stored.Where(segment =>
                    segment.Id == was.Id
                    || (
                        segment.Kind == SegmentKind.Leg
                        && was.Kind == SegmentKind.Leg
                        && segment.Start < was.End
                        && was.Start < segment.End
                    )
                )
            )
            {
                Assert.False(now.PublicVisible, now.Id);
            }
        }

        Segment mooring = before.First(segment =>
            segment.StayKindSource == ValueSource.Owner
        );
        Segment kept = Assert.Single(stored, segment =>
            segment.Id == mooring.Id
        );
        Assert.Equal(StayKind.Mooring, kept.StayKind);
        Assert.Equal(ValueSource.Owner, kept.StayKindSource);
    }

    [Theory]
    [InlineData(StoreCall.ListVisibility, 0, 0, false)]
    [InlineData(StoreCall.Upsert, 0, 0, false)]
    [InlineData(StoreCall.Upsert, 1, 0, false)]
    [InlineData(StoreCall.Upsert, 3, 0, false)]
    [InlineData(StoreCall.Upsert, 4, 0, false)]
    [InlineData(StoreCall.Delete, 0, 0, false)]
    [InlineData(StoreCall.Delete, 1, 0, false)]
    [InlineData(StoreCall.Upsert, 0, 0, true)]
    [InlineData(StoreCall.Upsert, 1, 2, true)]
    [InlineData(StoreCall.Upsert, 0, 5, true)]
    [InlineData(StoreCall.Delete, 0, 0, true)]
    [InlineData(StoreCall.Delete, 1, 0, true)]
    public async Task AFaultAtAnyStoreCallOfAReprocessKeepsEveryHiddenItemAndTheKind(
        StoreCall call,
        int itemsThrough,
        int callsThrough,
        bool smallChunks
    )
    {
        (PassageLogRig rig, List<Segment> before) = await SeedAsync();
        rig.Segments.FaultOn = call;
        rig.Segments.FaultAfterItems = itemsThrough;
        rig.Segments.FaultSkipCalls = callsThrough;
        TimeSpan? chunk = smallChunks ? TimeSpan.FromHours(12) : null;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            rig.ReprocessAsync(chunk)
        );

        // The store holds the old set, or the new set with stale extras.
        await AssertChoicesKeptAsync(rig, before);
        await AssertAnswersAsync(rig, before);
        Assert.True((await rig.StoredAsync()).Count >= before.Count);

        // What the queue runs next: a plain Process, then the takeover's
        // Reprocess with the request still set.
        await rig.ProcessAsync();
        await AssertChoicesKeptAsync(rig, before);
        await AssertAnswersAsync(rig, before);
        await rig.ReprocessAsync(chunk);
        await AssertChoicesKeptAsync(rig, before);
        await AssertAnswersAsync(rig, before);
        Assert.Equal(
            before.Select(segment => segment.Id),
            (await rig.StoredAsync()).Select(segment => segment.Id)
        );
    }

    [Fact]
    public async Task ThePublicAnswerIsNotTriviallyEmptyWithNothingHiddenAndShowsOnlyTheVisibleLegsWithOneHidden()
    {
        PassageLogRig open = new();
        await open.WriteAsync(Track());
        await open.ReprocessAsync();
        Result<PublicPassageSet> all = await PublicSource(
                open.GpsFixes,
                open.Inner,
                open.Time
            )
            .GetAsync(Vessels.Nasha, None);

        (PassageLogRig rig, List<Segment> before) = await SeedAsync();
        Result<PublicPassageSet> some = await PublicSource(
                rig.GpsFixes,
                rig.Inner,
                rig.Time
            )
            .GetAsync(Vessels.Nasha, None);

        Assert.NotEmpty(all.Value.Passages);
        Assert.NotEmpty(some.Value.Passages);
        Assert.NotEmpty(all.Value.Stays);
        Segment hiddenLeg = before.First(segment =>
            segment.Kind == SegmentKind.Leg && !segment.PublicVisible
        );
        Assert.Contains(all.Value.Passages, passage =>
            Overlaps(passage.StartedAt, passage.EndedAt, hiddenLeg)
        );
        Assert.DoesNotContain(some.Value.Passages, passage =>
            Overlaps(passage.StartedAt, passage.EndedAt, hiddenLeg)
        );
        Assert.True(some.Value.Stays.Count <= all.Value.Stays.Count);
        Assert.NotEmpty(before);
    }

    [Fact]
    public async Task AHostDeathMidReprocessWithTheRequestStillSetIsTakenOverByAReprocessThatKeepsEveryHiddenItem()
    {
        RecordingSegmentStore? faulty = null;
        ProcessHarness harness = new(wrapSegments: store =>
            faulty = new RecordingSegmentStore((InMemorySegmentStore)store)
        );
        List<GpsFix> all = Track();
        await harness.GpsFixes.WriteAsync(all, None);
        Assert.True(
            (
                await harness.Runner.RunAsync(
                    Vessels.Nasha,
                    harness.Request(),
                    None
                )
            ).IsSuccess
        );
        List<Segment> stored =
        [
            .. (
                await harness.Segments.ListAsync(
                    Vessels.Nasha,
                    new SegmentRange(),
                    None
                )
            ).Value,
        ];
        Segment leg = stored.First(segment => segment.Kind == SegmentKind.Leg);
        Segment stay = stored
            .Where(segment => segment.Kind == SegmentKind.Stay)
            .ElementAt(1);
        Segment moored = stored.First(segment =>
            segment.Kind == SegmentKind.Stay
        );
        await harness.Segments.SetPublicVisibleAsync(
            Vessels.Nasha,
            leg.Id,
            false,
            None
        );
        await harness.Segments.SetPublicVisibleAsync(
            Vessels.Nasha,
            stay.Id,
            false,
            None
        );
        await harness.Segments.SetStayKindAsync(
            Vessels.Nasha,
            moored.Id,
            StayKind.Mooring,
            None
        );
        List<Segment> before =
        [
            .. (
                await harness.Segments.ListAsync(
                    Vessels.Nasha,
                    new SegmentRange(),
                    None
                )
            ).Value,
        ];

        // The host dies in the middle of the Reprocess's upsert: no release.
        faulty!.FaultOn = StoreCall.Upsert;
        faulty.FaultAfterItems = 2;
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            harness.PassageLog.RunAsync(
                new SegmentRunRequest(Vessels.Nasha)
                {
                    Apply = true,
                    Reprocess = true,
                    ConfirmHiddenLoss = true,
                },
                None
            )
        );
        await harness.RunStore.TryWriteAsync(
            Vessels.Nasha,
            new TrackingRun(Vessels.Nasha, ProcessRunState.Running)
            {
                StartedAt = ProcessHarness.Now.AddMinutes(-30),
                LeaseUntil = ProcessHarness.Now.AddMinutes(-1),
                ReprocessRequested = true,
                ReprocessConfirmHidden = true,
                RequestedBy = "owner-1",
            },
            (await harness.RunStore.GetAsync(Vessels.Nasha, None)).Value?.ETag,
            None
        );
        await AssertAnswersAsync(
            harness.GpsFixReads,
            harness.Segments,
            harness.Time,
            before
        );

        // The takeover runs the Reprocess from the record.
        await harness.Handler.HandleAsync(Vessels.Nasha, 1, None);

        TrackingRun record = (
            await harness.RunStore.GetAsync(Vessels.Nasha, None)
        )
            .Value!
            .Run;
        Assert.Equal(ProcessRunState.Idle, record.State);
        Assert.False(record.ReprocessRequested);
        Assert.Equal(ProcessRunStatus.Done, record.LastSummary!.Status);
        await AssertAnswersAsync(
            harness.GpsFixReads,
            harness.Segments,
            harness.Time,
            before
        );
    }

    [Fact]
    public async Task HideAndStayKindAreRefusedWhileARunHoldsTheLockAndTheAnswersStayAsTheyWere()
    {
        (PassageLogRig rig, List<Segment> before) = await SeedAsync();
        InMemoryProcessRunStore runs = new();
        await runs.TryWriteAsync(
            Vessels.Nasha,
            new TrackingRun(Vessels.Nasha, ProcessRunState.Running)
            {
                StartedAt = rig.Time.GetUtcNow(),
                LeaseUntil = rig.Time.GetUtcNow().AddMinutes(5),
            },
            null,
            None
        );
        RunLock guard = new(runs, new InMemoryAuditLog(), rig.Time);
        InMemoryAuditLog audit = new();
        PassageVisibilityApi hide = new(
            rig.Inner,
            new NoCache(),
            audit,
            guard,
            new RoleGuard(),
            rig.Time
        );
        Segment visibleLeg = before.Last(segment =>
            segment.Kind == SegmentKind.Leg && segment.PublicVisible
        );
        List<Segment> storedBefore = await rig.StoredAsync();

        Result<PassageVisibilityResponse> refused = await hide.SetAsync(
            LogbookApiFixture.Owner,
            visibleLeg.Id,
            new PassageVisibilityRequest(false),
            None
        );

        Assert.Equal(ErrorKind.Busy, refused.Error!.Kind);
        Assert.Equal(storedBefore, await rig.StoredAsync());
        await AssertAnswersAsync(rig, before);
    }

    private sealed class NoCache : IPublicAnswerCache
    {
        public void Clear() { }
    }

    [Fact]
    public async Task ASuccessfulReprocessRemovesTheStaleSegmentsByIdAndKeepsTheChoices()
    {
        (PassageLogRig rig, List<Segment> before) = await SeedAsync();
        Assert.Equal(before.Count + 2, (await rig.StoredAsync()).Count);

        await rig.ReprocessAsync();

        Assert.Equal(before, await rig.StoredAsync());
        Assert.Equal(2, rig.Segments.Deleted.Count);
    }

    [Fact]
    public async Task AReprocessNeverCallsADeleteBeforeItsUpsertAndNeverEmptiesTheStore()
    {
        (PassageLogRig rig, List<Segment> before) = await SeedAsync();
        int storedBefore = (await rig.StoredAsync()).Count;
        rig.Segments.Forget();
        rig.Segments.FaultOn = StoreCall.Delete;
        rig.Segments.FaultAfterItems = 0;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            rig.ReprocessAsync()
        );

        Assert.Equal(before.Count, rig.Segments.Upserted.Count);
        Assert.Equal(storedBefore, (await rig.StoredAsync()).Count);
    }

    [Fact]
    public async Task ALegWithTheIdOfAStoredVisibleLegThatOverlapsAHiddenLegEndsHiddenByTheUpsertAlone()
    {
        PassageLogRig rig = new();
        await rig.WriteAsync(Track());
        await rig.ReprocessAsync();
        Segment leg = (await rig.StoredAsync()).First(segment =>
            segment.Kind == SegmentKind.Leg
        );
        Assert.True(leg.PublicVisible);
        await rig.Inner.UpsertAsync(
            Vessels.Nasha,
            [
                leg with
                {
                    Start = leg.Start.AddMinutes(1),
                    PublicVisible = false,
                },
            ],
            None
        );
        rig.Segments.Forget();

        await rig.ReprocessAsync();

        Segment reprocessed = Assert.Single(await rig.StoredAsync(), segment =>
            segment.Id == leg.Id
        );
        Assert.False(reprocessed.PublicVisible);
        Assert.Equal(0, rig.Segments.SetVisibleCalls);
    }

    [Fact]
    public async Task ADeleteThatFailsFailsTheRunAndTheOldSetIsIntact()
    {
        FakeLogbookDocuments documents = new();
        (PassageLogProcessor processor, CosmosSegmentStore store, _) =
            await CosmosRigAsync(documents);
        List<string> before = await IdsAsync(documents);
        await AddUnreadableAsync(documents, "stale-old-shape", null);
        documents.DeleteStatus = DocumentStatus.PreconditionFailed;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ReprocessAsync(processor)
        );

        Assert.Equal(before.Count + 1, documents.Count);
    }

    [Fact]
    public async Task AnUnreadableDocumentIsRemovedByIdAndOneWithTheIdOfANewSegmentIsReplaced()
    {
        FakeLogbookDocuments documents = new();
        (PassageLogProcessor processor, CosmosSegmentStore store, _) =
            await CosmosRigAsync(documents);
        List<string> expected = await IdsAsync(documents);
        await AddUnreadableAsync(documents, "stale-old-shape", null);
        await AddUnreadableAsync(documents, null, expected[0]);

        Result<SegmentsRun> ran = await ReprocessAsync(processor);

        Assert.True(ran.IsSuccess, ran.Error?.Message);
        Assert.Equal(expected, await IdsAsync(documents));
        Assert.Equal(
            expected.Count,
            (await store.ListAsync(Vessels.Nasha, new SegmentRange(), None))
                .Value
                .Count
        );
    }

    [Fact]
    public async Task ADocumentWithNoReadableSpanIsKeptUnlessItsIdIsANewSegments()
    {
        FakeLogbookDocuments documents = new();
        (PassageLogProcessor processor, _, _) = await CosmosRigAsync(documents);
        List<string> expected = await IdsAsync(documents);
        await AddUnreadableAsync(documents, "no-span-old-shape", null);
        StoredDocument copy = (
            await documents.ReadAsync(Vessels.Nasha, "no-span-old-shape", None)
        )!;
        JsonObject spanless = (JsonObject)copy.Body.DeepClone();
        spanless.Remove("start");
        spanless.Remove("end");
        await documents.ReplaceAsync(Vessels.Nasha, spanless, copy.ETag, None);
        await AddUnreadableAsync(documents, null, expected[0]);
        StoredDocument same = (
            await documents.ReadAsync(Vessels.Nasha, expected[0], None)
        )!;
        JsonObject sameSpanless = (JsonObject)same.Body.DeepClone();
        sameSpanless.Remove("start");
        sameSpanless.Remove("end");
        await documents.ReplaceAsync(
            Vessels.Nasha,
            sameSpanless,
            same.ETag,
            None
        );

        Result<SegmentsRun> ran = await ReprocessAsync(processor);

        Assert.True(ran.IsSuccess, ran.Error?.Message);
        List<string> after = await IdsAsync(documents);
        Assert.Contains("no-span-old-shape", after);
        Assert.Equal(expected.Count + 1, after.Count);
        Assert.Contains(expected[0], after);
    }

    private static Task<Result<SegmentsRun>> ReprocessAsync(
        PassageLogProcessor processor
    ) =>
        processor.RunAsync(
            new SegmentRunRequest(Vessels.Nasha)
            {
                Apply = true,
                Reprocess = true,
                ConfirmHiddenLoss = true,
            },
            None
        );

    private static async Task<(
        PassageLogProcessor Processor,
        CosmosSegmentStore Store,
        InMemoryGpsFixStore GpsFixes
    )> CosmosRigAsync(FakeLogbookDocuments documents)
    {
        FakeTimeProvider time = new(
            new DateTimeOffset(2031, 6, 1, 0, 0, 0, TimeSpan.Zero)
        );
        InMemoryGpsFixStore gpsFixes = new();
        await gpsFixes.WriteAsync(Track(), None);
        CosmosSegmentStore store = new(documents);
        PassageLogProcessor processor = new(
            gpsFixes,
            store,
            new LegStaySplitter(FakeZones.Always("UTC")),
            NoPositionCountries.Instance,
            new InMemoryAuditLog(),
            TestRules.Source(null, "UTC"),
            new SettingsReader(new InMemorySettingsStore(), time),
            time
        );
        Result<SegmentsRun> ran = await ReprocessAsync(processor);
        Assert.True(ran.IsSuccess, ran.Error?.Message);
        return (processor, store, gpsFixes);
    }

    private static async Task<List<string>> IdsAsync(
        FakeLogbookDocuments documents
    ) =>
        [
            .. (
                await documents.QueryAsync(
                    Vessels.Nasha,
                    new LogbookQuery(LogbookQueryKind.Segments),
                    None
                )
            )
                .Select(document => document.Body["id"]!.ToString())
                .Order(StringComparer.Ordinal),
        ];

    // Breaks one stored document so it cannot be read: a new id (copied from
    // the first one), or the id of an existing one (replaced in place).
    private static async Task AddUnreadableAsync(
        FakeLogbookDocuments documents,
        string? newId,
        string? existingId
    )
    {
        string source = existingId ?? (await IdsAsync(documents))[0];
        StoredDocument stored = (
            await documents.ReadAsync(Vessels.Nasha, source, None)
        )!;
        JsonObject broken = (JsonObject)stored.Body.DeepClone();
        broken.Remove("gpsFixes");
        if (existingId is null)
        {
            broken["id"] = newId;
            await documents.CreateAsync(Vessels.Nasha, broken, None);
        }
        else
        {
            await documents.ReplaceAsync(
                Vessels.Nasha,
                broken,
                stored.ETag,
                None
            );
        }
    }
}
