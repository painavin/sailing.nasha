/*
 * Module Name
 *
 *      IncrementalPassageLogFacts.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-processing.md section 3.5
 *
 * Abstract
 *
 *      Processing what is unprocessed: an incremental run
 *      from the start of the current segment gives what a Reprocess gives,
 *      whatever the cut, in chunks or whole, and it reads and writes only its
 *      range. Positions are synthetic; the zone is fixed to UTC by a fake
 *      lookup so midnights are where the tracks say.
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

public enum StoreCall
{
    ListVisibility,
    Upsert,
    Delete,
}

// Records what the passage log reads and writes of the segments.
internal sealed class RecordingSegmentStore(InMemorySegmentStore inner)
    : ISegmentStore
{
    public List<string> Listed { get; } = [];

    public List<string> Upserted { get; } = [];

    public List<string> Deleted { get; } = [];

    // "U" for each upsert and "D" for each delete call, in order.
    public List<string> Order { get; } = [];

    public async Task<Result<IReadOnlyList<Segment>>> ListAsync(
        string vesselId,
        SegmentRange range,
        CancellationToken cancellationToken
    )
    {
        Result<IReadOnlyList<Segment>> listed = await inner.ListAsync(
            vesselId,
            range,
            cancellationToken
        );
        if (listed.IsSuccess)
        {
            Listed.AddRange(listed.Value.Select(segment => segment.Id));
        }

        return listed;
    }

    // A kill between the write and the rest of the run: the write stays, then
    // the run fails.
    public bool ThrowAfterNextUpsert { get; set; }

    // Runs right after each upsert: a test cancels the run there.
    public Action? AfterUpsert { get; set; }

    // A host killed inside a call: the first FaultAfterItems items of the next
    // upsert, delete or visibility listing go through, then the call throws.
    public StoreCall? FaultOn { get; set; }

    public int FaultAfterItems { get; set; }

    // Calls of the faulted kind that go through whole before the fault.
    public int FaultSkipCalls { get; set; }

    private bool Faults(StoreCall call)
    {
        if (FaultOn != call)
        {
            return false;
        }

        if (FaultSkipCalls > 0)
        {
            FaultSkipCalls--;
            return false;
        }

        return true;
    }

    public int Calls { get; private set; }

    public async Task<Result<SegmentWriteCounts>> UpsertAsync(
        string vesselId,
        IReadOnlyList<Segment> segments,
        SegmentUpsertOptions options,
        CancellationToken cancellationToken
    )
    {
        Calls++;
        Order.Add("U");
        if (Faults(StoreCall.Upsert))
        {
            FaultOn = null;
            await inner.UpsertAsync(
                vesselId,
                [.. segments.Take(FaultAfterItems)],
                options,
                cancellationToken
            );
            throw new InvalidOperationException("The host was killed.");
        }

        Upserted.AddRange(segments.Select(segment => segment.Id));
        Result<SegmentWriteCounts> written = await inner.UpsertAsync(
            vesselId,
            segments,
            options,
            cancellationToken
        );
        AfterUpsert?.Invoke();
        if (ThrowAfterNextUpsert)
        {
            ThrowAfterNextUpsert = false;
            throw new InvalidOperationException(
                "The run was killed after its write."
            );
        }

        return written;
    }

    public Task<Result<IReadOnlyList<StoredLegVisibility>>> ListVisibilityAsync(
        string vesselId,
        CancellationToken cancellationToken
    )
    {
        Calls++;
        if (FaultOn == StoreCall.ListVisibility)
        {
            FaultOn = null;
            throw new InvalidOperationException("The host was killed.");
        }

        return inner.ListVisibilityAsync(vesselId, cancellationToken);
    }

    public int SetVisibleCalls { get; private set; }

    public Task<Result<bool>> SetPublicVisibleAsync(
        string vesselId,
        string segmentId,
        bool visible,
        CancellationToken cancellationToken
    )
    {
        SetVisibleCalls++;
        return inner.SetPublicVisibleAsync(
            vesselId,
            segmentId,
            visible,
            cancellationToken
        );
    }

    public Task<Result<bool>> SetOwnerEndAsync(
        string vesselId,
        string segmentId,
        DateTimeOffset? endedAt,
        CancellationToken cancellationToken
    ) =>
        inner.SetOwnerEndAsync(vesselId, segmentId, endedAt, cancellationToken);

    public Task<Result<bool>> SetStayKindAsync(
        string vesselId,
        string segmentId,
        StayKind kind,
        CancellationToken cancellationToken
    ) => inner.SetStayKindAsync(vesselId, segmentId, kind, cancellationToken);

    public async Task<Result<int>> DeleteAsync(
        string vesselId,
        IReadOnlyList<string> ids,
        CancellationToken cancellationToken
    )
    {
        Calls++;
        Order.Add("D");
        if (Faults(StoreCall.Delete))
        {
            FaultOn = null;
            await inner.DeleteAsync(
                vesselId,
                [.. ids.Take(FaultAfterItems)],
                cancellationToken
            );
            throw new InvalidOperationException("The host was killed.");
        }

        Deleted.AddRange(ids);
        return await inner.DeleteAsync(vesselId, ids, cancellationToken);
    }

    public void Forget()
    {
        Listed.Clear();
        Upserted.Clear();
        Deleted.Clear();
        Order.Clear();
    }
}

internal sealed class PassageLogRig
{
    private static CancellationToken None => CancellationToken.None;

    private readonly InMemoryGpsFixStore _raw = new();

    private readonly SegmentOptions? _options;

    private readonly string _fallbackZone;

    private IPositionZones _zones;

    public PassageLogRig(
        SegmentOptions? options = null,
        IPositionZones? zones = null,
        string fallbackZone = "UTC",
        IPositionCountries? countries = null
    )
    {
        Time = new FakeTimeProvider(
            new DateTimeOffset(2031, 6, 1, 0, 0, 0, TimeSpan.Zero)
        );
        GpsFixes = new CountingGpsFixStore(_raw);
        Segments = new RecordingSegmentStore(Inner);
        _options = options;
        _fallbackZone = fallbackZone;
        _zones = zones ?? FakeZones.Always("UTC");
        Processor = ProcessorWith(_zones, countries);
    }

    public FakeTimeProvider Time { get; }

    public CountingGpsFixStore GpsFixes { get; }

    public InMemorySegmentStore Inner { get; } = new();

    public RecordingSegmentStore Segments { get; }

    public PassageLogProcessor Processor { get; private set; }

    // The same stores under another zone lookup, as after a package upgrade.
    public void Upgrade(IPositionZones zones)
    {
        _zones = zones;
        Processor = ProcessorWith(zones, null);
    }

    // The same stores under another country lookup, as after a new countries
    // file.
    public void UpgradeCountries(IPositionCountries countries) =>
        Processor = ProcessorWith(_zones, countries);

    private PassageLogProcessor ProcessorWith(
        IPositionZones zones,
        IPositionCountries? countries
    ) =>
        new(
            GpsFixes,
            Segments,
            new LegStaySplitter(zones),
            countries ?? NoPositionCountries.Instance,
            new InMemoryAuditLog(),
            TestRules.Source(_options, _fallbackZone),
            new SettingsReader(new InMemorySettingsStore(), Time),
            Time
        );

    // A refused batch (a made-up track that left the globe) would make a test
    // pass on nothing, so it fails the test.
    public async Task WriteAsync(IEnumerable<GpsFix> gpsFixes)
    {
        Result<GpsFixWriteCounts> written = await _raw.WriteAsync(
            [.. gpsFixes],
            None
        );
        Assert.True(written.IsSuccess, written.Error?.Message);
    }

    // Process positions: what is unprocessed, in chunks.
    public async Task<SegmentsRun> ProcessAsync(TimeSpan? chunk = null) =>
        (
            await Processor.RunAsync(
                new SegmentRunRequest(Vessels.Nasha)
                {
                    Apply = true,
                    ChunkSpan = chunk,
                },
                None
            )
        ).Value;

    public async Task<SegmentsRun> ReprocessAsync(TimeSpan? chunk = null) =>
        (
            await Processor.RunAsync(
                new SegmentRunRequest(Vessels.Nasha)
                {
                    Apply = true,
                    Reprocess = true,
                    ConfirmHiddenLoss = true,
                    ChunkSpan = chunk,
                },
                None
            )
        ).Value;

    // The checkpoint is an internal cache of the running totals, not a result:
    // comparisons leave it out.
    public async Task<List<Segment>> StoredAsync() =>
        [
            .. (await StoredWithCheckpointsAsync()).Select(segment =>
                segment with
                {
                    Checkpoint = null,
                }
            ),
        ];

    public async Task<List<Segment>> StoredWithCheckpointsAsync() =>
        [
            .. (
                await Inner.ListAsync(Vessels.Nasha, new SegmentRange(), None)
            ).Value,
        ];

    public async Task HideLegAsync(int legIdx)
    {
        List<Segment> legs =
        [
            .. (await StoredAsync()).Where(segment =>
                segment.Kind == SegmentKind.Leg
            ),
        ];
        if (legs.Count > 0)
        {
            await Inner.SetPublicVisibleAsync(
                Vessels.Nasha,
                legs[Math.Min(legIdx, legs.Count - 1)].Id,
                false,
                None
            );
        }
    }

    public async Task KindOfStayAsync(int stayIdx, StayKind kind)
    {
        List<Segment> stays =
        [
            .. (await StoredAsync()).Where(segment =>
                segment.Kind == SegmentKind.Stay
            ),
        ];
        if (stays.Count > 0)
        {
            await Inner.SetStayKindAsync(
                Vessels.Nasha,
                stays[Math.Min(stayIdx, stays.Count - 1)].Id,
                kind,
                None
            );
        }
    }
}

public sealed class IncrementalPassageLogFacts
{
    private static CancellationToken None => CancellationToken.None;

    // 0.05 m/s in knots: a boat at anchor.
    private const double StillKn = 0.05 * 3600 / 1852;

    private static SyntheticTrack Trip() =>
        new SyntheticTrack()
            .Start()
            .Stay(840)
            .Sail(120)
            .Stay(1320)
            .Sail(200)
            .Stay(900)
            .Sail(15)
            .Stay(60)
            .Sail(240)
            .Silence(TimeSpan.FromHours(3), 5000)
            .Sail(120)
            .Stay(1500);

    // A Stay of six hours, then a straight departure at 3 knots.
    private static List<GpsFix> Departure(int minutes) =>
        new SyntheticTrack()
            .Silence(TimeSpan.FromHours(9))
            .Start()
            .Stay(360, 1, 10, StillKn)
            .Sail(minutes, 3, 1)
            .GpsFixes;

    [Fact]
    public async Task ADepartureCutSevenToTenMinutesInMayLeaveTheStayEndAndLegStartLateUntilAReprocess()
    {
        // Known limit: the hysteresis moves the start back once confirmed, so a
        // live run whose data ends within MovingSpan of it can be a few minutes
        // late.
        List<GpsFix> all = Departure(40);
        PassageLogRig reference = new();
        await reference.WriteAsync(all);
        await reference.ReprocessAsync();
        List<Segment> expected = await reference.StoredAsync();
        TimeSpan movingSpan = new SegmentOptions().MovingSpan;
        bool differed = false;
        for (int cut = 362; cut <= 375; cut++)
        {
            PassageLogRig live = new();
            await live.WriteAsync(all.Take(cut));
            await live.ProcessAsync();
            await live.WriteAsync(all.Skip(cut));
            await live.ProcessAsync();
            List<Segment> liveSegments = await live.StoredAsync();
            differed |= !expected.SequenceEqual(liveSegments);
            Assert.True(
                liveSegments
                    .Last(segment => segment.Kind == SegmentKind.Leg)
                    .Start
                    - expected
                        .Last(segment => segment.Kind == SegmentKind.Leg)
                        .Start
                    <= movingSpan,
                $"cut {cut}"
            );

            await live.ReprocessAsync();
            Assert.Equal(expected, await live.StoredAsync());
        }

        Assert.True(
            differed,
            "No cut left the live run off; the test no longer documents the limit."
        );
    }

    [Fact]
    public async Task AnIncrementalRunEqualsAFullReprocessWithAGapAtTheBoundary()
    {
        // A night at anchor, 1 h 41 min of silence, then a fast GPS fix and a
        // departure (that GPS fix starts the Leg).
        SyntheticTrack track = new SyntheticTrack()
            .Start()
            .Stay(840)
            .Silence(TimeSpan.FromMinutes(101), moveNorthM: 100);
        int pingIdx = track.GpsFixes.Count;
        List<GpsFix> all = track
            .Ping(TimeSpan.Zero, sogKn: 3.2)
            .Sail(120)
            .GpsFixes;
        PassageLogRig reference = new();
        await reference.WriteAsync(all);
        await reference.ReprocessAsync();
        List<Segment> expected = await reference.StoredAsync();
        Assert.Equal(
            all[pingIdx].Time,
            expected.First(segment => segment.Kind == SegmentKind.Leg).Start
        );

        // Cut just before the gap, at the GPS fix after it, a few after, and
        // well past the moving time.
        foreach (
            int cut in new[]
            {
                pingIdx - 1,
                pingIdx,
                pingIdx + 1,
                pingIdx + 4,
                pingIdx + 20,
            }
        )
        {
            PassageLogRig live = new();
            await live.WriteAsync(all.Take(cut));
            await live.ProcessAsync();
            await live.WriteAsync(all.Skip(cut));
            await live.ProcessAsync();

            Assert.Equal(expected, await live.StoredAsync());
        }
    }

    [Fact]
    public async Task AHiddenLegWhoseStartMovesStaysHiddenAndTheStayKeepsItsKind()
    {
        List<GpsFix> all = Departure(90);
        for (int cut = 362; cut <= 372; cut++)
        {
            PassageLogRig rig = new();
            await rig.WriteAsync(all.Take(cut));
            await rig.ProcessAsync();
            await rig.KindOfStayAsync(0, StayKind.Anchor);
            await rig.HideLegAsync(int.MaxValue);
            bool hadLeg = (await rig.StoredAsync()).Any(segment =>
                segment.Kind == SegmentKind.Leg
            );
            await rig.WriteAsync(all.Skip(cut));

            await rig.ProcessAsync();

            List<Segment> stored = await rig.StoredAsync();
            Assert.Equal(
                StayKind.Anchor,
                stored
                    .First(segment => segment.Kind == SegmentKind.Stay)
                    .StayKind
            );
            if (hadLeg)
            {
                Assert.All(
                    stored.Where(segment => segment.Kind == SegmentKind.Leg),
                    leg => Assert.False(leg.PublicVisible, $"cut {cut}")
                );
            }
        }
    }

    private static List<GpsFix> OneLongLeg() =>
        new SyntheticTrack().Start().Sail(60 * 24 * 20, 5, 10).GpsFixes;

    [Fact]
    public async Task TheCheckpointResumesAnOpenLegAndIsNotUsedForAStay()
    {
        List<GpsFix> all = OneLongLeg();
        PassageLogRig rig = new();
        await rig.WriteAsync(all.Take(all.Count - 3));
        await rig.ProcessAsync();
        Segment before = (await rig.StoredWithCheckpointsAsync()).Single();
        Assert.NotNull(before.Checkpoint);
        await rig.WriteAsync(all.Skip(all.Count - 3));
        rig.GpsFixes.ResetCounts();

        await rig.ProcessAsync();

        Assert.True(
            rig.GpsFixes.GpsFixesRead <= 40,
            $"read {rig.GpsFixes.GpsFixesRead}"
        );
        Assert.Equal(all.Count, (await rig.StoredAsync()).Single().GpsFixes);

        // A Stay never has one.
        PassageLogRig stay = new();
        await stay.WriteAsync(
            new SyntheticTrack().Start().Sail(600, 5, 10).Stay(900, 10).GpsFixes
        );
        await stay.ProcessAsync();
        Assert.Null(
            (await stay.StoredWithCheckpointsAsync()).Last().Checkpoint
        );
    }

    [Fact]
    public async Task AnIncrementalRunReadsOnlyItsRangeAndWritesOnlyFromTheCurrentSegment()
    {
        List<GpsFix> all = new SyntheticTrack()
            .Start()
            .Stay(840)
            .Sail(120)
            .Stay(1320)
            .Sail(200)
            .Stay(900)
            .Sail(120)
            .Stay(1320)
            .Sail(200)
            .Stay(2000)
            .GpsFixes;
        List<GpsFix> added = [.. all.TakeLast(6)];
        PassageLogRig rig = new();
        await rig.WriteAsync(all.Take(all.Count - added.Count));
        await rig.ProcessAsync();
        List<Segment> before = await rig.StoredAsync();
        await rig.WriteAsync(added);
        rig.GpsFixes.ResetCounts();
        rig.Segments.Forget();

        SegmentsRun run = await rig.ProcessAsync();

        Assert.InRange(rig.GpsFixes.GpsFixesRead, 1, all.Count / 2);
        List<Segment> after = await rig.StoredAsync();
        string firstId = before[0].Id;
        Assert.DoesNotContain(firstId, rig.Segments.Upserted);
        Assert.DoesNotContain(firstId, rig.Segments.Deleted);
        Assert.True(
            rig.Segments.Upserted.Count <= 2,
            "Only the current segment is written."
        );
        Assert.Equal(before.Count, after.Count);
        Assert.Equal(
            before.Take(before.Count - 1),
            after.Take(after.Count - 1)
        );
        Assert.True(run.Split.GpsFixesRead < all.Count / 2);
    }

    [Fact]
    public async Task AFirstRunReadsEveryGpsFixAndAReprocessToo()
    {
        List<GpsFix> all = Trip().GpsFixes;
        PassageLogRig rig = new();
        await rig.WriteAsync(all);
        rig.GpsFixes.ResetCounts();

        await rig.ProcessAsync();
        int first = rig.GpsFixes.GpsFixesRead;
        rig.GpsFixes.ResetCounts();
        await rig.ReprocessAsync();

        Assert.Equal(all.Count, first);
        Assert.Equal(all.Count, rig.GpsFixes.GpsFixesRead);
    }

    [Fact]
    public async Task WithNothingNewerThanTheNewestSegmentARunSaysSoAndWritesNothing()
    {
        List<GpsFix> all = Trip().GpsFixes;
        PassageLogRig rig = new();
        await rig.WriteAsync(all);
        await rig.ProcessAsync();
        rig.Segments.Forget();

        SegmentsRun run = await rig.ProcessAsync();

        Assert.True(run.NothingToProcess);
        Assert.Empty(rig.Segments.Upserted);
        Assert.Empty(rig.Segments.Deleted);
    }

    [Fact]
    public async Task ALateGpsFixIsNotReprocessedByProcessPositionsAndOnlyAReprocessTakesItIn()
    {
        List<GpsFix> all = Trip().GpsFixes;
        List<GpsFix> late = [.. all.Skip(40).Take(3)];
        PassageLogRig rig = new();
        PassageLogRig reference = new();
        await rig.WriteAsync(all.Except(late));
        await rig.ProcessAsync();
        List<Segment> before = await rig.StoredAsync();
        await rig.WriteAsync(late);
        rig.Segments.Forget();

        SegmentsRun run = await rig.ProcessAsync();

        Assert.True(run.NothingToProcess);
        Assert.Equal(before, await rig.StoredAsync());
        Assert.Empty(rig.Segments.Upserted);
        await reference.WriteAsync(all);
        await reference.ReprocessAsync();
        await rig.ReprocessAsync();
        Assert.Equal(await reference.StoredAsync(), await rig.StoredAsync());
    }

    [Fact]
    public async Task ARuleChangeAppliesForwardOnlyAndTheOlderSegmentsAreNeitherReadNorRewritten()
    {
        List<GpsFix> all = Trip().GpsFixes;
        DateTimeOffset cut = all[^1].Time.AddMinutes(-300);
        PassageLogRig rig = new();
        await rig.WriteAsync(all.Where(gpsFix => gpsFix.Time < cut));
        await rig.ProcessAsync();
        List<Segment> first = await rig.StoredAsync();

        // A new build with another threshold: the next run uses it from the
        // current segment on; nothing before is touched, and nothing is marked
        // stale.
        PassageLogRig later = new(new SegmentOptions { MinLegGpsFixes = 3 });
        await later.WriteAsync(all);
        foreach (Segment segment in first)
        {
            await later.Inner.UpsertAsync(Vessels.Nasha, [segment], None);
        }

        later.Segments.Forget();
        await later.ProcessAsync();

        Segment firstSegment = first[0];
        Assert.Equal(firstSegment, (await later.StoredAsync())[0]);
        Assert.DoesNotContain(firstSegment.Id, later.Segments.Upserted);
    }

    [Fact]
    public async Task AHiddenLegJustBeforeTheRestartStillHidesANewLegThatOverlapsIt()
    {
        List<GpsFix> all = new SyntheticTrack()
            .Start()
            .Stay(840)
            .Sail(300)
            .GpsFixes;
        DateTimeOffset cut = all[^1].Time.AddMinutes(-100);
        PassageLogRig rig = new();
        await rig.WriteAsync(all.Where(gpsFix => gpsFix.Time < cut));
        await rig.ProcessAsync();
        List<Segment> stored = await rig.StoredAsync();
        Segment stay = stored.First(segment =>
            segment.Kind == SegmentKind.Stay
        );
        Segment current = stored.First(segment =>
            segment.Kind == SegmentKind.Leg
        );

        // A made-up hidden Leg that starts inside the Stay and runs 30 minutes
        // into the current Leg: the newest segment before the restart.
        Segment hidden = current with
        {
            Start = stay.Start.AddHours(1),
            End = current.Start.AddMinutes(30),
            PublicVisible = false,
            Open = false,
        };
        await rig.Inner.UpsertAsync(Vessels.Nasha, [hidden], None);
        await rig.WriteAsync(all.Where(gpsFix => gpsFix.Time >= cut));

        await rig.ProcessAsync();

        Segment after = (await rig.StoredAsync()).First(segment =>
            segment.Kind == SegmentKind.Leg && segment.Start == current.Start
        );
        Assert.False(after.PublicVisible);
    }
}
