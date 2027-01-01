/*
 * Module Name
 *
 *      ReprocessAsProcessFacts.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-processing.md section 5.4
 *      docs/architecture/tracking/gps-fix-privacy.md section 9
 *
 * Abstract
 *
 *      A Reprocess is the ordinary chunked Process started at the oldest
 *      GPS fix, writing with RefreshDerived: it refreshes what the run
 *      derives and never overwrites what the Owner set (the public flag, an
 *      Owner Stay kind, an Owner place). The stale ids are deleted once, at
 *      the end, from the listing taken at the start. Positions are synthetic.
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
using Microsoft.Extensions.Time.Testing;
using NashaLib.Common;
using NashaLib.Settings;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

// Runs a hook before one chosen call, counted over every method of the store:
// a hide or a Stay kind arriving at any moment of a run.
internal sealed class InjectingSegmentStore(ISegmentStore inner) : ISegmentStore
{
    public int Calls { get; set; }

    public int InjectAt { get; set; } = -1;

    public Func<Task>? Inject { get; set; }

    public Func<Task>? BeforeDelete { get; set; }

    private async Task TickAsync()
    {
        int call = Calls++;
        if (call == InjectAt && Inject is { } inject)
        {
            await inject();
        }
    }

    public async Task<Result<IReadOnlyList<Segment>>> ListAsync(
        string vesselId,
        SegmentRange range,
        CancellationToken cancellationToken
    )
    {
        await TickAsync();
        return await inner.ListAsync(vesselId, range, cancellationToken);
    }

    public async Task<Result<SegmentWriteCounts>> UpsertAsync(
        string vesselId,
        IReadOnlyList<Segment> segments,
        SegmentUpsertOptions options,
        CancellationToken cancellationToken
    )
    {
        await TickAsync();
        return await inner.UpsertAsync(
            vesselId,
            segments,
            options,
            cancellationToken
        );
    }

    public async Task<
        Result<IReadOnlyList<StoredLegVisibility>>
    > ListVisibilityAsync(string vesselId, CancellationToken cancellationToken)
    {
        await TickAsync();
        return await inner.ListVisibilityAsync(vesselId, cancellationToken);
    }

    public async Task<Result<bool>> SetPublicVisibleAsync(
        string vesselId,
        string segmentId,
        bool visible,
        CancellationToken cancellationToken
    )
    {
        await TickAsync();
        return await inner.SetPublicVisibleAsync(
            vesselId,
            segmentId,
            visible,
            cancellationToken
        );
    }

    public async Task<Result<bool>> SetOwnerEndAsync(
        string vesselId,
        string segmentId,
        DateTimeOffset? endedAt,
        CancellationToken cancellationToken
    )
    {
        await TickAsync();
        return await inner.SetOwnerEndAsync(
            vesselId,
            segmentId,
            endedAt,
            cancellationToken
        );
    }

    public async Task<Result<bool>> SetStayKindAsync(
        string vesselId,
        string segmentId,
        StayKind kind,
        CancellationToken cancellationToken
    )
    {
        await TickAsync();
        return await inner.SetStayKindAsync(
            vesselId,
            segmentId,
            kind,
            cancellationToken
        );
    }

    public async Task<Result<int>> DeleteAsync(
        string vesselId,
        IReadOnlyList<string> ids,
        CancellationToken cancellationToken
    )
    {
        await TickAsync();
        if (BeforeDelete is { } beforeDelete)
        {
            await beforeDelete();
        }

        return await inner.DeleteAsync(vesselId, ids, cancellationToken);
    }
}

public sealed class ReprocessAsProcessFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static readonly TimeSpan _twelve = TimeSpan.FromHours(12);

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
            .GpsFixes;

    private static async Task<List<Segment>> ReferenceAsync()
    {
        PassageLogRig reference = new();
        await reference.WriteAsync(Track());
        await reference.ReprocessAsync();
        return await reference.StoredAsync();
    }

    // The gate (a): the same segments whatever the chunk, with segments
    // already stored, and the same as a Process from an empty store.
    [Theory]
    [InlineData(1)]
    [InlineData(6)]
    [InlineData(24)]
    public async Task AReprocessInChunksGivesWhatOnePassGivesOverStoredSegments(
        int chunkHours
    )
    {
        List<Segment> expected = await ReferenceAsync();
        PassageLogRig rig = new();
        await rig.WriteAsync(Track());
        await rig.ProcessAsync();

        await rig.ReprocessAsync(TimeSpan.FromHours(chunkHours));

        Assert.Equal(expected, await rig.StoredAsync());
    }

    [Fact]
    public async Task AReprocessGivesWhatAChunkedProcessFromAnEmptyStoreGives()
    {
        PassageLogRig process = new();
        await process.WriteAsync(Track());
        await process.ProcessAsync(TimeSpan.FromHours(6));
        PassageLogRig reprocess = new();
        await reprocess.WriteAsync(Track());
        await reprocess.ReprocessAsync(TimeSpan.FromHours(6));

        Assert.Equal(
            await process.StoredAsync(),
            await reprocess.StoredAsync()
        );
    }

    [Fact]
    public async Task AReprocessReadsEveryGpsFixOnceAndDoesNotUseAStoredCheckpoint()
    {
        List<GpsFix> all = Track();
        PassageLogRig rig = new();
        await rig.WriteAsync(all);
        await rig.ProcessAsync();
        rig.GpsFixes.ResetCounts();

        SegmentsRun run = await rig.ReprocessAsync();

        Assert.Equal(all.Count, rig.GpsFixes.GpsFixesRead);
        Assert.Equal(all.Count, run.Split.GpsFixesRead);
    }

    // The gate (b): a rule change moves a Leg's start, so the old hidden Leg
    // has another id. It hides the new Leg in every chunk, and goes only at
    // the end.
    [Fact]
    public async Task AMovedStartHidesTheNewLegAcrossChunksAndTheStaleIdGoesOnlyAtTheEnd()
    {
        PassageLogRig rig = new();
        await rig.WriteAsync(Track());
        await rig.ReprocessAsync();
        Segment leg = (await rig.StoredAsync()).First(segment =>
            segment.Kind == SegmentKind.Leg
        );
        Segment stale = leg with
        {
            Start = leg.Start.AddMinutes(1),
            PublicVisible = false,
        };
        await rig.Inner.DeleteAsync(Vessels.Nasha, [leg.Id], None);
        await rig.Inner.UpsertAsync(Vessels.Nasha, [stale], None);
        rig.Segments.Forget();

        // Chunks shorter than the Leg: it is written in several of them.
        await rig.ReprocessAsync(TimeSpan.FromHours(1));

        List<Segment> stored = await rig.StoredAsync();
        Assert.False(
            Assert.Single(stored, segment => segment.Id == leg.Id).PublicVisible
        );
        Assert.DoesNotContain(stored, segment => segment.Id == stale.Id);
        Assert.True(rig.Segments.Order.Count(call => call == "U") > 3);
        Assert.Equal("D", rig.Segments.Order[^1]);
        Assert.Single(rig.Segments.Order, call => call == "D");

        // The stale id, and any provisional id this run wrote and then
        // moved on from; none of them is stored.
        Assert.Contains(stale.Id, rig.Segments.Deleted);
        Assert.DoesNotContain(stored, segment =>
            rig.Segments.Deleted.Contains(segment.Id)
        );
    }

    [Fact]
    public async Task AFailureInALaterChunkLeavesTheStaleIdsInPlaceAndNothingIsDeleted()
    {
        PassageLogRig rig = new();
        await rig.WriteAsync(Track());
        await rig.ReprocessAsync();
        Segment leg = (await rig.StoredAsync()).First(segment =>
            segment.Kind == SegmentKind.Leg
        );
        Segment stale = leg with
        {
            Start = leg.Start.AddMinutes(1),
            PublicVisible = false,
        };
        await rig.Inner.UpsertAsync(Vessels.Nasha, [stale], None);
        rig.Segments.Forget();
        rig.Segments.FaultOn = StoreCall.Upsert;
        rig.Segments.FaultSkipCalls = 2;
        rig.Segments.FaultAfterItems = 0;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            rig.ReprocessAsync(TimeSpan.FromHours(6))
        );

        Assert.Empty(rig.Segments.Deleted);
        Segment kept = Assert.Single(await rig.StoredAsync(), segment =>
            segment.Id == stale.Id
        );
        Assert.False(kept.PublicVisible);
    }

    // The gate (d): the Owner's Stay kind and place survive, what is derived
    // is refreshed.
    [Fact]
    public async Task TheOwnersKindAndPlaceSurviveAndTheDerivedCountryPlaceAndZonesAreRefreshed()
    {
        PassageLogRig rig = new(
            countries: FakeCountries.Always("AA", "Old detected")
        );
        await rig.WriteAsync(Track());
        await rig.ReprocessAsync();
        await rig.KindOfStayAsync(0, StayKind.Mooring);
        Segment named = (await rig.StoredAsync())
            .Where(segment => segment.Kind == SegmentKind.Stay)
            .ElementAt(1);
        await rig.Inner.DeleteAsync(Vessels.Nasha, [named.Id], None);
        await rig.Inner.UpsertAsync(
            Vessels.Nasha,
            [
                named with
                {
                    Place = "Owner name",
                    PlaceSource = ValueSource.Owner,
                },
            ],
            None
        );
        rig.UpgradeCountries(FakeCountries.Always("BB", "New detected"));

        await rig.ReprocessAsync(_twelve);

        List<Segment> stays =
        [
            .. (await rig.StoredAsync()).Where(segment =>
                segment.Kind == SegmentKind.Stay
            ),
        ];
        Assert.Equal(StayKind.Mooring, stays[0].StayKind);
        Assert.Equal(ValueSource.Owner, stays[0].StayKindSource);
        Assert.Equal("Owner name", stays[1].Place);
        Assert.Equal(ValueSource.Owner, stays[1].PlaceSource);
        Assert.Equal("New detected", stays[2].Place);
        Assert.Equal(ValueSource.Detected, stays[2].PlaceSource);
        Assert.All(stays, stay => Assert.Equal("BB", stay.Country));

        rig.Upgrade(FakeZones.Always("Europe/Paris"));
        await rig.ReprocessAsync(_twelve);

        List<Segment> again = await rig.StoredAsync();
        Assert.All(again, segment =>
            Assert.Equal("Europe/Paris", segment.StartTimeZone)
        );
        Segment mooring = again.Where(s => s.Kind == SegmentKind.Stay).First();
        Assert.Equal(ValueSource.Owner, mooring.StayKindSource);
        Segment owned = again
            .Where(s => s.Kind == SegmentKind.Stay)
            .ElementAt(1);
        Assert.Equal("Owner name", owned.Place);
    }

    // Loss confirmation: counted before anything is written, with chunks too.
    [Fact]
    public async Task ALossIsRefusedBeforeAnythingIsWrittenAndConfirmedItGoesAhead()
    {
        PassageLogRig rig = new();
        await rig.WriteAsync(Track());
        await rig.ReprocessAsync();
        await rig.HideLegAsync(0);
        Segment hidden = (await rig.StoredAsync()).First(segment =>
            segment.Kind == SegmentKind.Leg
        );
        Segment moved = hidden with
        {
            Start = hidden.Start.AddMinutes(1),
            PublicVisible = false,
        };
        await rig.Inner.DeleteAsync(Vessels.Nasha, [hidden.Id], None);
        await rig.Inner.UpsertAsync(Vessels.Nasha, [moved], None);
        List<Segment> before = await rig.StoredAsync();
        rig.Segments.Forget();
        SegmentRunRequest ask = new(Vessels.Nasha)
        {
            Apply = true,
            Reprocess = true,
            ChunkSpan = TimeSpan.FromHours(6),
        };

        Result<SegmentsRun> refused = await rig.Processor.RunAsync(ask, None);

        Assert.Equal(ErrorKind.Validation, refused.Error!.Kind);
        Assert.Empty(rig.Segments.Order);
        Assert.Equal(before, await rig.StoredAsync());

        SegmentRunRequest dry = new(Vessels.Nasha) { Reprocess = true };
        SegmentsRun counted = (await rig.Processor.RunAsync(dry, None)).Value;
        Assert.Equal(1, counted.Loss.Passages);
        Assert.Equal(1, counted.Removed);
        Assert.False(counted.Applied);
        Assert.Equal(before, await rig.StoredAsync());

        SegmentRunRequest confirmed = new(Vessels.Nasha)
        {
            Apply = true,
            Reprocess = true,
            ChunkSpan = TimeSpan.FromHours(6),
            ConfirmHiddenLoss = true,
        };
        SegmentsRun done = (
            await rig.Processor.RunAsync(confirmed, None)
        ).Value;

        Assert.Equal(1, done.Loss.Passages);
        Assert.False(
            Assert
                .Single(await rig.StoredAsync(), segment =>
                    segment.Id == hidden.Id
                )
                .PublicVisible
        );
    }

    // Never delete outside the range covered: the database may hold only part
    // of the history (a TTL with an archive).
    private static async Task<(
        Segment Old,
        Segment Straddle,
        Segment After
    )> AddOutsideAsync(PassageLogRig rig)
    {
        Segment oldStay = SegmentStoreContract.Make(-400, SegmentKind.Stay) with
        {
            StayKind = StayKind.Mooring,
            StayKindSource = ValueSource.Owner,
            Place = "Owner name",
            PlaceSource = ValueSource.Owner,
            PublicVisible = false,
        };
        Segment oldLeg = SegmentStoreContract.Make(-300) with
        {
            PublicVisible = false,
        };
        Segment straddle = SegmentStoreContract.Make(-1, hours: 5) with
        {
            PublicVisible = false,
        };
        Segment after = SegmentStoreContract.Make(4000) with
        {
            PublicVisible = false,
        };
        await rig.Inner.UpsertAsync(
            Vessels.Nasha,
            [oldStay, oldLeg, straddle, after],
            None
        );
        return (oldStay, straddle, after);
    }

    [Fact]
    public async Task ASegmentOutsideTheRangeTheRunCoveredSurvivesWithWhatTheOwnerSet()
    {
        PassageLogRig rig = new();
        await rig.WriteAsync(Track());
        await rig.ReprocessAsync();
        Segment inRange = (await rig.StoredAsync()).First(segment =>
            segment.Kind == SegmentKind.Leg
        );
        Segment stale = inRange with { Start = inRange.Start.AddMinutes(1) };
        await rig.Inner.UpsertAsync(Vessels.Nasha, [stale], None);
        (Segment old, Segment straddle, Segment after) = await AddOutsideAsync(
            rig
        );
        rig.Segments.Forget();

        await rig.ReprocessAsync(_twelve);

        List<Segment> stored = await rig.StoredAsync();
        Assert.Contains(old, stored);
        Assert.Contains(straddle, stored);
        Assert.Contains(after, stored);
        Assert.DoesNotContain(stored, segment => segment.Id == stale.Id);
        Assert.Contains(stale.Id, rig.Segments.Deleted);
        Assert.DoesNotContain(old.Id, rig.Segments.Deleted);
        Assert.DoesNotContain(straddle.Id, rig.Segments.Deleted);
        Assert.DoesNotContain(after.Id, rig.Segments.Deleted);
        Assert.Single(rig.Segments.Order, call => call == "D");
    }

    [Fact]
    public async Task TheLossCountAndTheRemovedCountLeaveOutWhatLiesOutsideTheRange()
    {
        PassageLogRig rig = new();
        await rig.WriteAsync(Track());
        await rig.ReprocessAsync();
        await AddOutsideAsync(rig);
        List<Segment> before = await rig.StoredAsync();

        SegmentsRun dry = (
            await rig.Processor.RunAsync(
                new SegmentRunRequest(Vessels.Nasha) { Reprocess = true },
                None
            )
        ).Value;
        Result<SegmentsRun> applied = await rig.Processor.RunAsync(
            new SegmentRunRequest(Vessels.Nasha)
            {
                Apply = true,
                Reprocess = true,
            },
            None
        );

        Assert.Equal(0, dry.Loss.Total);
        Assert.Equal(0, dry.Removed);
        Assert.True(applied.IsSuccess, applied.Error?.Message);
        Assert.Equal(0, applied.Value.Removed);
        Assert.Equal(before, await rig.StoredAsync());
    }

    [Fact]
    public async Task AReprocessWithNothingTheOwnerSetNeedsNoConfirmation()
    {
        PassageLogRig rig = new();
        await rig.WriteAsync(Track());
        await rig.ReprocessAsync();

        Result<SegmentsRun> ran = await rig.Processor.RunAsync(
            new SegmentRunRequest(Vessels.Nasha)
            {
                Apply = true,
                Reprocess = true,
            },
            None
        );

        Assert.True(ran.IsSuccess, ran.Error?.Message);
    }

    // C-001: a hide and a Stay kind arriving at any moment of a Reprocess (the
    // lock makes it impossible, but if it ever happens it must survive).
    private sealed class RaceRig
    {
        public InMemoryGpsFixStore GpsFixes { get; } = new();

        public InMemorySegmentStore Inner { get; } = new();

        public InjectingSegmentStore Store { get; }

        public PassageLogProcessor Processor { get; }

        public string LegId { get; private set; } = string.Empty;

        public string StayId { get; private set; } = string.Empty;

        private RaceRig()
        {
            FakeTimeProvider time = new(
                new DateTimeOffset(2031, 6, 1, 0, 0, 0, TimeSpan.Zero)
            );
            Store = new InjectingSegmentStore(Inner);
            Processor = new PassageLogProcessor(
                GpsFixes,
                Store,
                new LegStaySplitter(FakeZones.Always("UTC")),
                NoPositionCountries.Instance,
                new InMemoryAuditLog(),
                TestRules.Source(null, "UTC"),
                new SettingsReader(new InMemorySettingsStore(), time),
                time
            );
        }

        public static async Task<RaceRig> CreateAsync()
        {
            RaceRig rig = new();
            await rig.GpsFixes.WriteAsync(Track(), None);
            Result<SegmentsRun> seeded = await rig.ReprocessAsync();
            Assert.True(seeded.IsSuccess, seeded.Error?.Message);
            List<Segment> stored =
            [
                .. (
                    await rig.Inner.ListAsync(
                        Vessels.Nasha,
                        new SegmentRange(),
                        None
                    )
                ).Value,
            ];
            rig.LegId = stored
                .Last(segment => segment.Kind == SegmentKind.Leg)
                .Id;
            rig.StayId = stored
                .First(segment => segment.Kind == SegmentKind.Stay)
                .Id;
            rig.Store.Calls = 0;
            return rig;
        }

        public Task<Result<SegmentsRun>> ReprocessAsync() =>
            Processor.RunAsync(
                new SegmentRunRequest(Vessels.Nasha)
                {
                    Apply = true,
                    Reprocess = true,
                    ConfirmHiddenLoss = true,
                    ChunkSpan = _twelve,
                },
                None
            );

        public async Task<List<Segment>> StoredAsync() =>
            [
                .. (
                    await Inner.ListAsync(
                        Vessels.Nasha,
                        new SegmentRange(),
                        None
                    )
                ).Value,
            ];
    }

    [Fact]
    public async Task AHideAndAStayKindMadeAtAnyStoreCallOfAReprocessSurviveIt()
    {
        RaceRig probe = await RaceRig.CreateAsync();
        Result<SegmentsRun> counted = await probe.ReprocessAsync();
        Assert.True(counted.IsSuccess, counted.Error?.Message);
        int calls = probe.Store.Calls;
        Assert.True(calls > 10, calls.ToString());

        for (int callIdx = 0; callIdx < calls; callIdx++)
        {
            RaceRig rig = await RaceRig.CreateAsync();
            rig.Store.InjectAt = callIdx;
            rig.Store.Inject = async () =>
            {
                await rig.Inner.SetPublicVisibleAsync(
                    Vessels.Nasha,
                    rig.LegId,
                    false,
                    None
                );
                await rig.Inner.SetStayKindAsync(
                    Vessels.Nasha,
                    rig.StayId,
                    StayKind.Mooring,
                    None
                );
            };

            Result<SegmentsRun> ran = await rig.ReprocessAsync();

            Assert.True(ran.IsSuccess, $"call {callIdx}: {ran.Error?.Message}");
            List<Segment> stored = await rig.StoredAsync();
            Segment leg = Assert.Single(stored, s => s.Id == rig.LegId);
            Segment stay = Assert.Single(stored, s => s.Id == rig.StayId);
            Assert.False(leg.PublicVisible, $"call {callIdx}");
            Assert.Equal(StayKind.Mooring, stay.StayKind);
            Assert.Equal(ValueSource.Owner, stay.StayKindSource);
        }
    }

    [Fact]
    public async Task AReprocessRunTwiceAfterAHostDeathChangesNothingTheSecondTime()
    {
        PassageLogRig rig = new();
        await rig.WriteAsync(Track());
        await rig.ReprocessAsync();
        await rig.HideLegAsync(1);
        await rig.KindOfStayAsync(1, StayKind.Mooring);
        List<Segment> before = await rig.StoredAsync();
        rig.Segments.FaultOn = StoreCall.Upsert;
        rig.Segments.FaultSkipCalls = 1;
        rig.Segments.FaultAfterItems = 1;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            rig.ReprocessAsync(_twelve)
        );
        await rig.ReprocessAsync(_twelve);
        List<Segment> once = await rig.StoredAsync();
        await rig.ReprocessAsync(_twelve);

        Assert.Equal(before, once);
        Assert.Equal(once, await rig.StoredAsync());
    }

    // C-011: the count of late GPS fixes failing after the writes does not
    // make a complete Reprocess a failed one.
    [Fact]
    public async Task AFailedLateCountAfterTheWritesIsReportedAndTheReprocessStaysDone()
    {
        ProcessHarness harness = new();
        await harness.GpsFixes.WriteAsync(Track(), None);
        harness.GpsFixReads.CountUpToError = Error.NotFound("the count");

        ProcessRunSummary summary = (
            await harness.Runner.RunAsync(
                Vessels.Nasha,
                new ProcessRunRequest("owner-1", ProcessRunSource.Button)
                {
                    Reprocess = true,
                },
                None
            )
        ).Value;

        Assert.Equal(ProcessRunStatus.Done, summary.Status);
        Assert.Equal(1, summary.Steps[0].Counts["lateDuringRun"]);
        Assert.NotEmpty(
            (
                await harness.Segments.ListAsync(
                    Vessels.Nasha,
                    new SegmentRange(),
                    None
                )
            ).Value
        );
    }

    [Fact]
    public async Task ARunThatCannotCountItsLateGpsFixesSaysSoOnTheRun()
    {
        ProcessHarness harness = new();
        await harness.GpsFixes.WriteAsync(Track(), None);
        harness.GpsFixReads.CountUpToError = Error.NotFound("the count");

        SegmentsRun run = (
            await harness.PassageLog.RunAsync(
                new SegmentRunRequest(Vessels.Nasha)
                {
                    Apply = true,
                    Reprocess = true,
                    ConfirmHiddenLoss = true,
                },
                None
            )
        ).Value;

        Assert.True(run.LateCheckFailed);
        Assert.Equal(1, run.LateDuringRun);
    }

    [Fact]
    public async Task ASegmentThisRunWroteAndNoLongerMakesIsRemovedWithTheStaleOnes()
    {
        Segment first = SegmentStoreContract.Make(0);
        Segment second = SegmentStoreContract.Make(3);
        Segment secondAsStay = SegmentStoreContract.Make(3, SegmentKind.Stay);
        Segment third = SegmentStoreContract.Make(6);
        ReprocessRun run = new([]);
        Chunk firstChunk = new(null, [], [], false, first.End);
        Chunk laterChunk = new(
            new RestartPoint(second.Start, first.End),
            [],
            [first],
            false,
            third.End
        );

        run.Took(Ran(first, second), firstChunk);
        run.Took(Ran(secondAsStay, third), laterChunk, first.End);

        Assert.True(run.Wrote(first.Id));
        Assert.True(run.Wrote(secondAsStay.Id));
        Assert.True(run.Wrote(third.Id));
        Assert.False(run.Wrote(second.Id));
        Assert.Equal([second.Id], run.SupersededIds);
        Assert.Equal(third.Id, run.Newest!.Id);
        Assert.Equal(secondAsStay.Id, run.Before!.Id);
    }

    private static SegmentsRun Ran(params Segment[] segments) =>
        new(
            new LegStaySplit([.. segments], 0, 0, 0, 0, 0, 0, 0, 0),
            new SegmentWriteCounts(0, 0, 0),
            0,
            true
        );
}
