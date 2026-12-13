// Processing what is unprocessed (open items #85, #86): an incremental run from the start of the current segment gives what a Rebuild gives, whatever the cut, in chunks or whole,
// and it reads and writes only its range. Positions are synthetic; the zone is fixed to UTC by a fake lookup so midnights are where the tracks say.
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

// Records what the passage log reads and writes of the segments.
internal sealed class RecordingSegmentStore(InMemorySegmentStore inner) : ISegmentStore
{
    public List<string> Listed { get; } = [];

    public List<string> Upserted { get; } = [];

    public List<string> Deleted { get; } = [];

    public async Task<Result<IReadOnlyList<Segment>>> ListAsync(string vesselId, SegmentRange range, CancellationToken cancellationToken)
    {
        Result<IReadOnlyList<Segment>> listed = await inner.ListAsync(vesselId, range, cancellationToken);
        if (listed.IsSuccess)
        {
            Listed.AddRange(listed.Value.Select(segment => segment.Id));
        }

        return listed;
    }

    // A kill between the write and the rest of the run: the write stays, then the run fails.
    public bool ThrowAfterNextUpsert { get; set; }

    public async Task<Result<SegmentWriteCounts>> UpsertAsync(string vesselId, IReadOnlyList<Segment> segments, CancellationToken cancellationToken)
    {
        Upserted.AddRange(segments.Select(segment => segment.Id));
        Result<SegmentWriteCounts> written = await inner.UpsertAsync(vesselId, segments, cancellationToken);
        if (ThrowAfterNextUpsert)
        {
            ThrowAfterNextUpsert = false;
            throw new InvalidOperationException("The run was killed after its write.");
        }

        return written;
    }

    public Task<Result<IReadOnlyList<StoredLegVisibility>>> ListVisibilityAsync(string vesselId, CancellationToken cancellationToken) => inner.ListVisibilityAsync(vesselId, cancellationToken);

    public Task<Result<bool>> SetPublicVisibleAsync(string vesselId, string segmentId, bool visible, CancellationToken cancellationToken) =>
        inner.SetPublicVisibleAsync(vesselId, segmentId, visible, cancellationToken);

    public Task<Result<bool>> SetStayKindAsync(string vesselId, string segmentId, StayKind kind, CancellationToken cancellationToken) =>
        inner.SetStayKindAsync(vesselId, segmentId, kind, cancellationToken);

    public Task<Result<int>> DeleteAsync(string vesselId, IReadOnlyList<string> ids, CancellationToken cancellationToken)
    {
        Deleted.AddRange(ids);
        return inner.DeleteAsync(vesselId, ids, cancellationToken);
    }

    // Runs right after a purge: a test cancels the run there.
    public Action? AfterDeleteAll { get; set; }

    public async Task<Result<int>> DeleteAllAsync(string vesselId, CancellationToken cancellationToken)
    {
        Result<int> purged = await inner.DeleteAllAsync(vesselId, cancellationToken);
        AfterDeleteAll?.Invoke();
        return purged;
    }

    public void Forget()
    {
        Listed.Clear();
        Upserted.Clear();
        Deleted.Clear();
    }
}

internal sealed class PassageLogRig
{
    private static CancellationToken None => CancellationToken.None;

    private readonly InMemoryGpsFixStore _raw = new();

    private readonly SegmentOptions? _options;

    private readonly string _fallbackZone;

    public PassageLogRig(SegmentOptions? options = null, IPositionZones? zones = null, string fallbackZone = "UTC")
    {
        Time = new FakeTimeProvider(new DateTimeOffset(2031, 6, 1, 0, 0, 0, TimeSpan.Zero));
        GpsFixes = new CountingGpsFixStore(_raw);
        Segments = new RecordingSegmentStore(Inner);
        _options = options;
        _fallbackZone = fallbackZone;
        Processor = ProcessorWith(zones ?? FakeZones.Always("UTC"));
    }

    public FakeTimeProvider Time { get; }

    public CountingGpsFixStore GpsFixes { get; }

    public InMemorySegmentStore Inner { get; } = new();

    public RecordingSegmentStore Segments { get; }

    public PassageLogProcessor Processor { get; private set; }

    // The same stores under another zone lookup, as after a package upgrade.
    public void Upgrade(IPositionZones zones) => Processor = ProcessorWith(zones);

    private PassageLogProcessor ProcessorWith(IPositionZones zones) => new(
        GpsFixes,
        Segments,
        new LegStaySplitter(zones),
        new InMemoryAuditLog(),
        TestRules.Source(_options, _fallbackZone),
        new SettingsReader(new InMemorySettingsStore(), Time),
        Time);

