// Run safety: the ingest counts late GPS fixes before it writes, a requeue that
// fails on the last attempt poisons, a chunk longer than the budget fails, a
// rebuild cannot be cancelled after its purge, and the open flag and the late
// count stay right. Positions are synthetic.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Testing;
using NashaLib.Common;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

// A segment store that fails its reads on demand, for the ingest's late count.
internal sealed class FailingReadSegmentStore(ISegmentStore inner)
    : ISegmentStore
{
    public bool FailReads { get; set; }

    public Task<Result<IReadOnlyList<Segment>>> ListAsync(
        string vesselId,
        SegmentRange range,
        CancellationToken cancellationToken
    ) =>
        FailReads
            ? throw new InvalidOperationException(
                "The segments could not be read."
            )
            : inner.ListAsync(vesselId, range, cancellationToken);

    public Task<Result<SegmentWriteCounts>> UpsertAsync(
        string vesselId,
        IReadOnlyList<Segment> segments,
        CancellationToken cancellationToken
    ) => inner.UpsertAsync(vesselId, segments, cancellationToken);

    public Task<Result<IReadOnlyList<StoredLegVisibility>>> ListVisibilityAsync(
        string vesselId,
        CancellationToken cancellationToken
    ) => inner.ListVisibilityAsync(vesselId, cancellationToken);

    public Task<Result<bool>> SetPublicVisibleAsync(
        string vesselId,
        string segmentId,
        bool visible,
        CancellationToken cancellationToken
    ) =>
        inner.SetPublicVisibleAsync(
            vesselId,
            segmentId,
            visible,
            cancellationToken
        );

    public Task<Result<bool>> SetStayKindAsync(
        string vesselId,
        string segmentId,
        StayKind kind,
        CancellationToken cancellationToken
    ) => inner.SetStayKindAsync(vesselId, segmentId, kind, cancellationToken);

    public Task<Result<int>> DeleteAsync(
        string vesselId,
        IReadOnlyList<string> ids,
        CancellationToken cancellationToken
    ) => inner.DeleteAsync(vesselId, ids, cancellationToken);

    public Task<Result<int>> DeleteAllAsync(
        string vesselId,
        CancellationToken cancellationToken
    ) => inner.DeleteAllAsync(vesselId, cancellationToken);
}

