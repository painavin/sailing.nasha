// Hand runs (#14.5): an applied NashaApp tracking process, public or stats takes the run lock for its one step; a dry run never does.
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Options;

using NashaLib.Common;
using NashaLib.Tracking;

using Xunit;


namespace NashaLib.Tests;

internal static class HandRun
{
    public static IOptions<NashaOptions> Local { get; } = Options.Create(new NashaOptions { Environment = NashaEnvironment.Local });

    public static ProductionGuard Guard(INashaConsole console) =>
        new(console, new FakeTokenCredential(null), Options.Create(new ProductionGuardOptions()));
}

public sealed class HandRunLockFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static ProcessRunRequest Hand => new("local:navin", ProcessRunSource.Cli);

    private static Task HoldLockAsync(ProcessHarness harness) =>
        harness.RunStore.TryWriteAsync(
            Vessels.Nasha,
            new TrackingRun(Vessels.Nasha, ProcessRunState.Running) { StartedAt = ProcessHarness.Now, LeaseUntil = ProcessHarness.Now.AddMinutes(3), Source = ProcessRunSource.Queue },
            null,
            None);

    private static async Task<TrackingRun?> RunRecordAsync(ProcessHarness harness) => (await harness.RunStore.GetAsync(Vessels.Nasha, None)).Value?.Run;

    [Fact]
    public async Task AnAppliedProcessTakesTheLockForTheStepAndReleasesIt()
    {
        TrackingRun? during = null;
        ProcessHarness? harness = null;
        harness = new ProcessHarness(readHook: async () => during = await RunRecordAsync(harness!));
        await harness.SeedAsync();
        FakeConsole console = new(isInputInteractive: false);
        ProcessCommand command = new(harness.PassageLog, harness.Runner, console, HandRun.Guard(console), HandRun.Local);

        Result result = await command.RunAsync(new SegmentRunRequest(Vessels.Nasha) { Apply = true }, None);

        TrackingRun after = (await RunRecordAsync(harness))!;
        Assert.True(result.IsSuccess);
        Assert.Equal((ProcessRunState.Running, ProcessRunSource.Cli), (during!.State, during.Source));
        Assert.StartsWith("local:", during.Actor, StringComparison.Ordinal);
        Assert.NotNull(during.LeaseUntil);
        Assert.Equal((ProcessRunState.Idle, ProcessRunSource.Cli), (after.State, after.Source));
        Assert.Null(after.LeaseUntil);
        Assert.NotEmpty((await harness.Segments.ListAsync(Vessels.Nasha, new SegmentRange(), None)).Value);
    }

    [Fact]
    public async Task TheRunRecordAndTheAuditEntryNameSourceCliAndOnlyTheStep()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();

        Result<SegmentsRun> ran = await harness.Runner.RunHandStepAsync(
            new HandStep<SegmentsRun>(Vessels.Nasha, Hand, "passageLog", token => harness.PassageLog.RunAsync(new SegmentRunRequest(Vessels.Nasha) { Apply = true }, token)),
            None);

        AuditEntry entry = Assert.Single(((InMemoryAuditLog)harness.Audit).Entries, audit => audit.Action == AuditActions.TrackingProcessRun);
        Assert.True(ran.IsSuccess);
        Assert.Equal(["source:cli", "passageLog"], entry.ChangedFields);
        Assert.Equal("local:navin", entry.Actor);
    }

    [Fact]
    public async Task AHeldLockGivesBusyWithTheButtonsWordsAndWritesNothing()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();
        await HoldLockAsync(harness);
        FakeConsole console = new(isInputInteractive: false);
        ProcessCommand process = new(harness.PassageLog, harness.Runner, console, HandRun.Guard(console), HandRun.Local);
        PublicCommand publicCommand = new(harness.PublicPassages, harness.Runner, console, HandRun.Guard(console), HandRun.Local);
        StatsCommand stats = new(harness.LifetimeStats, harness.Runner, console, HandRun.Guard(console), HandRun.Local);

        Result first = await process.RunAsync(new SegmentRunRequest(Vessels.Nasha) { Apply = true }, None);
        Result second = await publicCommand.RunAsync(Vessels.Nasha, new PublicPassagesRunOptions { Apply = true }, None);
        Result third = await stats.RunAsync(Vessels.Nasha, true, None);

        Assert.All([first, second, third], result => Assert.Equal(ErrorKind.Busy, result.Error!.Kind));
        Assert.Equal("Processing is already running for this vessel. Try again in a few minutes.", first.Error!.Message);
        Assert.Empty((await harness.Segments.ListAsync(Vessels.Nasha, new SegmentRange(), None)).Value);
        Assert.Empty(((InMemoryAuditLog)harness.Audit).Entries);
        Assert.Equal(ProcessRunSource.Queue, (await RunRecordAsync(harness))!.Source);
    }

    [Fact]
    public async Task AFailedStepReleasesTheLockAndReturnsItsError()
    {
        ProcessHarness harness = new();

        Result<int> ran = await harness.Runner.RunHandStepAsync(
            new HandStep<int>(Vessels.Nasha, Hand, "passageLog", _ => Task.FromResult<Result<int>>(Error.Validation("no"))), None);

        Assert.Equal(ErrorKind.Validation, ran.Error!.Kind);
        Assert.Equal(ProcessRunState.Idle, (await RunRecordAsync(harness))!.State);
    }

    [Fact]
    public async Task AStepThatThrowsReleasesTheLockAndTheErrorGoesOn()
    {
        ProcessHarness harness = new();

        await Assert.ThrowsAsync<InvalidOperationException>(() => harness.Runner.RunHandStepAsync(
            new HandStep<int>(Vessels.Nasha, Hand, "passageLog", _ => throw new InvalidOperationException("boom")), None));

        Assert.Equal(ProcessRunState.Idle, (await RunRecordAsync(harness))!.State);
    }

    [Fact]
    public async Task ACancelledStepReleasesTheLock()
    {
        ProcessHarness harness = new();
        using CancellationTokenSource cancel = new();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => harness.Runner.RunHandStepAsync(
            new HandStep<int>(
                Vessels.Nasha,
                Hand,
                "passageLog",
                async token =>
                {
                    await cancel.CancelAsync();
                    token.ThrowIfCancellationRequested();
                    return 1;
                }),
            cancel.Token));

        Assert.Equal(ProcessRunState.Idle, (await RunRecordAsync(harness))!.State);
    }

    [Fact]
    public async Task AnAuditThatCantBeWrittenStopsTheStepAndReleasesTheLock()
    {
        ProcessHarness harness = new(audit: new ThrowingAudit());
        bool ran = false;

        await Assert.ThrowsAsync<InvalidOperationException>(() => harness.Runner.RunHandStepAsync(
            new HandStep<int>(Vessels.Nasha, Hand, "passageLog", _ => { ran = true; return Task.FromResult<Result<int>>(1); }), None));

        Assert.False(ran);
        Assert.Equal(ProcessRunState.Idle, (await RunRecordAsync(harness))!.State);
    }

    [Fact]
    public async Task ADryRunNeverTouchesTheLockEvenWhenItIsHeld()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();
        FakeConsole console = new(isInputInteractive: false);
        ProcessCommand process = new(harness.PassageLog, harness.Runner, console, HandRun.Guard(console), HandRun.Local);
        PublicCommand publicCommand = new(harness.PublicPassages, harness.Runner, console, HandRun.Guard(console), HandRun.Local);
        StatsCommand stats = new(harness.LifetimeStats, harness.Runner, console, HandRun.Guard(console), HandRun.Local);

        Result first = await process.RunAsync(new SegmentRunRequest(Vessels.Nasha), None);
        Result second = await publicCommand.RunAsync(Vessels.Nasha, new PublicPassagesRunOptions(), None);
        Result third = await stats.RunAsync(Vessels.Nasha, false, None);
        Assert.Null(await RunRecordAsync(harness));
        await HoldLockAsync(harness);
        Result held = await process.RunAsync(new SegmentRunRequest(Vessels.Nasha), None);

        Assert.All([first, second, third, held], result => Assert.True(result.IsSuccess));
        Assert.Empty(((InMemoryAuditLog)harness.Audit).Entries);
    }

    [Fact]
    public async Task AHandStepKeepsTheLastSummaryAndTheRequestedFlag()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();
        await harness.Runner.RunAsync(Vessels.Nasha, harness.Request(), None);
        await harness.Requests.RequestAsync(Vessels.Nasha, None);
        TrackingRun before = (await RunRecordAsync(harness))!;

        await harness.Runner.RunHandStepAsync(new HandStep<int>(Vessels.Nasha, Hand, "passageLog", _ => Task.FromResult<Result<int>>(1)), None);

        TrackingRun after = (await RunRecordAsync(harness))!;
        Assert.NotNull(before.LastSummary);
        Assert.Equal(before.LastSummary, after.LastSummary);
        Assert.True(after.Requested);
    }

    [Fact]
    public async Task AFullRunAfterAHandStepStillWorksAndQueueAndButtonSourcesAreUnchanged()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();
        await harness.Runner.RunHandStepAsync(new HandStep<int>(Vessels.Nasha, Hand, "passageLog", _ => Task.FromResult<Result<int>>(1)), None);

        Result<ProcessRunSummary> queued = await harness.Runner.RunAsync(Vessels.Nasha, harness.Request(ProcessRunSource.Queue), None);
        Assert.Equal(ProcessRunSource.Queue, (await RunRecordAsync(harness))!.Source);
        Result<ProcessRunSummary> button = await harness.Runner.RunAsync(Vessels.Nasha, harness.Request(), None);

        Assert.True(queued.IsSuccess);
        Assert.True(button.IsSuccess);
        Assert.Equal(ProcessRunSource.Button, (await RunRecordAsync(harness))!.Source);
        Assert.Contains(((InMemoryAuditLog)harness.Audit).Entries, entry => entry.ChangedFields.Contains("source:queue"));
    }

    [Fact]
    public async Task AHeldLockStillMakesTheButtonSayConflictAndAnUnknownVesselIsNotFound()
    {
        ProcessHarness harness = new();
        await HoldLockAsync(harness);

        Result<ProcessRunSummary> button = await harness.Runner.RunAsync(Vessels.Nasha, harness.Request(), None);
        Result<int> unknown = await harness.Runner.RunHandStepAsync(new HandStep<int>("atlantis", Hand, "passageLog", _ => Task.FromResult<Result<int>>(1)), None);

        Assert.Equal(ErrorKind.Conflict, button.Error!.Kind);
        Assert.Equal(ErrorKind.NotFound, unknown.Error!.Kind);
    }

    private sealed class ThrowingAudit : IAuditLog
    {
        public Task AppendAsync(AuditEntry entry, CancellationToken cancellationToken) => throw new InvalidOperationException("audit store down");
    }
}