    // A refused batch (a made-up track that left the globe) would make a test pass on nothing, so it fails the test.
    public async Task WriteAsync(IEnumerable<GpsFix> gpsFixes)
    {
        Result<GpsFixWriteCounts> written = await _raw.WriteAsync([.. gpsFixes], None);
        Assert.True(written.IsSuccess, written.Error?.Message);
    }

    // Process positions: what is unprocessed, in chunks.
    public async Task<SegmentsRun> ProcessAsync(TimeSpan? chunk = null, DateTimeOffset? stopAt = null) =>
        (await Processor.RunAsync(new SegmentRunRequest(Vessels.Nasha) { Apply = true, ChunkSpan = chunk, StopAt = stopAt }, None)).Value;

    public async Task<SegmentsRun> RebuildAsync() =>
        (await Processor.RunAsync(new SegmentRunRequest(Vessels.Nasha) { Apply = true, Rebuild = true, ConfirmHiddenLoss = true }, None)).Value;

    // The checkpoint is an internal cache of the running totals, not a result: comparisons leave it out.
    public async Task<List<Segment>> StoredAsync() => [.. (await StoredWithCheckpointsAsync()).Select(segment => segment with { Checkpoint = null })];

    public async Task<List<Segment>> StoredWithCheckpointsAsync() => [.. (await Inner.ListAsync(Vessels.Nasha, new SegmentRange(), None)).Value];

    public async Task HideLegAsync(int legIdx)
    {
        List<Segment> legs = [.. (await StoredAsync()).Where(segment => segment.Kind == SegmentKind.Leg)];
        if (legs.Count > 0)
        {
            await Inner.SetPublicVisibleAsync(Vessels.Nasha, legs[Math.Min(legIdx, legs.Count - 1)].Id, false, None);
        }
    }

    public async Task KindOfStayAsync(int stayIdx, StayKind kind)
    {
        List<Segment> stays = [.. (await StoredAsync()).Where(segment => segment.Kind == SegmentKind.Stay)];
        if (stays.Count > 0)
        {
            await Inner.SetStayKindAsync(Vessels.Nasha, stays[Math.Min(stayIdx, stays.Count - 1)].Id, kind, None);
        }
    }
}

public sealed class IncrementalPassageLogFacts
{
    private static CancellationToken None => CancellationToken.None;

    // The Owner's choices made before the new GPS fixes arrive: none, the first and the last of each.
    private static readonly (string Name, Func<PassageLogRig, Task> Apply)[] _choices =
    [
        ("none", _ => Task.CompletedTask),
        ("first", async rig =>
        {
            await rig.HideLegAsync(0);
            await rig.KindOfStayAsync(0, StayKind.Anchor);
        }),
        ("last", async rig =>
        {
            await rig.HideLegAsync(int.MaxValue);
            await rig.KindOfStayAsync(int.MaxValue, StayKind.Mooring);
        }),
    ];

    private static SyntheticTrack Trip(bool withSog = true) => new SyntheticTrack(withSog).Start().Stay(840).Sail(120).Stay(1320).Sail(200).Stay(900).Sail(15).Stay(60).Sail(240).Silence(TimeSpan.FromHours(3), 5000).Sail(120).Stay(1500);

    // The same state two ways: the old GPS fixes processed, the Owner's choices, then the new GPS fixes by Process positions and by a Rebuild.
    internal static async Task AssertSameAsRebuildAsync(IReadOnlyList<GpsFix> oldGpsFixes, IReadOnlyList<GpsFix> newGpsFixes, Func<PassageLogRig, Task> choose, string what, TimeSpan? chunk = null)
    {
        PassageLogRig incremental = new();
        PassageLogRig rebuilt = new();
        foreach (PassageLogRig rig in new[] { incremental, rebuilt })
        {
            await rig.WriteAsync(oldGpsFixes);
            await rig.ProcessAsync(chunk);
            await choose(rig);
            await rig.WriteAsync(newGpsFixes);
        }

        SegmentsRun ran = await incremental.ProcessAsync(chunk);
        await rebuilt.RebuildAsync();

        List<Segment> expected = await rebuilt.StoredAsync();
        List<Segment> actual = await incremental.StoredAsync();
        Assert.True(expected.SequenceEqual(actual), $"{what}: Process positions differs from a Rebuild (chunks {ran.Chunks}, nothing {ran.NothingToProcess}, written {ran.Written}).\nRebuild: {Describe(expected)}\nProcess:  {Describe(actual)}");
    }

