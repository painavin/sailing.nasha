// What a queued, button or command-line run does (open items #85, #86 and the
// queue budget): the pending flags, the recount that reads no GPS fix, the late
// GPS fix signal, and a run that stops a margin before its budget, writes what
// it finished and queues the rest. Positions are synthetic.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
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

    private static ProcessOptions Budget(
        int budgetSeconds = 20,
        int marginSeconds = 10
    ) =>
        new()
        {
            RunBudgetSeconds = budgetSeconds,
            QueueStopMarginSeconds = marginSeconds,
        };

    [Fact]
    public async Task ANewGpsFixRequestSetsPositionsPendingAndAddsTheLateCountWithOneMessage()
    {
        ProcessHarness harness = new();

        await harness.Requests.RequestAsync(Vessels.Nasha, 2, None);
        await harness.Requests.RequestAsync(Vessels.Nasha, 0, None);
        await harness.Requests.RequestAsync(Vessels.Nasha, 3, None);

        TrackingRun run = await RecordAsync(harness);
        Assert.Equal(
            (true, true, 5),
            (run.PositionsPending, run.Requested, run.LateGpsFixes)
        );
        Assert.Single(harness.Queue.Sent);
    }

    [Fact]
    public async Task AStatsOnlyRequestRecordsNoPositionsAndAGpsFixRequestThenAddsThemWithoutAnotherMessage()
    {
        ProcessHarness harness = new();

        await harness.Requests.RequestNowAsync(Vessels.Nasha, None);
        TrackingRun statsOnly = await RecordAsync(harness);
        await harness.Requests.RequestAsync(Vessels.Nasha, 0, None);
        TrackingRun both = await RecordAsync(harness);

        Assert.Equal(
            (true, false),
            (statsOnly.StatsPending, statsOnly.PositionsPending)
        );
        Assert.Equal((true, true), (both.StatsPending, both.PositionsPending));
        Assert.Single(harness.Queue.Sent);
        Assert.Equal(TimeSpan.Zero, harness.Queue.Sent[0].Delay);
    }

    [Fact]
    public async Task AStayKindChangeRecountsTheNightsAndReadsNoGpsFixAtAll()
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
        await harness.Requests.RequestNowAsync(Vessels.Nasha, None);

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
        Assert.Equal(ProcessStepStatus.Skipped, summary.Steps[0].Status);
        Assert.Equal(ProcessStepStatus.Done, summary.Steps[1].Status);
        Assert.False((await RecordAsync(harness)).StatsPending);
    }

    [Fact]
    public async Task AFailingPassageLogDoesNotBlockAStatsOnlyRecount()
    {
        ProcessHarness harness = await SeededAndProcessedAsync();
        harness.GpsFixReads.ReadError = Error.Conflict(
            "The GPS fix store is busy."
        );
        await harness.Requests.RequestNowAsync(Vessels.Nasha, None);

        ProcessHandling handled = await harness.Handler.HandleAsync(
            Vessels.Nasha,
            1,
            None
        );

        Assert.Equal(ProcessHandling.Handled, handled);
        Assert.Equal(
            ProcessRunStatus.Done,
            (await RecordAsync(harness)).LastSummary!.Status
        );
    }

    [Fact]
    public async Task ARequestForGpsFixesAfterAStatsOnlyOneRunsBothSteps()
    {
        ProcessHarness harness = await SeededAndProcessedAsync();
        await harness.Requests.RequestNowAsync(Vessels.Nasha, None);
        await harness.Requests.RequestAsync(Vessels.Nasha, 0, None);

        await harness.Handler.HandleAsync(Vessels.Nasha, 1, None);

        TrackingRun run = await RecordAsync(harness);
        Assert.All(run.LastSummary!.Steps, step =>
            Assert.Equal(ProcessStepStatus.Done, step.Status)
        );
        Assert.Equal((false, false), (run.PositionsPending, run.StatsPending));
    }

    [Fact]
    public async Task APassageLogThatFailsStaysOwedAndTheRetryDoesIt()
    {
        ProcessHarness harness = await SeededAndProcessedAsync();
        harness.GpsFixReads.ReadError = Error.Conflict(
            "The GPS fix store is busy."
        );
        await harness.Requests.RequestAsync(Vessels.Nasha, 0, None);
        await Assert.ThrowsAsync<ProcessStepFailedException>(() =>
            harness.Handler.HandleAsync(Vessels.Nasha, 1, None)
        );

        Assert.True((await RecordAsync(harness)).PositionsPending);

        harness.GpsFixReads.ReadError = null;
        await harness.Handler.HandleAsync(Vessels.Nasha, 2, None);

        TrackingRun done = await RecordAsync(harness);
        Assert.Equal(
            (false, ProcessRunStatus.Done),
            (done.PositionsPending, done.LastSummary!.Status)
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
        Assert.Equal((true, true), (run.PositionsPending, run.Requested));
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
        Assert.False(run.PositionsPending);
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

    [Fact]
    public async Task ARunStopsAMarginBeforeItsBudgetWritesWhatItFinishedAndQueuesTheRest()
    {
        ProcessHarness harness = null!;
        int secondsPerRead = 4;
        harness = new ProcessHarness(
            Budget(),
            readHook: () =>
            {
                harness!.Time.Advance(TimeSpan.FromSeconds(secondsPerRead));
                return Task.CompletedTask;
            },
            chunkSpan: TimeSpan.FromHours(6)
        );
        await harness.SeedAsync();
        await harness.Requests.RequestAsync(Vessels.Nasha, 0, None);
        harness.Queue.Sent.Clear();

        await harness.Handler.HandleAsync(Vessels.Nasha, 1, None);

        TrackingRun run = await RecordAsync(harness);
        ProcessStepSummary log = run.LastSummary!.Steps[0];
        Assert.Equal(ProcessRunStatus.Stopped, run.LastSummary.Status);
        Assert.InRange(log.Counts["chunks"], 1, 4);
        Assert.NotEmpty(
            (
                await harness.Segments.ListAsync(
                    Vessels.Nasha,
                    new SegmentRange(),
                    None
                )
            ).Value
        );
        Assert.Equal((true, true), (run.PositionsPending, run.StatsPending));
        Assert.Equal([(Vessels.Nasha, TimeSpan.Zero)], harness.Queue.Sent);
        Assert.Null(
            (await harness.StatsStore.GetAsync(Vessels.Nasha, None)).Value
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
    public async Task ARunThatStopsTwiceThenFinishesCoversAllTheGpsFixes()
    {
        ProcessHarness harness = null!;
        int runsThatAreSlow = 2;
        int slowSeconds = 4;
        harness = new ProcessHarness(
            Budget(),
            readHook: () =>
            {
                harness!.Time.Advance(
                    TimeSpan.FromSeconds(runsThatAreSlow > 0 ? slowSeconds : 0)
                );
                return Task.CompletedTask;
            },
            chunkSpan: TimeSpan.FromHours(6)
        );
        await harness.SeedAsync();
        await harness.Requests.RequestAsync(Vessels.Nasha, 0, None);
        int stops = 0;

        for (int attempt = 1; attempt <= 6; attempt++)
        {
            await harness.Handler.HandleAsync(Vessels.Nasha, 1, None);
            TrackingRun run = await RecordAsync(harness);
            if (run.LastSummary!.Status == ProcessRunStatus.Stopped)
            {
                stops++;
                runsThatAreSlow--;
                continue;
            }

            break;
        }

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
        Assert.Equal(2, stops);
        TrackingRun finished = await RecordAsync(harness);
        Assert.Equal(
            (ProcessRunStatus.Done, false, false),
            (
                finished.LastSummary!.Status,
                finished.PositionsPending,
                finished.StatsPending
            )
        );
        Assert.NotNull(
            (await harness.StatsStore.GetAsync(Vessels.Nasha, None)).Value
        );
    }

    [Fact]
    public async Task AFailureToRequeueIsLoudSoTheQueueRetriesAndInTheEndPoisonsTheMessage()
    {
        ProcessHarness harness = null!;
        harness = new ProcessHarness(
            Budget(),
            readHook: () =>
            {
                harness!.Time.Advance(TimeSpan.FromSeconds(4));
                return Task.CompletedTask;
            },
            chunkSpan: TimeSpan.FromHours(6)
        );
        await harness.SeedAsync();
        await harness.Requests.RequestAsync(Vessels.Nasha, 0, None);
        harness.Queue.Fail = true;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            harness.Handler.HandleAsync(Vessels.Nasha, 1, None)
        );

        Assert.Contains(((InMemoryAuditLog)harness.Audit).Entries, entry =>
            entry.Action == AuditActions.TrackingProcessRequestFailed
        );
        Assert.True((await RecordAsync(harness)).PositionsPending);
    }

    [Fact]
    public async Task TheButtonStopsAtTheSameMarginAndQueuesNothing()
    {
        ProcessHarness harness = null!;
        harness = new ProcessHarness(
            Budget(),
            readHook: () =>
            {
                harness!.Time.Advance(TimeSpan.FromSeconds(4));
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

        Assert.Equal(ProcessRunStatus.Stopped, summary.Status);
        Assert.Empty(harness.Queue.Sent);
        Assert.Contains(
            "Press Process positions again",
            NashaApi.Apis.ProcessApi.Words(summary),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AStoppedRunsSummaryAuditAndLogCarryCountsAndWordsOnly()
    {
        ProcessHarness harness = null!;
        harness = new ProcessHarness(
            Budget(),
            readHook: () =>
            {
                harness!.Time.Advance(TimeSpan.FromSeconds(4));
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
    public async Task ARebuildThatFinishedClearsTheLateGpsFixesItCountedAtItsStart()
    {
        ProcessHarness harness = await SeededAndProcessedAsync();
        await harness.Requests.RequestAsync(Vessels.Nasha, 4, None);

        await harness.Runner.RunAsync(
            Vessels.Nasha,
            new ProcessRunRequest("owner-1", ProcessRunSource.Button)
            {
                Rebuild = true,
                ConfirmHiddenLoss = true,
            },
            None
        );

        Assert.Equal(0, (await RecordAsync(harness)).LateGpsFixes);

        await harness.Requests.RequestAsync(Vessels.Nasha, 2, None);
        await harness.Runner.RunAsync(Vessels.Nasha, harness.Request(), None);

        Assert.Equal(2, (await RecordAsync(harness)).LateGpsFixes);
    }

    [Fact]
    public async Task ACommandLineRunThatNeedsThreeLoopsFinishesInOneInvocationAndPrintsThreeLoopLines()
    {
        ProcessHarness harness = null!;
        int slowReads = 0;
        harness = new ProcessHarness(
            Budget(),
            readHook: () =>
            {
                // The first two loops each use up the time; the third finds the
                // clock still.
                if (slowReads < 8)
                {
                    slowReads++;
                    harness!.Time.Advance(TimeSpan.FromSeconds(4));
                }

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
        Assert.True(
            output
                .Split('\n')
                .Count(line =>
                    line.StartsWith("Loop ", StringComparison.Ordinal)
                ) >= 3,
            output
        );
        Assert.Contains(
            "nothing left to process",
            output,
            StringComparison.Ordinal
        );
        Assert.Contains("more left", output, StringComparison.Ordinal);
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
    public async Task AFailureInTheSecondLoopStopsTheCommandWithTheErrorAndTheLeaseIsReleasedBetweenLoops()
    {
        ProcessHarness harness = null!;
        int reads = 0;
        List<ProcessRunState> statesSeen = [];
        harness = new ProcessHarness(
            Budget(),
            readHook: async () =>
            {
                reads++;
                harness!.Time.Advance(TimeSpan.FromSeconds(4));
                statesSeen.Add((await RecordAsync(harness)).State);
                if (reads > 6)
                {
                    harness.GpsFixReads.ReadError = Error.Conflict(
                        "The GPS fix store is busy."
                    );
                }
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
        Assert.Contains(
            "Loop 1",
            console.Out.ToString(),
            StringComparison.Ordinal
        );
        Assert.Equal(ProcessRunState.Idle, (await RecordAsync(harness)).State);
        Assert.All(statesSeen, state =>
            Assert.Equal(ProcessRunState.Running, state)
        );
    }
}
