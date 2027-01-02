/*
 * Module Name
 *
 *      ProcessModesFacts.cs
 *
 * Abstract
 *
 *      Tests: process modes.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// What a queued, button or command-line run does (the incremental run and the
// queue budget): the pending flags, the recount that reads no GPS fix, the late
// GPS fix signal, and a run that stops a margin before its budget, writes what
// it finished and queues the rest. Positions are synthetic.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public sealed class ProcessModesFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static async Task<TrackingRun> RecordAsync(
        ProcessHarness harness
    ) => (await harness.RunStore.GetAsync(Vessels.Nasha, None)).Value!.Run;

    private static async Task<int> TotalAsync(ProcessHarness harness) =>
        (
            await harness.GpsFixes.CountAsync(Vessels.Nasha, null, None)
        ).Value.Sum(count => count.Count);

    private static async Task<ProcessHarness> SeededAndProcessedAsync()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();
        await harness.Runner.RunAsync(Vessels.Nasha, harness.Request(), None);
        harness.GpsFixReads.ResetCounts();
        return harness;
    }

    // One GPS fix after the seeded track, so the next run has a read to do.
    private static async Task AddNewerGpsFixAsync(ProcessHarness harness)
    {
        SyntheticTrack track = new SyntheticTrack()
            .Start()
            .Stay(840)
            .Sail(120)
            .Stay(1320);
        int seeded = track.GpsFixes.Count;
        track.Stay(10);
        await harness.GpsFixes.WriteAsync(
            track.GpsFixes.Skip(seeded).ToList(),
            None
        );
    }

    [Fact]
    public async Task ANewGpsFixRequestSetsOwedAndAddsTheLateCountWithOneMessage()
    {
        ProcessHarness harness = new();

        await harness.Requests.RequestAsync(Vessels.Nasha, 2, None);
        await harness.Requests.RequestAsync(Vessels.Nasha, 0, None);
        await harness.Requests.RequestAsync(Vessels.Nasha, 3, None);

        TrackingRun run = await RecordAsync(harness);
        Assert.Equal(
            (true, true, 5),
            (run.Owed, run.Requested, run.LateGpsFixes)
        );
        Assert.Single(harness.Queue.Sent);
    }

    [Fact]
    public async Task APressQueuesAtOnceAndALaterGpsFixRequestQueuesItsOwnDelayedMessage()
    {
        ProcessHarness harness = new();

        await harness.Requests.RequestPressAsync(
            Vessels.Nasha,
            new ProcessPress("owner"),
            None
        );
        await harness.Requests.RequestAsync(Vessels.Nasha, 2, None);

        TrackingRun run = await RecordAsync(harness);
        Assert.Equal((true, 2), (run.Owed, run.LateGpsFixes));
        Assert.Equal(2, harness.Queue.Sent.Count);
        Assert.Equal(TimeSpan.Zero, harness.Queue.Sent[0].Delay);
        Assert.NotEqual(TimeSpan.Zero, harness.Queue.Sent[1].Delay);
    }

    [Fact]
    public async Task APressQueuesAtOnceWhileADelayedRequestIsAlreadyWaiting()
    {
        ProcessHarness harness = new();

        await harness.Requests.RequestAsync(Vessels.Nasha, 2, None);
        await harness.Requests.RequestPressAsync(
            Vessels.Nasha,
            new ProcessPress("owner"),
            None
        );

        TrackingRun run = await RecordAsync(harness);
        Assert.Equal(
            (true, true, 2),
            (run.Requested, run.PressRequested, run.LateGpsFixes)
        );
        Assert.Equal(2, harness.Queue.Sent.Count);
        Assert.NotEqual(TimeSpan.Zero, harness.Queue.Sent[0].Delay);
        Assert.Equal(TimeSpan.Zero, harness.Queue.Sent[1].Delay);
    }

    [Fact]
    public async Task AStayKindChangeRecountsTheNightsThroughARunOfBothStepsThatReadsNoGpsFix()
    {
        ProcessHarness harness = await SeededAndProcessedAsync();
        Segment stay = (
            await harness.Segments.ListAsync(
                Vessels.Nasha,
                new SegmentRange(),
                None
            )
        ).Value.First(segment => segment.Kind == SegmentKind.Stay);
        int atAnchorBefore = (
            await harness.StatsStore.GetAsync(Vessels.Nasha, None)
        )
            .Value!
            .NightsAtAnchor;
        await harness.Segments.SetStayKindAsync(
            Vessels.Nasha,
            stay.Id,
            StayKind.Anchor,
            None
        );
        await harness.Requests.RequestPressAsync(
            Vessels.Nasha,
            new ProcessPress("owner"),
            None
        );

        await harness.Handler.HandleAsync(Vessels.Nasha, 1, None);

        Assert.Equal(
            (0, 0),
            (harness.GpsFixReads.Queries, harness.GpsFixReads.GpsFixesRead)
        );
        Assert.True(
            (await harness.StatsStore.GetAsync(Vessels.Nasha, None))
                .Value!
                .NightsAtAnchor > atAnchorBefore
        );
        ProcessRunSummary summary = (await RecordAsync(harness)).LastSummary!;
        Assert.All(summary.Steps, step =>
            Assert.Equal(ProcessStepStatus.Done, step.Status)
        );
        Assert.False((await RecordAsync(harness)).Owed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheOwnerEndingTheNewestLegGetsItsStayFromTheQueuedRunEvenWithNoNewGpsFix(
        bool ended
    )
    {
        ProcessHarness harness = new();
        SyntheticTrack track = new SyntheticTrack()
            .Start()
            .Stay(840)
            .Sail(2400);
        await harness.GpsFixes.WriteAsync(track.GpsFixes, None);
        await harness.Runner.RunAsync(Vessels.Nasha, harness.Request(), None);
        Segment leg = (
            await harness.Segments.ListAsync(
                Vessels.Nasha,
                new SegmentRange(),
                None
            )
        ).Value.Single(segment => segment.Kind == SegmentKind.Leg);
        OwnerEndApi api = new(
            new OwnerLegEnd(harness.Segments),
            new NoAnswerCache(),
            harness.Requests,
            harness.Audit,
            new RunLock(harness.RunStore, harness.Audit, harness.Time),
            new RoleGuard(),
            harness.Time
        );
        Assert.True(
            (
                await api.SetAsync(
                    LogbookApiFixture.Owner,
                    leg.Id,
                    new OwnerEndRequest(true),
                    None
                )
            ).IsSuccess
        );
        if (!ended)
        {
            await api.SetAsync(
                LogbookApiFixture.Owner,
                leg.Id,
                new OwnerEndRequest(false),
                None
            );
        }

        await harness.Handler.HandleAsync(Vessels.Nasha, 1, None);

        List<Segment> stored =
        [
            .. (
                await harness.Segments.ListAsync(
                    Vessels.Nasha,
                    new SegmentRange(),
                    None
                )
            ).Value.OrderBy(segment => segment.Start),
        ];
        Segment last = stored[^1];
        Assert.Equal(
            ended ? (SegmentKind.Stay, true) : (SegmentKind.Leg, true),
            (last.Kind, last.Open)
        );
        Assert.Equal(
            ended,
            stored.Any(segment =>
                segment.Kind == SegmentKind.Leg && !segment.Open
            )
        );
    }

    private sealed class NoAnswerCache : IPublicAnswerCache
    {
        public void Clear() { }
    }

    [Fact]
    public async Task AFailingPassageLogKeepsTheStayKindRecountOwedAndTheRetryDoesIt()
    {
        ProcessHarness harness = await SeededAndProcessedAsync();
        Segment stay = (
            await harness.Segments.ListAsync(
                Vessels.Nasha,
                new SegmentRange(),
                None
            )
        ).Value.First(segment => segment.Kind == SegmentKind.Stay);
        int atAnchorBefore = (
            await harness.StatsStore.GetAsync(Vessels.Nasha, None)
        )
            .Value!
            .NightsAtAnchor;
        await harness.Segments.SetStayKindAsync(
            Vessels.Nasha,
            stay.Id,
            StayKind.Anchor,
            None
        );
        await AddNewerGpsFixAsync(harness);
        harness.GpsFixReads.ReadError = Error.Conflict(
            "The GPS fix store is busy."
        );
        await harness.Requests.RequestPressAsync(
            Vessels.Nasha,
            new ProcessPress("owner"),
            None
        );
        await Assert.ThrowsAsync<ProcessStepFailedException>(() =>
            harness.Handler.HandleAsync(Vessels.Nasha, 1, None)
        );

        Assert.True((await RecordAsync(harness)).Owed);
        Assert.Equal(
            atAnchorBefore,
            (await harness.StatsStore.GetAsync(Vessels.Nasha, None))
                .Value!
                .NightsAtAnchor
        );

        harness.GpsFixReads.ReadError = null;
        await harness.Handler.HandleAsync(Vessels.Nasha, 2, None);

        Assert.False((await RecordAsync(harness)).Owed);
        Assert.True(
            (await harness.StatsStore.GetAsync(Vessels.Nasha, None))
                .Value!
                .NightsAtAnchor > atAnchorBefore
        );
    }

    [Fact]
    public async Task APassageLogThatFailsStaysOwedAndTheRetryDoesIt()
    {
        ProcessHarness harness = await SeededAndProcessedAsync();
        await AddNewerGpsFixAsync(harness);
        harness.GpsFixReads.ReadError = Error.Conflict(
            "The GPS fix store is busy."
        );
        await harness.Requests.RequestAsync(Vessels.Nasha, 0, None);
        await Assert.ThrowsAsync<ProcessStepFailedException>(() =>
            harness.Handler.HandleAsync(Vessels.Nasha, 1, None)
        );

        Assert.True((await RecordAsync(harness)).Owed);

        harness.GpsFixReads.ReadError = null;
        await harness.Handler.HandleAsync(Vessels.Nasha, 2, None);

        TrackingRun done = await RecordAsync(harness);
        Assert.Equal(
            (false, ProcessRunStatus.Done),
            (done.Owed, done.LastSummary!.Status)
        );
    }

    [Fact]
    public async Task AGpsFixRequestDuringARunIsKeptForTheNextOne()
    {
        ProcessHarness harness = null!;
        bool requested = false;
        harness = new ProcessHarness(readHook: async () =>
        {
            if (!requested)
            {
                requested = true;
                await harness!.Requests.RequestAsync(Vessels.Nasha, 0, None);
            }
        });
        await harness.SeedAsync();
        await harness.Requests.RequestAsync(Vessels.Nasha, 0, None);

        await harness.Handler.HandleAsync(Vessels.Nasha, 1, None);

        TrackingRun run = await RecordAsync(harness);
        Assert.Equal((true, true), (run.Owed, run.Requested));
        Assert.Equal(2, harness.Queue.Sent.Count);
    }

    [Fact]
    public async Task ARunAnExpiredLeaseLeftBehindIsTakenOverAndDoesThePassageLog()
    {
        ProcessHarness harness = await SeededAndProcessedAsync();
        TrackingRun stored = await RecordAsync(harness);
        await harness.RunStore.TryWriteAsync(
            Vessels.Nasha,
            stored with
            {
                State = ProcessRunState.Running,
                StartedAt = ProcessHarness.Now.AddHours(-3),
                LeaseUntil = ProcessHarness.Now.AddHours(-2),
                Requested = true,
            },
            (await harness.RunStore.GetAsync(Vessels.Nasha, None)).Value!.ETag,
            None
        );

        await harness.Handler.HandleAsync(Vessels.Nasha, 1, None);

        TrackingRun run = await RecordAsync(harness);
        Assert.NotEqual(
            ProcessStepStatus.Skipped,
            run.LastSummary!.Steps[0].Status
        );
        Assert.False(run.Owed);
    }

    [Fact]
    public async Task TheButtonProcessesOnlyWhatIsUnprocessedAndAnEmptyLogIsStillSkipped()
    {
        ProcessHarness harness = await SeededAndProcessedAsync();

        ProcessRunSummary summary = (
            await harness.Runner.RunAsync(
                Vessels.Nasha,
                harness.Request(),
                None
            )
        ).Value;

        Assert.Equal("Nothing to process.", summary.Steps[0].Message);
        Assert.Equal(ProcessStepStatus.Done, summary.Steps[1].Status);
        Assert.Equal(
            ProcessRunStatus.Skipped,
            (
                await new ProcessHarness().Runner.RunAsync(
                    Vessels.Nasha,
                    harness.Request(),
                    None
                )
            )
                .Value
                .Status
        );
    }

    private static async Task<DateTimeOffset> LastGpsFixTimeAsync(
        ProcessHarness harness
    ) =>
        (
            await harness.GpsFixes.ReadAsync(
                new GpsFixRangeQuery(
                    Vessels.Nasha,
                    DateTimeOffset.UnixEpoch,
                    DateTimeOffset.UnixEpoch.AddYears(200)
                ),
                None
            )
        ).Value.Max(gpsFix => gpsFix.Time);

    [Fact]
    public async Task ARunsSummaryAuditAndLogCarryCountsAndWordsOnlyHoweverLongItTakes()
    {
        ProcessHarness harness = null!;
        harness = new ProcessHarness(
            readHook: () =>
            {
                harness!.Time.Advance(TimeSpan.FromMinutes(4));
                return Task.CompletedTask;
            },
            chunkSpan: TimeSpan.FromHours(6)
        );
        await harness.SeedAsync();
        await harness.Requests.RequestAsync(Vessels.Nasha, 0, None);

        await harness.Handler.HandleAsync(Vessels.Nasha, 1, None);

        string text =
            string.Join('|', harness.EveryText())
            + JsonSerializer.Serialize(
                (await RecordAsync(harness)).LastSummary
            );
        Assert.DoesNotContain("Etc/", text, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "latitude",
            text,
            StringComparison.OrdinalIgnoreCase
        );
    }

    [Fact]
    public async Task AReprocessThatFinishedClearsTheLateGpsFixesItCountedAtItsStart()
    {
        ProcessHarness harness = await SeededAndProcessedAsync();
        await harness.Requests.RequestAsync(Vessels.Nasha, 4, None);

        await harness.Runner.RunAsync(
            Vessels.Nasha,
            new ProcessRunRequest("owner-1", ProcessRunSource.Button)
            {
                Reprocess = true,
                ConfirmHiddenLoss = true,
            },
            None
        );

        Assert.Equal(0, (await RecordAsync(harness)).LateGpsFixes);

        await harness.Requests.RequestAsync(Vessels.Nasha, 2, None);
        await harness.Runner.RunAsync(Vessels.Nasha, harness.Request(), None);

        Assert.Equal(2, (await RecordAsync(harness)).LateGpsFixes);
    }

    [Theory]
    [InlineData("positionsPending", true)]
    [InlineData("statsPending", true)]
    [InlineData("statsPending", false)]
    public void AStoredRecordWithEitherOldFlagSetReadsAsOwed(
        string oldFlag,
        bool value
    )
    {
        JsonObject document = ProcessRunDocument.ToDocument(
            Vessels.Nasha,
            new TrackingRun(Vessels.Nasha, ProcessRunState.Idle)
        );
        document.Remove("owed");
        document[oldFlag] = value;

        TrackingRun read = ProcessRunDocument.FromDocument(
            Vessels.Nasha,
            document
        );

        Assert.Equal(value, read.Owed);
    }

    [Fact]
    public async Task ALongRunOnAFakeClockIsNeverStoppedAndCoversEveryGpsFix()
    {
        ProcessHarness harness = null!;
        harness = new ProcessHarness(
            readHook: () =>
            {
                // Far longer than the old time budget and stop margin.
                harness!.Time.Advance(TimeSpan.FromMinutes(30));
                return Task.CompletedTask;
            },
            chunkSpan: TimeSpan.FromHours(6)
        );
        await harness.SeedAsync();
        await harness.Requests.RequestAsync(Vessels.Nasha, 0, None);
        harness.Queue.Sent.Clear();

        await harness.Handler.HandleAsync(Vessels.Nasha, 1, None);

        TrackingRun run = await RecordAsync(harness);
        Assert.Equal(ProcessRunStatus.Done, run.LastSummary!.Status);
        Assert.All(run.LastSummary.Steps, step =>
            Assert.Equal(ProcessStepStatus.Done, step.Status)
        );
        Assert.False(run.Owed);
        Assert.Empty(harness.Queue.Sent);
        Assert.Equal(
            await LastGpsFixTimeAsync(harness),
            (
                await harness.Segments.ListAsync(
                    Vessels.Nasha,
                    new SegmentRange(),
                    None
                )
            ).Value.Max(segment => segment.End)
        );
    }

    [Fact]
    public async Task TheButtonRunsToTheEndWhateverTheClockSays()
    {
        ProcessHarness harness = null!;
        harness = new ProcessHarness(
            readHook: () =>
            {
                harness!.Time.Advance(TimeSpan.FromMinutes(30));
                return Task.CompletedTask;
            },
            chunkSpan: TimeSpan.FromHours(6)
        );
        await harness.SeedAsync();

        ProcessRunSummary summary = (
            await harness.Runner.RunAsync(
                Vessels.Nasha,
                harness.Request(),
                None
            )
        ).Value;

        Assert.Equal(ProcessRunStatus.Done, summary.Status);
        Assert.Empty(harness.Queue.Sent);
    }

    [Fact]
    public async Task ACommandLineRunIsOneRunWithNoLoopLines()
    {
        ProcessHarness harness = null!;
        harness = new ProcessHarness(
            readHook: () =>
            {
                harness!.Time.Advance(TimeSpan.FromMinutes(30));
                return Task.CompletedTask;
            },
            chunkSpan: TimeSpan.FromHours(6)
        );
        await harness.SeedAsync();
        FakeConsole console = new(isInputInteractive: false);
        ProcessCommand command = new(
            harness.PassageLog,
            harness.Runner,
            console,
            HandRun.Guard(console),
            HandRun.Local
        );

        Result result = await command.RunAsync(
            new SegmentRunRequest(Vessels.Nasha) { Apply = true },
            None
        );

        string output = console.Out.ToString()!;
        Assert.True(result.IsSuccess);
        Assert.DoesNotContain("Loop", output, StringComparison.Ordinal);
        Assert.DoesNotContain("more left", output, StringComparison.Ordinal);
        Assert.Contains("Applied.", output, StringComparison.Ordinal);
        Assert.Contains(
            "  Processed up to: "
                + (await LastGpsFixTimeAsync(harness)).ToString(
                    "yyyy-MM-dd'T'HH:mm:ss'Z'",
                    CultureInfo.InvariantCulture
                ),
            output,
            StringComparison.Ordinal
        );
        TrackingRun record = await RecordAsync(harness);
        Assert.Equal(ProcessRunState.Idle, record.State);
        Assert.Null(record.LeaseUntil);
        Assert.Equal(
            await LastGpsFixTimeAsync(harness),
            (
                await harness.Segments.ListAsync(
                    Vessels.Nasha,
                    new SegmentRange(),
                    None
                )
            ).Value.Max(segment => segment.End)
        );
    }

    [Fact]
    public async Task ADryRunPrintsThePinnedEnd()
    {
        ProcessHarness harness = new(chunkSpan: TimeSpan.FromHours(6));
        await harness.SeedAsync();
        FakeConsole console = new(isInputInteractive: false);
        ProcessCommand command = new(
            harness.PassageLog,
            harness.Runner,
            console,
            HandRun.Guard(console),
            HandRun.Local
        );

        Result result = await command.RunAsync(
            new SegmentRunRequest(Vessels.Nasha),
            None
        );

        Assert.True(result.IsSuccess);
        Assert.Contains(
            "  Processed up to: "
                + (await LastGpsFixTimeAsync(harness)).ToString(
                    "yyyy-MM-dd'T'HH:mm:ss'Z'",
                    CultureInfo.InvariantCulture
                ),
            console.Out.ToString()!,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AFailureInACommandLineRunFailsTheCommandAndReleasesTheLease()
    {
        ProcessHarness harness = null!;
        harness = new ProcessHarness(
            readHook: () =>
            {
                harness!.GpsFixReads.ReadError = Error.Conflict(
                    "The GPS fix store is busy."
                );
                return Task.CompletedTask;
            },
            chunkSpan: TimeSpan.FromHours(6)
        );
        await harness.SeedAsync();
        FakeConsole console = new(isInputInteractive: false);
        ProcessCommand command = new(
            harness.PassageLog,
            harness.Runner,
            console,
            HandRun.Guard(console),
            HandRun.Local
        );

        Result result = await command.RunAsync(
            new SegmentRunRequest(Vessels.Nasha) { Apply = true },
            None
        );

        Assert.True(result.IsFailure);
        Assert.Equal(ProcessRunState.Idle, (await RecordAsync(harness)).State);
    }
}