    private static string Describe(IEnumerable<Segment> segments) =>
        string.Join(" | ", segments.Select(segment => $"{segment.Kind.ToString()[0]} {(segment.Start - SyntheticTrack.Origin).TotalMinutes:0}-{(segment.End - SyntheticTrack.Origin).TotalMinutes:0} n{segment.GpsFixes}{(segment.Open ? " open" : string.Empty)}{(segment.PublicVisible ? string.Empty : " hidden")}"));

    [Fact]
    public async Task EveryTailCutOfTheTripGivesWhatARebuildGives()
    {
        List<GpsFix> all = Trip().GpsFixes;

        for (int cutIdx = 3; cutIdx < all.Count; cutIdx += 31)
        {
            foreach ((string name, Func<PassageLogRig, Task> choose) in _choices)
            {
                await AssertSameAsRebuildAsync([.. all.Take(cutIdx)], [.. all.Skip(cutIdx)], choose, $"cut {cutIdx}, choices {name}");
            }
        }
    }

    [Fact]
    public async Task EveryTailCutOfATripWithoutSpeedsFromTheDeviceGivesWhatARebuildGivesToo()
    {
        List<GpsFix> all = Trip(withSog: false).GpsFixes;

        for (int cutIdx = 3; cutIdx < all.Count; cutIdx += 53)
        {
            await AssertSameAsRebuildAsync([.. all.Take(cutIdx)], [.. all.Skip(cutIdx)], _choices[1].Apply, $"cut {cutIdx}, no speeds");
        }
    }

    [Fact]
    public async Task EveryCutAtTheTurnsOfTheTripGivesWhatARebuildGivesToo()
    {
        List<GpsFix> all = Trip().GpsFixes;
        DateTimeOffset[] turns = [.. all.Where((_, gpsFixIdx) => gpsFixIdx > 0 && gpsFixIdx < all.Count - 1 && (all[gpsFixIdx].SogMps ?? 0) != (all[gpsFixIdx - 1].SogMps ?? 0)).Select(gpsFix => gpsFix.Time)];

        Assert.NotEmpty(turns);
        foreach (DateTimeOffset turn in turns)
        {
            foreach (int shiftMinutes in new[] { -10, 0, 10 })
            {
                DateTimeOffset cut = turn.AddMinutes(shiftMinutes);
                await AssertSameAsRebuildAsync([.. all.Where(gpsFix => gpsFix.Time < cut)], [.. all.Where(gpsFix => gpsFix.Time >= cut)], _choices[1].Apply, $"turn {turn:O} shifted {shiftMinutes}");
            }
        }
    }

    [Fact]
    public async Task NewGpsFixesExtendingAnOpenLegGiveWhatARebuildGives()
    {
        List<GpsFix> all = new SyntheticTrack().Start().Stay(840).Sail(400).GpsFixes;
        DateTimeOffset cut = all[^1].Time.AddMinutes(-200);

        await AssertSameAsRebuildAsync([.. all.Where(gpsFix => gpsFix.Time < cut)], [.. all.Where(gpsFix => gpsFix.Time >= cut)], _choices[2].Apply, "open Leg");
    }

    [Fact]
    public async Task NewGpsFixesExtendingAnOpenStayGiveWhatARebuildGives()
    {
        List<GpsFix> all = new SyntheticTrack().Start().Sail(120).Stay(2000).GpsFixes;
        DateTimeOffset cut = all[^1].Time.AddMinutes(-600);

        await AssertSameAsRebuildAsync([.. all.Where(gpsFix => gpsFix.Time < cut)], [.. all.Where(gpsFix => gpsFix.Time >= cut)], _choices[2].Apply, "open Stay");
    }

    [Fact]
    public async Task AnOpenStayThatBecomesALegGivesWhatARebuildGives()
    {
        List<GpsFix> stay = new SyntheticTrack().Start().Sail(60).Stay(1000).GpsFixes;
        SyntheticTrack departing = new SyntheticTrack().Start().Sail(60).Stay(1000).Sail(180);
        DateTimeOffset cut = stay[^1].Time;

        await AssertSameAsRebuildAsync(stay, [.. departing.GpsFixes.Where(gpsFix => gpsFix.Time > cut)], _choices[2].Apply, "Stay becomes Leg");
    }

