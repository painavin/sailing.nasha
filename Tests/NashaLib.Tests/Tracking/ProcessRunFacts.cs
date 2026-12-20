/*
 * Module Name
 *
 *      ProcessRunFacts.cs
 *
 * Abstract
 *
 *      Tests: process run.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// The processing run (D8): the lock and lease, the two steps in order, the
// budget, the audit-first rule, the request flag and the queue handler.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NashaLib.Common;
using NashaLib.Settings;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

internal sealed class RecordingQueue : IProcessQueue
{
    public List<(string Vessel, TimeSpan Delay)> Sent { get; } = [];

    public bool Fail { get; set; }

    public Task SendAsync(
        string vesselId,
        TimeSpan delay,
        CancellationToken cancellationToken
    )
    {
        if (Fail)
        {
            throw new InvalidOperationException("the queue is down");
        }

        Sent.Add((vesselId, delay));
        return Task.CompletedTask;
    }
}

// Counts the reads, can fail them, and runs a hook on each (a test can move the
// clock or set the requested flag in the middle of a step).
internal sealed class CountingGpsFixStore(InMemoryGpsFixStore inner)
    : IGpsFixStore
{
    public Func<Task>? Hook { get; set; }

    // Runs after a read has been answered: a GPS fix arrives while the run
    // works on what it read.
    public Func<Task>? AfterRead { get; set; }

    public Error? ReadError { get; set; }

    // The late-arrival count at the end of a Reprocess fails.
    public Error? CountUpToError { get; set; }

    public int Queries { get; private set; }

    public int GpsFixesRead { get; private set; }

    public void ResetCounts()
    {
        Queries = 0;
        GpsFixesRead = 0;
    }

    public Task<Result> CheckReadyAsync(CancellationToken cancellationToken) =>
        inner.CheckReadyAsync(cancellationToken);

    public Task<Result<GpsFixWriteCounts>> WriteAsync(
        IReadOnlyList<GpsFix> gpsFixes,
        CancellationToken cancellationToken
    ) => inner.WriteAsync(gpsFixes, cancellationToken);

    public async Task<Result<IReadOnlyList<GpsFix>>> ReadAsync(
        GpsFixRangeQuery query,
        CancellationToken cancellationToken
    )
    {
        Queries++;
        if (Hook is not null)
        {
            await Hook();
        }

        if (ReadError is { } error)
        {
            return error;
        }

        Result<IReadOnlyList<GpsFix>> read = await inner.ReadAsync(
            query,
            cancellationToken
        );
        GpsFixesRead += read.IsSuccess ? read.Value.Count : 0;
        if (AfterRead is not null)
        {
            await AfterRead();
        }

        return read;
    }

    public Task<Result<GpsFixTimeBounds?>> TimeBoundsAsync(
        string vesselId,
        CancellationToken cancellationToken
    ) => inner.TimeBoundsAsync(vesselId, cancellationToken);

    public Task<Result<int>> CountUpToAsync(
        string vesselId,
        DateTimeOffset end,
        CancellationToken cancellationToken
    ) =>
        CountUpToError is { } error
            ? Task.FromResult<Result<int>>(error)
            : inner.CountUpToAsync(vesselId, end, cancellationToken);

    public Task<Result<IReadOnlyList<GpsFixCount>>> CountAsync(
        string vesselId,
        string? source,
        CancellationToken cancellationToken
    ) => inner.CountAsync(vesselId, source, cancellationToken);

    public Task<Result<int>> DeleteVesselAsync(
        string vesselId,
        CancellationToken cancellationToken
    ) => inner.DeleteVesselAsync(vesselId, cancellationToken);
}

internal sealed class ProcessHarness
{
    public static readonly DateTimeOffset Now = new(
        2030,
        1,
        10,
        12,
        0,
        0,
        TimeSpan.Zero
    );

    public ProcessHarness(
        ProcessOptions? processOptions = null,
        IAuditLog? audit = null,
        Func<Task>? readHook = null,
        TimeSpan? chunkSpan = null,
        Func<ISegmentStore, ISegmentStore>? wrapSegments = null
    )
    {
        Time = new FakeTimeProvider(Now);
        Audit = audit ?? new InMemoryAuditLog();
        ProcessOptions = processOptions ?? new ProcessOptions();
        GpsFixReads = new CountingGpsFixStore(GpsFixes) { Hook = readHook };
        IGpsFixStore gpsFixes = GpsFixReads;
        SplitRulesSource segmentOptions = TestRules.Source(zone: "UTC");
        TestOptionsMonitor<LifetimeStatsOptions> stats = new(
            new LifetimeStatsOptions()
        );
        SettingsReader settings = new(SettingsStore, Time);
        BoatZones = new FakeZones((_, _) => BoatZoneAnswer);
        BoatZone = new BoatTimeZoneDeriver(
            SettingsStore,
            settings,
            BoatZones,
            Audit,
            Time
        );
        PassageLog = new PassageLogProcessor(
            gpsFixes,
            wrapSegments?.Invoke(Segments) ?? Segments,
            new LegStaySplitter(FakeZones.Always("UTC")),
            NoPositionCountries.Instance,
            Audit,
            segmentOptions,
            settings,
            Time,
            PassageLogLog
        )
        {
            ChunkSpan = chunkSpan ?? PassageLogProcessor.ReadWindow,
        };
        LifetimeStats = new LifetimeStatsProcessor(
            gpsFixes,
            Segments,
            StatsStore,
            Audit,
            stats,
            settings,
            Time
        );
        Runner = new ProcessRunner(
            RunStore,
            PassageLog,
            LifetimeStats,
            BoatZone,
            Audit,
            Time,
            RunnerLog
        );
        Requests = new ProcessRequests(
            RunStore,
            Queue,
            Audit,
            new TestOptionsMonitor<ProcessOptions>(ProcessOptions),
            Time
        );
        Handler = new ProcessRequestHandler(
            Runner,
            Queue,
            new TestOptionsMonitor<ProcessOptions>(ProcessOptions),
            HandlerLog
        );
    }

    public FakeTimeProvider Time { get; }

    public PassageLogProcessor PassageLog { get; }

    public LifetimeStatsProcessor LifetimeStats { get; }

    public IAuditLog Audit { get; }

    public ProcessOptions ProcessOptions { get; }

    public InMemoryGpsFixStore GpsFixes { get; } = new();

    public InMemorySettingsStore SettingsStore { get; } = new();

    // What the boat time zone lookup answers (null: it cannot place the
    // position); BoatZones counts the lookups.
    public string? BoatZoneAnswer { get; set; } = "America/Chicago";

    public FakeZones BoatZones { get; }

    public BoatTimeZoneDeriver BoatZone { get; }

    public CountingGpsFixStore GpsFixReads { get; }

    public InMemorySegmentStore Segments { get; } = new();

    public InMemoryLifetimeStatsStore StatsStore { get; } = new();

    public InMemoryProcessRunStore RunStore { get; } = new();

    public RecordingQueue Queue { get; } = new();

    public FakeLogger<ProcessRunner> RunnerLog { get; } = new();

    public FakeLogger<PassageLogProcessor> PassageLogLog { get; } = new();

    public FakeLogger<ProcessRequestHandler> HandlerLog { get; } = new();

    public ProcessRunner Runner { get; }

    public ProcessRequestHandler Handler { get; }

    public ProcessRequests Requests { get; }

    // A made-up zone; tests assert its name and numbers never reach a summary,
    // a log line or an audit entry.
    public static PublicTrackingOptions WithZone() =>
        new()
        {
            PrivacyZones =
            [
                new PrivacyZoneOptions
                {
                    Name = "Hidden Berth Alpha",
                    Lat = 40.123456,
                    Lon = -70.654321,
                    RadiusNm = 5,
                },
            ],
        };

    public async Task SeedAsync()
    {
        // Two nights and a leg between them, a few days before "now".
        SyntheticTrack track = new SyntheticTrack()
            .Start()
            .Stay(840)
            .Sail(120)
            .Stay(1320);
        await GpsFixes.WriteAsync(track.GpsFixes, CancellationToken.None);
    }

    public ProcessRunRequest Request(
        ProcessRunSource source = ProcessRunSource.Button
    ) => new("owner-1", source);

    public IEnumerable<string> EveryText() =>
        RunnerLog
            .Collector.GetSnapshot()
            .Select(record => record.Message)
            .Concat(
                HandlerLog
                    .Collector.GetSnapshot()
                    .Select(record => record.Message)
            )
            .Concat(
                ((InMemoryAuditLog)Audit).Entries.Select(entry =>
                    JsonSerializer.Serialize(entry)
                )
            );
}

public sealed class ProcessRunFacts
{
    private static CancellationToken None => CancellationToken.None;

    [Fact]
    public async Task ARunDoesTheTwoStepsInOrderAndWritesOneAuditEntryOfFieldNames()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();

        ProcessRunSummary summary = (
            await harness.Runner.RunAsync(
                Vessels.Nasha,
                harness.Request(),
                None
            )
        ).Value;

        Assert.Equal(ProcessRunStatus.Done, summary.Status);
        Assert.Equal(
            ["Passage log", "Lifetime stats"],
            summary.Steps.Select(step => step.Name)
        );
        Assert.All(summary.Steps, step =>
            Assert.Equal(ProcessStepStatus.Done, step.Status)
        );
        Assert.Equal(2, summary.Steps[0].Counts["stays"]);
        Assert.Equal(1, summary.Steps[0].Counts["legs"]);
        Assert.NotEmpty(
            (
                await harness.Segments.ListAsync(
                    Vessels.Nasha,
                    new SegmentRange(),
                    None
                )
            ).Value
        );
        Assert.NotNull(
            (await harness.StatsStore.GetAsync(Vessels.Nasha, None)).Value
        );
        List<AuditEntry> audit = ((InMemoryAuditLog)harness.Audit)
            .Entries.Where(entry =>
                entry.Action == AuditActions.TrackingProcessRun
            )
            .ToList();
        AuditEntry entry = Assert.Single(audit);
        Assert.Equal(
            ("owner-1", "tracking-run:nasha"),
            (entry.Actor, entry.TargetId)
        );
        Assert.Contains("source:button", entry.ChangedFields);
        TrackingRun stored = (
            await harness.RunStore.GetAsync(Vessels.Nasha, None)
        )
            .Value!
            .Run;
        Assert.Equal(ProcessRunState.Idle, stored.State);
        Assert.Equal(ProcessRunStatus.Done, stored.LastSummary!.Status);
    }

    [Fact]
    public async Task AnEmptyLogIsSkippedWithAReason()
    {
        ProcessHarness harness = new();

        ProcessRunSummary summary = (
            await harness.Runner.RunAsync(
                Vessels.Nasha,
                harness.Request(),
                None
            )
        ).Value;

        Assert.Equal(ProcessRunStatus.Skipped, summary.Status);
        Assert.Equal(ProcessRunner.NoPositionsMessage, summary.Message);
    }

    [Fact]
    public async Task AFailedStepStopsTheChainAndNamesTheStep()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();
        // The GPS fix store refusing a read makes step 1 fail.
        harness.GpsFixReads.ReadError = Error.Conflict(
            "The GPS fix store is busy."
        );

        ProcessRunSummary summary = (
            await harness.Runner.RunAsync(
                Vessels.Nasha,
                harness.Request(),
                None
            )
        ).Value;

        Assert.Equal(ProcessRunStatus.Failed, summary.Status);
        Assert.Equal(1, summary.FailedStep);
        Assert.StartsWith(
            "Failed at step 1 (Passage log)",
            summary.Message,
            StringComparison.Ordinal
        );
        Assert.Single(summary.Steps);
        Assert.Null(
            (await harness.StatsStore.GetAsync(Vessels.Nasha, None)).Value
        );
        Assert.Equal(
            ProcessRunState.Idle,
            (await harness.RunStore.GetAsync(Vessels.Nasha, None))
                .Value!
                .Run
                .State
        );
    }

    [Fact]
    public async Task AReprocessFromTheQueueIsRefusedAndOneFromTheButtonReplacesTheOldSegments()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();
        await harness.Segments.UpsertAsync(
            Vessels.Nasha,
            [SegmentStoreContract.Make(-5000)],
            None
        );

        Result<ProcessRunSummary> refused = await harness.Runner.RunAsync(
            Vessels.Nasha,
            new ProcessRunRequest("system", ProcessRunSource.Queue)
            {
                Reprocess = true,
            },
            None
        );
        ProcessRunSummary reprocessed = (
            await harness.Runner.RunAsync(
                Vessels.Nasha,
                new ProcessRunRequest("owner-1", ProcessRunSource.Button)
                {
                    Reprocess = true,
                },
                None
            )
        ).Value;

        Assert.Equal(ErrorKind.Validation, refused.Error!.Kind);
        Assert.Equal(ProcessRunStatus.Done, reprocessed.Status);
        Assert.Contains(((InMemoryAuditLog)harness.Audit).Entries, entry =>
            entry.Action == AuditActions.TrackingProcessReprocess
        );
    }

    [Fact]
    public async Task ALiveRunMakesASecondRequestFailAsAlreadyRunning()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();
        Result<ProcessRunSummary>? second = null;
        ProcessHarness inner = new(readHook: null);
        _ = inner;
        await harness.RunStore.TryWriteAsync(
            Vessels.Nasha,
            new TrackingRun(Vessels.Nasha, ProcessRunState.Running)
            {
                StartedAt = ProcessHarness.Now,
                LeaseUntil = ProcessHarness.Now.AddMinutes(3),
            },
            null,
            None
        );

        second = await harness.Runner.RunAsync(
            Vessels.Nasha,
            harness.Request(),
            None
        );

        Assert.Equal(ErrorKind.Conflict, second.Error!.Kind);
        Assert.Contains(
            "already running",
            second.Error.Message,
            StringComparison.Ordinal
        );
        Assert.Empty(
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
    public async Task AnExpiredLeaseIsTakenOverAndTheTakeoverIsAudited()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();
        await harness.RunStore.TryWriteAsync(
            Vessels.Nasha,
            new TrackingRun(Vessels.Nasha, ProcessRunState.Running)
            {
                StartedAt = ProcessHarness.Now.AddMinutes(-30),
                LeaseUntil = ProcessHarness.Now.AddMinutes(-25),
            },
            null,
            None
        );

        ProcessRunSummary summary = (
            await harness.Runner.RunAsync(
                Vessels.Nasha,
                harness.Request(),
                None
            )
        ).Value;

        Assert.Equal(ProcessRunStatus.Done, summary.Status);
        Assert.Contains(((InMemoryAuditLog)harness.Audit).Entries, entry =>
            entry.Action == AuditActions.TrackingProcessTakeover
        );
    }

    [Fact]
    public async Task ALockHoldsForTheLeaseAndThenAnotherRunTakesItOver()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();
        TrackingRun held = new(Vessels.Nasha, ProcessRunState.Running)
        {
            StartedAt = ProcessHarness.Now,
            LeaseUntil = ProcessHarness.Now + ProcessOptions.Lease,
        };
        await harness.RunStore.TryWriteAsync(Vessels.Nasha, held, null, None);

        harness.Time.Advance(ProcessOptions.Lease - TimeSpan.FromSeconds(1));
        Result<ProcessRunSummary> busy = await harness.Runner.RunAsync(
            Vessels.Nasha,
            harness.Request(),
            None
        );
        harness.Time.Advance(TimeSpan.FromSeconds(2));
        Result<ProcessRunSummary> free = await harness.Runner.RunAsync(
            Vessels.Nasha,
            harness.Request(),
            None
        );

        Assert.Equal(ErrorKind.Conflict, busy.Error!.Kind);
        Assert.True(free.IsSuccess);
    }

    [Fact]
    public async Task AnAuditThatCantBeWrittenFailsTheRunBeforeAnythingIsWritten()
    {
        ProcessHarness harness = new(audit: new ThrowingAuditLog());
        await harness.SeedAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            harness.Runner.RunAsync(Vessels.Nasha, harness.Request(), None)
        );

        Assert.Empty(
            (
                await harness.Segments.ListAsync(
                    Vessels.Nasha,
                    new SegmentRange(),
                    None
                )
            ).Value
        );
        Assert.Null(
            (await harness.StatsStore.GetAsync(Vessels.Nasha, None)).Value
        );
        Assert.Equal(
            ProcessRunState.Idle,
            (await harness.RunStore.GetAsync(Vessels.Nasha, None))
                .Value!
                .Run
                .State
        );
    }

    [Fact]
    public async Task NoSummaryLogLineOrAuditEntryHoldsAPositionOrAZone()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();

        ProcessRunSummary summary = (
            await harness.Runner.RunAsync(
                Vessels.Nasha,
                harness.Request(),
                None
            )
        ).Value;
        await harness.Handler.HandleAsync(Vessels.Nasha, 1, None);

        string everything = string.Join(
            "\n",
            harness.EveryText().Append(JsonSerializer.Serialize(summary))
        );
        Assert.DoesNotContain(
            "Hidden Berth",
            everything,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain("40.1234", everything, StringComparison.Ordinal);
        Assert.DoesNotContain("70.6543", everything, StringComparison.Ordinal);
        Assert.DoesNotContain("-30.0", everything, StringComparison.Ordinal);
        Assert.DoesNotContain("1.00", everything, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "2030-01-01",
            everything,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AnUnknownVesselIsNotFound()
    {
        ProcessHarness harness = new();

        Result<ProcessRunSummary> result = await harness.Runner.RunAsync(
            "atlantis",
            harness.Request(),
            None
        );

        Assert.Equal(ErrorKind.NotFound, result.Error!.Kind);
    }
}

public sealed class ProcessRequestFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static readonly SourceDescriptor _source = new(
        Vessels.Nasha,
        "inreach-1",
        GpsFixSourceKind.Import
    );

    private static (GpsFixIngest Ingest, ProcessHarness Harness) Build(
        IProcessRequests? requests = null
    )
    {
        ProcessHarness harness = new();
        GpsFixIngest ingest = new(
            harness.GpsFixes,
            new InMemoryRawPayloadStore(),
            harness.Audit,
            harness.Time,
            requests ?? harness.Requests
        );
        return (ingest, harness);
    }

    private static IReadOnlyList<GpsFix> MakeGpsFixes(int from, int count)
    {
        SyntheticTrack track = new SyntheticTrack().Start().Sail(count * 5);
        return [.. track.GpsFixes.Skip(from).Take(count)];
    }

    private static Task<Result<GpsFixIngestResult>> Ingest(
        GpsFixIngest ingest,
        IReadOnlyList<GpsFix> gpsFixes
    ) =>
        ingest.IngestAsync(
            new GpsFixIngestRequest(_source, gpsFixes, "checkin"),
            None
        );

    [Fact]
    public async Task TwoWritesInARowSendOneMessageWithTheDelaySettingAsItsDelay()
    {
        (GpsFixIngest ingest, ProcessHarness harness) = Build();

        await Ingest(ingest, MakeGpsFixes(0, 3));
        await Ingest(ingest, MakeGpsFixes(3, 3));

        (string Vessel, TimeSpan Delay) sent = Assert.Single(
            harness.Queue.Sent
        );
        Assert.Equal((Vessels.Nasha, TimeSpan.FromMinutes(5)), sent);
        Assert.True(
            (await harness.RunStore.GetAsync(Vessels.Nasha, None))
                .Value!
                .Run
                .Requested
        );
    }

    [Fact]
    public async Task AWriteOfOnlyDuplicatesRequestsNothing()
    {
        (GpsFixIngest ingest, ProcessHarness harness) = Build();
        await Ingest(ingest, MakeGpsFixes(0, 3));
        await harness.Requests.RequestAsync(Vessels.Nasha, 0, None);
        StoredRun stored = (
            await harness.RunStore.GetAsync(Vessels.Nasha, None)
        ).Value!;
        await harness.RunStore.TryWriteAsync(
            Vessels.Nasha,
            stored.Run with
            {
                Requested = false,
            },
            stored.ETag,
            None
        );
        harness.Queue.Sent.Clear();

        await Ingest(ingest, MakeGpsFixes(0, 3));

        Assert.Empty(harness.Queue.Sent);
        Assert.False(
            (await harness.RunStore.GetAsync(Vessels.Nasha, None))
                .Value!
                .Run
                .Requested
        );
    }

    [Fact]
    public async Task ADryRunRequestsNothing()
    {
        (GpsFixIngest ingest, ProcessHarness harness) = Build();

        await ingest.IngestAsync(
            new GpsFixIngestRequest(_source, MakeGpsFixes(0, 3), "cli")
            {
                DryRun = true,
            },
            None
        );

        Assert.Empty(harness.Queue.Sent);
    }

    [Fact]
    public async Task ManyRequestsAtOnceSendAtMostOneMessage()
    {
        ProcessHarness harness = new();

        await Task.WhenAll(
            Enumerable
                .Range(0, 8)
                .Select(_ =>
                    harness.Requests.RequestAsync(Vessels.Nasha, 0, None)
                )
        );

        Assert.Single(harness.Queue.Sent);
    }

    [Fact]
    public async Task ALostEtagRaceMeansSomeoneElseSetTheFlagSoNothingIsSent()
    {
        ProcessHarness harness = new();
        RaceRunStore racing = new(harness.RunStore);
        ProcessRequests requests = new(
            racing,
            harness.Queue,
            harness.Audit,
            new TestOptionsMonitor<ProcessOptions>(new ProcessOptions()),
            harness.Time
        );

        await requests.RequestAsync(Vessels.Nasha, 0, None);

        Assert.Empty(harness.Queue.Sent);
        Assert.True(
            (await harness.RunStore.GetAsync(Vessels.Nasha, None))
                .Value!
                .Run
                .Requested
        );
    }

    [Fact]
    public async Task AFailedSendFailsLoudlyAuditsItAndUnsetsTheFlag()
    {
        ProcessHarness harness = new();
        harness.Queue.Fail = true;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            harness.Requests.RequestAsync(Vessels.Nasha, 0, None)
        );

        Assert.False(
            (await harness.RunStore.GetAsync(Vessels.Nasha, None))
                .Value!
                .Run
                .Requested
        );
        Assert.Contains(((InMemoryAuditLog)harness.Audit).Entries, entry =>
            entry.Action == AuditActions.TrackingProcessRequestFailed
        );
        harness.Queue.Fail = false;
        await harness.Requests.RequestAsync(Vessels.Nasha, 0, None);
        Assert.Single(harness.Queue.Sent);
    }

    [Fact]
    public async Task TheDelaySettingChangesTheMessageDelay()
    {
        ProcessHarness harness = new(
            processOptions: new ProcessOptions { DelayMinutes = 17 }
        );

        await harness.Requests.RequestAsync(Vessels.Nasha, 0, None);

        Assert.Equal(
            TimeSpan.FromMinutes(17),
            Assert.Single(harness.Queue.Sent).Delay
        );
    }

    [Fact]
    public async Task GpsFixesArrivingDuringARunSetTheFlagAgainAndQueueANewMessage()
    {
        ProcessHarness? harness = null;
        bool armed = true;
        harness = new ProcessHarness(readHook: async () =>
        {
            if (armed)
            {
                armed = false;
                await harness!.Requests.RequestAsync(Vessels.Nasha, 0, None);
            }
        });
        await harness.SeedAsync();
        await harness.Requests.RequestAsync(Vessels.Nasha, 0, None);
        harness.Queue.Sent.Clear();

        await harness.Handler.HandleAsync(Vessels.Nasha, 1, None);

        Assert.Single(harness.Queue.Sent);
        TrackingRun run = (await harness.RunStore.GetAsync(Vessels.Nasha, None))
            .Value!
            .Run;
        Assert.True(run.Requested);
        Assert.Equal(ProcessRunState.Idle, run.State);
    }

    [Fact]
    public void TheMessageBodyIsOnlyTheVessel()
    {
        string json = new ProcessMessage("nasha").ToJson();

        Assert.Equal("""{"vessel":"nasha"}""", json);
        Assert.Equal("nasha", ProcessMessage.Parse(json)!.Vessel);
        Assert.Null(ProcessMessage.Parse("not json"));
    }

    private sealed class RaceRunStore(IProcessRunStore inner) : IProcessRunStore
    {
        public Task<Result<StoredRun?>> GetAsync(
            string vesselId,
            CancellationToken cancellationToken
        ) => inner.GetAsync(vesselId, cancellationToken);

        // Someone else creates the record between our read and our write.
        public async Task<Result<bool>> TryWriteAsync(
            string vesselId,
            TrackingRun run,
            string? ifMatch,
            CancellationToken cancellationToken
        )
        {
            await inner.TryWriteAsync(
                vesselId,
                run,
                ifMatch,
                cancellationToken
            );
            return await inner.TryWriteAsync(
                vesselId,
                run,
                ifMatch,
                cancellationToken
            );
        }
    }
}

public sealed class ProcessHandlerFacts
{
    private static CancellationToken None => CancellationToken.None;

    [Fact]
    public async Task AHeldLockPutsTheMessageBackAfterTheDelayAndStops()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();
        await harness.RunStore.TryWriteAsync(
            Vessels.Nasha,
            new TrackingRun(Vessels.Nasha, ProcessRunState.Running)
            {
                StartedAt = ProcessHarness.Now,
                LeaseUntil = ProcessHarness.Now.AddMinutes(3),
                Requested = true,
            },
            null,
            None
        );

        ProcessHandling handling = await harness.Handler.HandleAsync(
            Vessels.Nasha,
            1,
            None
        );

        Assert.Equal(ProcessHandling.Requeued, handling);
        Assert.Equal(
            (Vessels.Nasha, TimeSpan.FromMinutes(5)),
            Assert.Single(harness.Queue.Sent)
        );
        Assert.Empty(
            (
                await harness.Segments.ListAsync(
                    Vessels.Nasha,
                    new SegmentRange(),
                    None
                )
            ).Value
        );
        Assert.True(
            (await harness.RunStore.GetAsync(Vessels.Nasha, None))
                .Value!
                .Run
                .Requested
        );
    }

    [Fact]
    public async Task ARunFromTheQueueClearsTheFlagAndRunsAsSystem()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();
        await harness.Requests.RequestAsync(Vessels.Nasha, 0, None);

        ProcessHandling handling = await harness.Handler.HandleAsync(
            Vessels.Nasha,
            1,
            None
        );

        TrackingRun run = (await harness.RunStore.GetAsync(Vessels.Nasha, None))
            .Value!
            .Run;
        Assert.Equal(ProcessHandling.Handled, handling);
        Assert.False(run.Requested);
        Assert.Equal(
            ("system", ProcessRunSource.Queue),
            (run.Actor, run.Source)
        );
    }

    [Fact]
    public async Task AFailingStepThrowsSoTheQueueRetriesAndTheThirdTryLogsThePoisonLine()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();
        harness.GpsFixReads.ReadError = Error.Conflict(
            "The GPS fix store is busy."
        );
        await harness.Requests.RequestAsync(Vessels.Nasha, 0, None);

        ProcessStepFailedException first =
            await Assert.ThrowsAsync<ProcessStepFailedException>(() =>
                harness.Handler.HandleAsync(Vessels.Nasha, 1, None)
            );
        Assert.Equal(1, first.Step);
        Assert.DoesNotContain(
            harness.HandlerLog.Collector.GetSnapshot(),
            record =>
                record.Message.Contains(
                    "ProcessRequestPoisoned",
                    StringComparison.Ordinal
                )
        );

        await Assert.ThrowsAsync<ProcessStepFailedException>(() =>
            harness.Handler.HandleAsync(Vessels.Nasha, 3, None)
        );
        FakeLogRecord poison = Assert.Single(
            harness.HandlerLog.Collector.GetSnapshot(),
            record =>
                record.Message.Contains(
                    "ProcessRequestPoisoned",
                    StringComparison.Ordinal
                )
        );
        Assert.Contains("nasha", poison.Message, StringComparison.Ordinal);
        Assert.Contains("step 1", poison.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFailingAuditOnTheLastTryAlsoLogsThePoisonLine()
    {
        ProcessHarness harness = new(audit: new ThrowingAuditLog());
        await harness.SeedAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            harness.Handler.HandleAsync(
                Vessels.Nasha,
                ProcessRequestHandler.MaxAttempts,
                None
            )
        );

        Assert.Contains(harness.HandlerLog.Collector.GetSnapshot(), record =>
            record.Message.Contains(
                "ProcessRequestPoisoned",
                StringComparison.Ordinal
            )
        );
    }

    [Fact]
    public void TheMaxDequeueCountInHostJsonMatchesTheRetryRule()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (
            directory is not null
            && !System.IO.File.Exists(
                System.IO.Path.Combine(directory.FullName, "Nasha.sln")
            )
        )
        {
            directory = directory.Parent;
        }

        using JsonDocument host = JsonDocument.Parse(
            System.IO.File.ReadAllText(
                System.IO.Path.Combine(
                    directory!.FullName,
                    "Webs",
                    "NashaFn",
                    "host.json"
                )
            )
        );

        Assert.Equal(
            ProcessRequestHandler.MaxAttempts,
            host.RootElement.GetProperty("extensions")
                .GetProperty("queues")
                .GetProperty("maxDequeueCount")
                .GetInt32()
        );
    }
}

public sealed class ProcessOptionsFacts
{
    [Fact]
    public void TheDefaultDelayIsFiveMinutes()
    {
        ProcessOptions options = new();

        Assert.Equal(5, options.DelayMinutes);
        Assert.True(
            new ProcessOptionsValidator().Validate(null, options).Succeeded
        );
    }

    [Theory]
    [InlineData("DelayMinutes", 0, false)]
    [InlineData("DelayMinutes", 1, true)]
    [InlineData("DelayMinutes", 60, true)]
    [InlineData("DelayMinutes", 61, false)]
    public void EachSettingIsValidatedAtItsEdges(
        string field,
        int value,
        bool valid
    )
    {
        ProcessOptions options = new();
        typeof(ProcessOptions).GetProperty(field)!.SetValue(options, value);

        ValidateOptionsResult result = new ProcessOptionsValidator().Validate(
            null,
            options
        );

        Assert.Equal(valid, result.Succeeded);
        if (!valid)
        {
            Assert.Contains(
                field,
                result.FailureMessage,
                StringComparison.Ordinal
            );
        }
    }

    [Fact]
    public void TheLeaseIsSixtySecondsAndNotASetting()
    {
        Assert.Equal(TimeSpan.FromSeconds(60), ProcessOptions.Lease);
        Assert.Null(typeof(ProcessOptions).GetProperty("Run" + "LeaseMinutes"));
    }

    [Fact]
    public void TheRemovedTimeBudgetSettingsAreGone()
    {
        Assert.Null(
            typeof(ProcessOptions).GetProperty("Run" + "BudgetSeconds")
        );
        Assert.Null(
            typeof(ProcessOptions).GetProperty("QueueStop" + "MarginSeconds")
        );
        Assert.DoesNotContain(SettingsCatalog.All, setting =>
            setting.Key.EndsWith(
                ":Run" + "BudgetSeconds",
                StringComparison.Ordinal
            )
            || setting.Key.EndsWith(
                ":QueueStop" + "MarginSeconds",
                StringComparison.Ordinal
            )
        );
    }

    [Fact]
    public void AStoredOverrideOfARemovedSettingDoesNotBreakStartup()
    {
        ServiceCollection services = new();
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    [ProcessOptions.SectionName + ":Run" + "BudgetSeconds"] =
                        "240",
                    [
                        ProcessOptions.SectionName
                            + ":QueueStop"
                            + "MarginSeconds"
                    ] = "10",
                }
            )
            .Build();
        services
            .AddOptions<ProcessOptions>()
            .Bind(configuration.GetSection(ProcessOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<
            IValidateOptions<ProcessOptions>,
            ProcessOptionsValidator
        >();
        using ServiceProvider provider = services.BuildServiceProvider();

        ProcessOptions options = provider
            .GetRequiredService<IOptions<ProcessOptions>>()
            .Value;

        Assert.Equal(5, options.DelayMinutes);
    }

    [Fact]
    public void AStoredSummaryThatSaysStoppedStillLoads()
    {
        TrackingRun run = new(Vessels.Nasha, ProcessRunState.Idle)
        {
            LastSummary = new ProcessRunSummary(
                ProcessRunStatus.Stopped,
                DateTimeOffset.UnixEpoch,
                DateTimeOffset.UnixEpoch,
                "Stopped after step 1.",
                []
            ),
        };

        string json = JsonSerializer.Serialize(run);
        TrackingRun back = JsonSerializer.Deserialize<TrackingRun>(json)!;

        Assert.Contains("\"Stopped\"", json, StringComparison.Ordinal);
        Assert.Equal(ProcessRunStatus.Stopped, back.LastSummary!.Status);
        Assert.Contains(
            "stopped part way",
            NashaApi.Apis.ProcessApi.Words(back.LastSummary),
            StringComparison.Ordinal
        );
    }
}

public abstract class ProcessRunStoreContract
{
    private static CancellationToken None => CancellationToken.None;

    private IProcessRunStore? _store;

    protected IProcessRunStore Store => _store ??= CreateStore();

    internal abstract IProcessRunStore CreateStore();

    [Fact]
    public async Task NothingStoredReadsAsNull() =>
        Assert.Null((await Store.GetAsync(Vessels.Nasha, None)).Value);

    [Fact]
    public async Task ACreateThenAMatchingReplaceWorkAndAStaleOneLosesTheRace()
    {
        Result<bool> created = await Store.TryWriteAsync(
            Vessels.Nasha,
            new TrackingRun(Vessels.Nasha, ProcessRunState.Idle)
            {
                Requested = true,
            },
            null,
            None
        );
        Result<bool> second = await Store.TryWriteAsync(
            Vessels.Nasha,
            new TrackingRun(Vessels.Nasha, ProcessRunState.Idle),
            null,
            None
        );
        StoredRun read = (await Store.GetAsync(Vessels.Nasha, None)).Value!;
        Result<bool> replaced = await Store.TryWriteAsync(
            Vessels.Nasha,
            read.Run with
            {
                Requested = false,
            },
            read.ETag,
            None
        );
        Result<bool> stale = await Store.TryWriteAsync(
            Vessels.Nasha,
            read.Run with
            {
                Actor = "x",
            },
            read.ETag,
            None
        );

        Assert.True(created.Value);
        Assert.False(second.Value);
        Assert.True(replaced.Value);
        Assert.False(stale.Value);
        Assert.False(
            (await Store.GetAsync(Vessels.Nasha, None)).Value!.Run.Requested
        );
    }

    [Fact]
    public async Task EveryFieldRoundTripsWithMillisecondTimes()
    {
        ProcessRunSummary summary = new(
            ProcessRunStatus.Stopped,
            ProcessHarness.Now,
            ProcessHarness.Now.AddSeconds(3),
            "Stopped after step 1.",
            [
                new ProcessStepSummary(
                    "Passage log",
                    ProcessStepStatus.Done,
                    "ok",
                    new Dictionary<string, int> { ["legs"] = 2 }
                ),
            ]
        );
        TrackingRun run = new(Vessels.Nasha, ProcessRunState.Running)
        {
            StartedAt = ProcessHarness.Now,
            LeaseUntil = ProcessHarness.Now.AddMinutes(5),
            Actor = "owner-1",
            Source = ProcessRunSource.Button,
            Requested = true,
            RequestedAt = ProcessHarness.Now,
            LastSummary = summary,
        };

        await Store.TryWriteAsync(Vessels.Nasha, run, null, None);
        TrackingRun read = (await Store.GetAsync(Vessels.Nasha, None))
            .Value!
            .Run;

        Assert.Equal(run.State, read.State);
        Assert.Equal(
            (
                run.Actor,
                run.Source,
                run.Requested,
                run.StartedAt,
                run.LeaseUntil
            ),
            (
                read.Actor,
                read.Source,
                read.Requested,
                read.StartedAt,
                read.LeaseUntil
            )
        );
        Assert.Equal(2, read.LastSummary!.Steps[0].Counts["legs"]);
        Assert.Equal(ProcessRunStatus.Stopped, read.LastSummary.Status);
    }

    [Fact]
    public async Task AnUnknownVesselIsRefused() =>
        Assert.Equal(
            ErrorKind.NotFound,
            (await Store.GetAsync("atlantis", None)).Error!.Kind
        );
}

public sealed class InMemoryProcessRunStoreContractFacts
    : ProcessRunStoreContract
{
    internal override IProcessRunStore CreateStore() =>
        new InMemoryProcessRunStore();
}

public sealed class CosmosProcessRunStoreContractFacts : ProcessRunStoreContract
{
    internal override IProcessRunStore CreateStore() =>
        new CosmosProcessRunStore(new FakeLogbookDocuments());
}

public sealed class SqliteProcessRunStoreContractFacts
    : ProcessRunStoreContract,
        IDisposable
{
    private readonly TempSqliteFile _file = new();

    internal override IProcessRunStore CreateStore() =>
        new CosmosProcessRunStore(
            new NashaLib.Logbook.SqliteLogbookDocuments(
                _file.NewDatabase(),
                TimeProvider.System
            )
        );

    public void Dispose() => _file.Dispose();
}