public sealed class RunSafetyFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static readonly SourceDescriptor _source = new(
        Vessels.Nasha,
        "inreach-1",
        GpsFixSourceKind.Import
    );

    private static GpsFix MakeGpsFix(string id, DateTimeOffset time) =>
        new(
            Vessels.Nasha,
            "inreach-1",
            GpsFixSourceKind.Import,
            id,
            time,
            1.0,
            -30.0,
            true
        );

    [Fact]
    public async Task AFailedLateCountStoresNothingSoARetryStillWritesAuditsAndRequests()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();
        await harness.Runner.RunAsync(Vessels.Nasha, harness.Request(), None);
        DateTimeOffset newestEnd = (
            await harness.Segments.ListAsync(
                Vessels.Nasha,
                new SegmentRange(),
                None
            )
        ).Value.Max(segment => segment.End);
        FailingReadSegmentStore segments = new(harness.Segments)
        {
            FailReads = true,
        };
        GpsFixIngest ingest = new(
            harness.GpsFixes,
            new InMemoryRawPayloadStore(),
            harness.Audit,
            harness.Time,
            harness.Requests,
            segments
        );
        GpsFixIngestRequest request = new(
            _source,
            [MakeGpsFix("late", newestEnd.AddHours(-30))],
            "cli"
        );
        int auditBefore = ((InMemoryAuditLog)harness.Audit).Entries.Count;
        int gpsFixesBefore = (
            await harness.GpsFixes.CountAsync(Vessels.Nasha, null, None)
        ).Value.Sum(count => count.Count);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ingest.IngestAsync(request, None)
        );

        Assert.Equal(
            gpsFixesBefore,
            (
                await harness.GpsFixes.CountAsync(Vessels.Nasha, null, None)
            ).Value.Sum(count => count.Count)
        );
        Assert.Equal(
            auditBefore,
            ((InMemoryAuditLog)harness.Audit).Entries.Count
        );

        segments.FailReads = false;
        GpsFixIngestResult retry = (
            await ingest.IngestAsync(request, None)
        ).Value;

        Assert.Equal((1, 1), (retry.Written, retry.LateGpsFixes));
        Assert.Equal(
            ["written:1", "late:1"],
            ((InMemoryAuditLog)harness.Audit)
                .Entries.Last(entry =>
                    entry.Action == AuditActions.TelemetryImport
                )
                .ChangedFields
        );
        Assert.Equal(
            1,
            (await harness.RunStore.GetAsync(Vessels.Nasha, None))
                .Value!
                .Run
                .LateGpsFixes
        );
    }

    private static ProcessHarness Slow(int secondsPerRead)
    {
        ProcessHarness harness = null!;
        harness = new ProcessHarness(
            new ProcessOptions
            {
                RunBudgetSeconds = 20,
                QueueStopMarginSeconds = 10,
            },
            readHook: () =>
            {
                harness!.Time.Advance(TimeSpan.FromSeconds(secondsPerRead));
                return Task.CompletedTask;
            },
            chunkSpan: TimeSpan.FromHours(6)
        );
        return harness;
    }

    private static bool Poisoned(ProcessHarness harness) =>
        harness
            .HandlerLog.Collector.GetSnapshot()
            .Any(record =>
                record.Message.Contains(
                    "ProcessRequestPoisoned",
                    StringComparison.Ordinal
                )
            );

    [Fact]
    public async Task ARequeueThatFailsOnTheLastAttemptLogsThePoisonLineAndAnEarlierOneDoesNot()
    {
        ProcessHarness harness = Slow(4);
        await harness.SeedAsync();
        await harness.Requests.RequestAsync(Vessels.Nasha, 0, None);
        harness.Queue.Fail = true;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            harness.Handler.HandleAsync(Vessels.Nasha, 1, None)
        );
        Assert.False(Poisoned(harness));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            harness.Handler.HandleAsync(
                Vessels.Nasha,
                ProcessRequestHandler.MaxAttempts,
                None
            )
        );

        Assert.True(Poisoned(harness));
        Assert.True(
            (await harness.RunStore.GetAsync(Vessels.Nasha, None))
                .Value!
                .Run
                .PositionsPending
        );
    }

    [Fact]
    public async Task AChunkLongerThanTheBudgetFailsTheRunSoTheQueueRetriesAndOnTheLastAttemptPoisons()
    {
        ProcessHarness harness = Slow(25);
        await harness.SeedAsync();
        await harness.Requests.RequestAsync(Vessels.Nasha, 0, None);

        await Assert.ThrowsAsync<ProcessStepFailedException>(() =>
            harness.Handler.HandleAsync(Vessels.Nasha, 1, None)
        );
        Assert.False(Poisoned(harness));
        await Assert.ThrowsAsync<ProcessStepFailedException>(() =>
            harness.Handler.HandleAsync(
                Vessels.Nasha,
                ProcessRequestHandler.MaxAttempts,
                None
            )
        );

        Assert.True(Poisoned(harness));
        Assert.Single(harness.Queue.Sent);
    }

    [Fact]
    public async Task ARebuildCancelledRightAfterItsPurgeStillWritesEverySegmentAndKeepsTheHiddenFlagAndTheKind()
    {
        List<GpsFix> all = new SyntheticTrack()
            .Start()
            .Stay(840)
            .Sail(120)
            .Stay(1320)
            .GpsFixes;
        PassageLogRig rig = new();
        await rig.WriteAsync(all);
        await rig.ProcessAsync();
        await rig.HideLegAsync(0);
        await rig.KindOfStayAsync(0, StayKind.Mooring);
        List<Segment> before = await rig.StoredAsync();
        using CancellationTokenSource cancel = new();
        rig.Segments.AfterDeleteAll = cancel.Cancel;

        Result<SegmentsRun> ran = await rig.Processor.RunAsync(
            new SegmentRunRequest(Vessels.Nasha)
            {
                Apply = true,
                Rebuild = true,
                ConfirmHiddenLoss = true,
            },
            cancel.Token
        );

        Assert.True(cancel.IsCancellationRequested);
        Assert.True(ran.IsSuccess);
        Assert.Equal(before, await rig.StoredAsync());
        Assert.Contains(before, segment => !segment.PublicVisible);
        Assert.Contains(before, segment =>
            segment.StayKind == StayKind.Mooring
        );
    }

    [Fact]
    public async Task ARunThatFindsNothingNewerClosesOutAnOpenFlagAnEarlierStopLeftOff()
    {
        PassageLogRig rig = new();
        await rig.WriteAsync(new SyntheticTrack().Start().Stay(840).GpsFixes);
        await rig.ProcessAsync();
        Segment stay = Assert.Single(await rig.StoredAsync());
        await rig.Inner.UpsertAsync(
            Vessels.Nasha,
            [stay with { Open = false }],
            None
        );

        SegmentsRun run = await rig.ProcessAsync();

        Assert.True(run.NothingToProcess);
        Assert.True(Assert.Single(await rig.StoredAsync()).Open);
    }

    [Fact]
    public async Task TheCommandLinesRequestsStillPutTheLateCountOnTheRunRecord()
    {
        InMemoryProcessRunStore store = new();
        ManualProcessRequests manual = new(store);

        await manual.RequestAsync(Vessels.Nasha, 3, None);
        await manual.RequestAsync(Vessels.Nasha, 2, None);
        await manual.RequestAsync(Vessels.Nasha, 0, None);

        TrackingRun run = (await store.GetAsync(Vessels.Nasha, None))
            .Value!
            .Run;
        Assert.Equal(
            (5, true, false),
            (run.LateGpsFixes, run.PositionsPending, run.Requested)
        );
    }
}