    [Fact]
    public async Task AJumpGpsFixAmongTheNewOnesIsDroppedTheSameWay()
    {
        List<GpsFix> all = new SyntheticTrack().Start().Stay(840).Sail(120).Stay(900).GpsFixes;
        GpsFix jump = all[^3] with { SourceGpsFixId = "jump", Latitude = all[^3].Latitude + 2.0 };
        List<GpsFix> withJump = [.. all, jump];
        DateTimeOffset cut = all[^6].Time;

        await AssertSameAsRebuildAsync([.. withJump.Where(gpsFix => gpsFix.Time < cut)], [.. withJump.Where(gpsFix => gpsFix.Time >= cut)], _choices[2].Apply, "jump");
    }

    [Fact]
    public async Task AFirstRunInChunksGivesWhatARebuildGivesAndSoDoesATailCutInChunks()
    {
        List<GpsFix> all = Trip().GpsFixes;
        PassageLogRig chunked = new();
        PassageLogRig rebuilt = new();
        foreach (PassageLogRig rig in new[] { chunked, rebuilt })
        {
            await rig.WriteAsync(all);
        }

        SegmentsRun run = await chunked.ProcessAsync(TimeSpan.FromHours(6));
        await rebuilt.RebuildAsync();

        Assert.True(run.Chunks > 5);
        Assert.Equal(await rebuilt.StoredAsync(), await chunked.StoredAsync());
        await AssertSameAsRebuildAsync([.. all.Take(all.Count / 2)], [.. all.Skip(all.Count / 2)], _choices[1].Apply, "chunked tail", TimeSpan.FromHours(6));
    }

    [Fact]
    public async Task AnIncrementalRunReadsOnlyItsRangeAndWritesOnlyFromTheCurrentSegment()
    {
        List<GpsFix> all = new SyntheticTrack().Start().Stay(840).Sail(120).Stay(1320).Sail(200).Stay(900).Sail(120).Stay(1320).Sail(200).Stay(2000).GpsFixes;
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
        Assert.True(rig.Segments.Upserted.Count <= 2, "Only the current segment is written.");
        Assert.Equal(before.Count, after.Count);
        Assert.Equal(before.Take(before.Count - 1), after.Take(after.Count - 1));
        Assert.True(run.Split.GpsFixesRead < all.Count / 2);
    }

    [Fact]
    public async Task AFirstRunReadsEveryGpsFixAndARebuildToo()
    {
        List<GpsFix> all = Trip().GpsFixes;
        PassageLogRig rig = new();
        await rig.WriteAsync(all);
        rig.GpsFixes.ResetCounts();

        await rig.ProcessAsync();
        int first = rig.GpsFixes.GpsFixesRead;
        rig.GpsFixes.ResetCounts();
        await rig.RebuildAsync();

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
    public async Task ALateGpsFixIsNotReprocessedByProcessPositionsAndOnlyARebuildTakesItIn()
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
        await reference.RebuildAsync();
        await rig.RebuildAsync();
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

        // A new build with another threshold: the next run uses it from the current segment on; nothing before is touched, and nothing is marked stale.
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
        Assert.Equal(firstSegment.SplitterVersion, (await later.StoredAsync())[0].SplitterVersion);
        Assert.NotEqual(firstSegment.SplitterVersion, (await later.StoredAsync())[^1].SplitterVersion);
    }

    [Fact]
    public async Task AHiddenLegJustBeforeTheRestartStillHidesANewLegThatOverlapsIt()
    {
        List<GpsFix> all = new SyntheticTrack().Start().Stay(840).Sail(300).GpsFixes;
        DateTimeOffset cut = all[^1].Time.AddMinutes(-100);
        PassageLogRig rig = new();
        await rig.WriteAsync(all.Where(gpsFix => gpsFix.Time < cut));
        await rig.ProcessAsync();
        List<Segment> stored = await rig.StoredAsync();
        Segment stay = stored.First(segment => segment.Kind == SegmentKind.Stay);
        Segment current = stored.First(segment => segment.Kind == SegmentKind.Leg);

        // A made-up hidden Leg that starts inside the Stay and runs 30 minutes into the current Leg: the newest segment before the restart.
        Segment hidden = current with { Start = stay.Start.AddHours(1), End = current.Start.AddMinutes(30), PublicVisible = false, Open = false };
        await rig.Inner.UpsertAsync(Vessels.Nasha, [hidden], None);
        await rig.WriteAsync(all.Where(gpsFix => gpsFix.Time >= cut));

        await rig.ProcessAsync();

        Segment after = (await rig.StoredAsync()).First(segment => segment.Kind == SegmentKind.Leg && segment.Start == current.Start);
        Assert.False(after.PublicVisible);
    }
}
