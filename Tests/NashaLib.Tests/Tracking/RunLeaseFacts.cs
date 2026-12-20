/*
 * Module Name
 *
 *      RunLeaseFacts.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-processing.md section 3.5
 *      docs/architecture/tracking/gps-fix-privacy.md section 9
 *
 * Abstract
 *
 *      The run lock is a short lease renewed after every successful
 *      operation, with no timer: the stores a run uses renew it, a lapsed
 *      lease can be taken over, a lost lease stops the run at once, and the
 *      edit routes (hide, Stay kind, a setting a run reads) take the same
 *      lock for their own writes.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Settings;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public sealed class RunLeaseFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static readonly TimeSpan _lease = ProcessOptions.Lease;

    private static readonly IReadOnlySet<Role> _owner = new HashSet<Role>
    {
        Role.Owner,
    };

    private static async Task<TrackingRun> RecordAsync(
        InMemoryProcessRunStore runs,
        string vessel = Vessels.Nasha
    ) => (await runs.GetAsync(vessel, None)).Value!.Run;

    private static async Task<LockLease> HoldAsync(
        InMemoryProcessRunStore runs,
        FakeTimeProvider time,
        string holder = "holder-1"
    )
    {
        await runs.TryWriteAsync(
            Vessels.Nasha,
            new TrackingRun(Vessels.Nasha, ProcessRunState.Running)
            {
                StartedAt = time.GetUtcNow(),
                LeaseUntil = time.GetUtcNow() + _lease,
                HolderId = holder,
            },
            null,
            None
        );
        return new LockLease(
            runs,
            time,
            Vessels.Nasha,
            holder,
            time.GetUtcNow()
        );
    }

    [Fact]
    public async Task TheLeaseIsSixtySecondsAndEveryStoreCallRenewsItOnce()
    {
        InMemoryProcessRunStore runs = new();
        FakeTimeProvider time = new(
            new DateTimeOffset(2031, 6, 1, 0, 0, 0, TimeSpan.Zero)
        );
        LockLease lease = await HoldAsync(runs, time);
        InMemorySegmentStore inner = new();
        LeasedSegmentStore segments = new(inner, lease);
        InMemoryGpsFixStore gpsFixInner = new();
        LeasedGpsFixStore gpsFixes = new(gpsFixInner, lease);
        Segment leg = SegmentStoreContract.Make(0);
        int calls = 0;

        await segments.ListAsync(Vessels.Nasha, new SegmentRange(), None);
        calls++;
        await segments.UpsertAsync(Vessels.Nasha, [leg], None);
        calls++;
        await segments.ListVisibilityAsync(Vessels.Nasha, None);
        calls++;
        await segments.SetPublicVisibleAsync(
            Vessels.Nasha,
            leg.Id,
            false,
            None
        );
        calls++;
        await segments.DeleteAsync(Vessels.Nasha, [leg.Id], None);
        calls++;
        await gpsFixes.TimeBoundsAsync(Vessels.Nasha, None);
        calls++;
        await gpsFixes.CountUpToAsync(Vessels.Nasha, time.GetUtcNow(), None);
        calls++;

        Assert.Equal(TimeSpan.FromSeconds(60), _lease);
        Assert.Equal(calls, lease.Renewals);
        Assert.Equal(
            time.GetUtcNow() + _lease,
            (await RecordAsync(runs)).LeaseUntil
        );
    }

    [Fact]
    public async Task ABatchWriteGoesInSlicesWithARenewalAfterEach()
    {
        InMemoryProcessRunStore runs = new();
        FakeTimeProvider time = new(
            new DateTimeOffset(2031, 6, 1, 0, 0, 0, TimeSpan.Zero)
        );
        LockLease lease = await HoldAsync(runs, time);
        LeasedSegmentStore segments = new(new InMemorySegmentStore(), lease);
        List<Segment> many =
        [
            .. Enumerable
                .Range(0, LeasedCalls.SliceSize * 2 + 1)
                .Select(hour => SegmentStoreContract.Make(hour, hours: 1)),
        ];

        Result<SegmentWriteCounts> written = await segments.UpsertAsync(
            Vessels.Nasha,
            many,
            SegmentUpsertOptions.Default,
            None
        );

        Assert.Equal(many.Count, written.Value.Created);
        Assert.Equal(3, lease.Renewals);
    }

    [Fact]
    public async Task ARenewalIsNotLostToAFlagWrittenOnTheRecordMeanwhile()
    {
        InMemoryProcessRunStore runs = new();
        FakeTimeProvider time = new(
            new DateTimeOffset(2031, 6, 1, 0, 0, 0, TimeSpan.Zero)
        );
        LockLease lease = await HoldAsync(runs, time);
        StoredRun stored = (await runs.GetAsync(Vessels.Nasha, None)).Value!;
        await runs.TryWriteAsync(
            Vessels.Nasha,
            stored.Run with
            {
                Requested = true,
            },
            stored.ETag,
            None
        );
        time.Advance(TimeSpan.FromSeconds(20));

        await lease.RenewAsync(None);

        TrackingRun after = await RecordAsync(runs);
        Assert.True(after.Requested);
        Assert.Equal(time.GetUtcNow() + _lease, after.LeaseUntil);
        Assert.Equal(20_000, lease.LongestGapMs);
    }

    [Fact]
    public async Task ARenewalThatFindsAnotherHolderStopsTheRunAndWritesNothing()
    {
        InMemoryProcessRunStore runs = new();
        FakeTimeProvider time = new(
            new DateTimeOffset(2031, 6, 1, 0, 0, 0, TimeSpan.Zero)
        );
        LockLease lease = await HoldAsync(runs, time);
        StoredRun stored = (await runs.GetAsync(Vessels.Nasha, None)).Value!;
        await runs.TryWriteAsync(
            Vessels.Nasha,
            stored.Run with
            {
                HolderId = "someone-else",
            },
            stored.ETag,
            None
        );
        TrackingRun before = await RecordAsync(runs);

        await Assert.ThrowsAsync<LeaseLostException>(() =>
            lease.RenewAsync(None)
        );
        await Assert.ThrowsAsync<LeaseLostException>(() =>
            lease.RenewAsync(None)
        );

        Assert.Equal(before, await RecordAsync(runs));
        Assert.True(lease.Lost);
    }

    [Fact]
    public async Task ARunReportsItsRenewalsAndTheLongestGapOnTheSummary()
    {
        ProcessHarness? holder = null;
        ProcessHarness harness = new(readHook: () =>
        {
            holder!.Time.Advance(TimeSpan.FromSeconds(7));
            return Task.CompletedTask;
        });
        holder = harness;
        await harness.SeedAsync();

        ProcessRunSummary summary = (
            await harness.Runner.RunAsync(
                Vessels.Nasha,
                harness.Request(),
                None
            )
        ).Value;

        Assert.Equal(ProcessRunStatus.Done, summary.Status);
        Assert.True(summary.Renewals >= 10, summary.Renewals.ToString());
        Assert.True(summary.LongestRenewalGapMs >= 7000);
        Assert.True(summary.LongestRenewalGapMs < _lease.TotalMilliseconds);
        TrackingRun record = await RecordAsync(harness.RunStore);
        Assert.Equal(summary.Renewals, record.LastSummary!.Renewals);
        Assert.Equal(
            summary.LongestRenewalGapMs,
            record.LastSummary.LongestRenewalGapMs
        );
        Assert.Equal(ProcessRunState.Idle, record.State);
        Assert.Null(record.HolderId);
    }

    [Fact]
    public async Task AChunkLineAndTheStartAndEndLinesCarryTheTimingsAndTheGap()
    {
        ProcessHarness harness = new(chunkSpan: TimeSpan.FromHours(12));
        await harness.SeedAsync();

        ProcessRunSummary summary = (
            await harness.Runner.RunAsync(
                Vessels.Nasha,
                new ProcessRunRequest("owner-1", ProcessRunSource.Button)
                {
                    Reprocess = true,
                    ConfirmHiddenLoss = true,
                },
                None
            )
        ).Value;

        Assert.Equal(ProcessRunStatus.Done, summary.Status);
        IReadOnlyList<FakeLogRecord> records =
            harness.PassageLogLog.Collector.GetSnapshot();
        List<FakeLogRecord> chunks =
        [
            .. records.Where(record =>
                record.Message.Contains(" chunk ", StringComparison.Ordinal)
            ),
        ];
        Assert.True(chunks.Count > 2, chunks.Count.ToString());
        Assert.All(chunks, record =>
        {
            IReadOnlyList<KeyValuePair<string, string?>> state =
                record.StructuredState!;
            foreach (
                string name in new[]
                {
                    "RunId",
                    "ChunkIndex",
                    "Vessel",
                    "ReadMs",
                    "SplitMs",
                    "LookupMs",
                    "WriteMs",
                    "LongestGapMs",
                }
            )
            {
                Assert.Contains(state, pair => pair.Key == name);
            }
        });
        Assert.Contains(records, record =>
            record.Message.Contains("start listing", StringComparison.Ordinal)
        );
        Assert.Contains(records, record =>
            record.Message.Contains("end delete", StringComparison.Ordinal)
        );
        Assert.DoesNotContain(records, record =>
            record.Message.Contains("owner-1", StringComparison.Ordinal)
        );
    }

    [Fact]
    public async Task ARunThatStopsRenewingLapsesAtSixtySecondsAndIsTakenOver()
    {
        TaskCompletionSource reached = new(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        TaskCompletionSource gate = new(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        int reads = 0;
        ProcessHarness harness = new(readHook: async () =>
        {
            if (Interlocked.Increment(ref reads) == 1)
            {
                reached.SetResult();
                await gate.Task;
            }
        });
        await harness.SeedAsync();

        // A is the hung (or dead) run: it never gets past its first read.
        Task<Result<ProcessRunSummary>> hung = harness.Runner.RunAsync(
            Vessels.Nasha,
            harness.Request(),
            None
        );
        await reached.Task;
        harness.Time.Advance(_lease - TimeSpan.FromSeconds(1));
        Result<ProcessRunSummary> early = await harness.Runner.RunAsync(
            Vessels.Nasha,
            harness.Request(),
            None
        );
        harness.Time.Advance(TimeSpan.FromSeconds(2));
        Result<ProcessRunSummary> later = await harness.Runner.RunAsync(
            Vessels.Nasha,
            harness.Request(),
            None
        );

        Assert.Equal(ErrorKind.Conflict, early.Error!.Kind);
        Assert.True(later.IsSuccess, later.Error?.Message);
        Assert.Equal(ProcessRunStatus.Done, later.Value.Status);
        Assert.Contains(((InMemoryAuditLog)harness.Audit).Entries, entry =>
            entry.Action == AuditActions.TrackingProcessTakeover
        );

        // The hung run wakes up after the takeover: its next renewal finds
        // the lock gone and it stops.
        gate.SetResult();
        ProcessRunSummary stopped = (await hung).Value;

        Assert.Equal(ProcessRunStatus.Failed, stopped.Status);
        Assert.Contains("lost its lock", stopped.Message);
        Assert.Contains(((InMemoryAuditLog)harness.Audit).Entries, entry =>
            entry.Action == AuditActions.TrackingProcessLeaseLost
        );
        Assert.Equal(
            ProcessRunState.Idle,
            (await RecordAsync(harness.RunStore)).State
        );
    }

    [Fact]
    public async Task ALostLeaseStopsTheRunAtOnceAtEveryStoreCallIndex()
    {
        int total = await CountSegmentCallsAsync();
        Assert.True(total > 4, total.ToString());

        for (int callIdx = 0; callIdx < total; callIdx++)
        {
            InjectingSegmentStore? injecting = null;
            ProcessHarness harness = new(wrapSegments: store =>
                injecting = new InjectingSegmentStore(store)
            );
            await harness.SeedAsync();
            injecting!.InjectAt = callIdx;
            injecting.Inject = async () =>
            {
                StoredRun stored = (
                    await harness.RunStore.GetAsync(Vessels.Nasha, None)
                ).Value!;
                await harness.RunStore.TryWriteAsync(
                    Vessels.Nasha,
                    stored.Run with
                    {
                        HolderId = "someone-else",
                        HolderKind = LockHolderKind.Edit,
                    },
                    stored.ETag,
                    None
                );
            };

            ProcessRunSummary summary = (
                await harness.Runner.RunAsync(
                    Vessels.Nasha,
                    harness.Request(),
                    None
                )
            ).Value;

            Assert.Equal(ProcessRunStatus.Failed, summary.Status);
            Assert.Contains("lost its lock", summary.Message);
            Assert.Equal(callIdx + 1, injecting.Calls);
            TrackingRun record = await RecordAsync(harness.RunStore);
            Assert.Equal("someone-else", record.HolderId);
            Assert.Null(
                (await harness.StatsStore.GetAsync(Vessels.Nasha, None)).Value
            );
        }
    }

    private static async Task<int> CountSegmentCallsAsync()
    {
        InjectingSegmentStore? injecting = null;
        ProcessHarness harness = new(wrapSegments: store =>
            injecting = new InjectingSegmentStore(store)
        );
        await harness.SeedAsync();
        Result<ProcessRunSummary> ran = await harness.Runner.RunAsync(
            Vessels.Nasha,
            harness.Request(),
            None
        );
        Assert.True(ran.IsSuccess, ran.Error?.Message);
        return injecting!.Calls;
    }

    [Fact]
    public async Task AFailedReprocessThatLostItsLockStaysAbortedAndIsNotRetried()
    {
        InjectingSegmentStore? injecting = null;
        ProcessHarness harness = new(wrapSegments: store =>
            injecting = new InjectingSegmentStore(store)
        );
        await harness.SeedAsync();
        await harness.Requests.RequestPressAsync(
            Vessels.Nasha,
            new ProcessPress("owner-1")
            {
                Reprocess = true,
                ConfirmHiddenLoss = true,
            },
            None
        );
        injecting!.InjectAt = 1;
        injecting.Inject = async () =>
        {
            StoredRun stored = (
                await harness.RunStore.GetAsync(Vessels.Nasha, None)
            ).Value!;
            await harness.RunStore.TryWriteAsync(
                Vessels.Nasha,
                stored.Run with
                {
                    HolderId = "someone-else",
                },
                stored.ETag,
                None
            );
        };

        ProcessHandling handled = await harness.Handler.HandleAsync(
            Vessels.Nasha,
            1,
            None
        );

        Assert.Equal(ProcessHandling.Handled, handled);
        Assert.Contains(harness.HandlerLog.Collector.GetSnapshot(), record =>
            record.Message.Contains(
                "ProcessRequestPoisoned",
                StringComparison.Ordinal
            )
        );
    }

    [Fact]
    public async Task AHideIsRefusedBusyAtTheFinalDeleteOfAReprocess()
    {
        InjectingSegmentStore? injecting = null;
        ProcessHarness harness = new(wrapSegments: store =>
            injecting = new InjectingSegmentStore(store)
        );
        await harness.SeedAsync();
        await harness.Requests.RequestPressAsync(
            Vessels.Nasha,
            new ProcessPress("owner-1")
            {
                Reprocess = true,
                ConfirmHiddenLoss = true,
            },
            None
        );
        Result<PassageVisibilityResponse>? refused = null;
        injecting!.BeforeDelete = async () =>
        {
            Segment leg = (
                await harness.Segments.ListAsync(
                    Vessels.Nasha,
                    new SegmentRange(),
                    None
                )
            ).Value.First(segment => segment.Kind == SegmentKind.Leg);
            refused = await new PassageVisibilityApi(
                harness.Segments,
                new NoCache(),
                new InMemoryAuditLog(),
                new RunLock(
                    harness.RunStore,
                    new InMemoryAuditLog(),
                    harness.Time
                ),
                new RoleGuard(),
                harness.Time
            ).SetAsync(
                LogbookApiFixture.Owner,
                leg.Id,
                new PassageVisibilityRequest(false),
                None
            );
        };

        await harness.Handler.HandleAsync(Vessels.Nasha, 1, None);

        Assert.NotNull(refused);
        Assert.Equal(ErrorKind.Busy, refused.Error!.Kind);
    }

    // The edit routes.
    private sealed class CapturingAudit(
        InMemoryProcessRunStore runs,
        List<TrackingRun> seen
    ) : IAuditLog
    {
        public InMemoryAuditLog Inner { get; } = new();

        public async Task AppendAsync(
            AuditEntry entry,
            CancellationToken cancellationToken
        )
        {
            foreach (string vessel in Vessels.All)
            {
                StoredRun? stored = (
                    await runs.GetAsync(vessel, cancellationToken)
                ).Value;
                if (stored is not null)
                {
                    seen.Add(stored.Run);
                }
            }

            await Inner.AppendAsync(entry, cancellationToken);
        }
    }

    private static readonly DateTimeOffset _now = new(
        2026,
        12,
        19,
        12,
        0,
        0,
        TimeSpan.Zero
    );

    private sealed class NoCache : IPublicAnswerCache
    {
        public void Clear() { }
    }

    private sealed class NoRequests : IProcessRequests
    {
        public Task RequestPressAsync(
            string vesselId,
            ProcessPress press,
            CancellationToken cancellationToken
        ) => Task.CompletedTask;

        public Task RequestAsync(
            string vesselId,
            int lateGpsFixes,
            CancellationToken cancellationToken
        ) => Task.CompletedTask;

        public Task RequestNowAsync(
            string vesselId,
            CancellationToken cancellationToken
        ) => Task.CompletedTask;
    }

    [Theory]
    [InlineData("hide")]
    [InlineData("kind")]
    [InlineData("setting")]
    public async Task AnEditRouteHoldsTheLockForItsWriteAndReleasesIt(
        string route
    )
    {
        InMemoryProcessRunStore runs = new();
        FakeTimeProvider time = new(_now);
        List<TrackingRun> seen = [];
        CapturingAudit audit = new(runs, seen);
        RunLock guard = new(runs, audit.Inner, time);
        InMemorySegmentStore segments = new();
        Segment leg = SegmentStoreContract.Make(5);
        Segment stay = SegmentStoreContract.Make(0, SegmentKind.Stay);
        await segments.UpsertAsync(Vessels.Nasha, [stay, leg], None);
        bool ok;
        if (route == "hide")
        {
            ok = (
                await new PassageVisibilityApi(
                    segments,
                    new NoCache(),
                    audit,
                    guard,
                    new RoleGuard(),
                    time
                ).SetAsync(
                    LogbookApiFixture.Owner,
                    leg.Id,
                    new PassageVisibilityRequest(false),
                    None
                )
            ).IsSuccess;
        }
        else if (route == "kind")
        {
            ok = (
                await new StayKindApi(
                    segments,
                    new NoCache(),
                    new NoRequests(),
                    audit,
                    guard,
                    new RoleGuard(),
                    time
                ).SetAsync(
                    LogbookApiFixture.Owner,
                    stay.Id,
                    new StayKindRequest(StayKind.Mooring),
                    None
                )
            ).IsSuccess;
        }
        else
        {
            InMemorySettingsStore store = new();
            SettingsService service = new(
                store,
                new SettingsReader(store, time),
                audit,
                [],
                [],
                time,
                runLock: guard
            );
            string key = SegmentOptions.SectionName + ":StayDiameterM";
            string etag = (await service.GetAsync(_owner, key, None))
                .Value
                .ETag;
            ok = (
                await service.SaveAsync(
                    new SettingsEdit("actor-1", _owner, key, etag)
                    {
                        Confirm = true,
                    },
                    JsonValue.Create(500),
                    None
                )
            ).IsSuccess;
        }

        Assert.True(ok);
        Assert.Contains(seen, run =>
            run
                is {
                    State: ProcessRunState.Running,
                    HolderKind: LockHolderKind.Edit,
                    HolderId: not null,
                }
            && run.LeaseUntil == time.GetUtcNow() + _lease
        );
        foreach (string vessel in Vessels.All)
        {
            TrackingRun? after = (await runs.GetAsync(vessel, None)).Value?.Run;
            if (route != "setting" && vessel != Vessels.Nasha)
            {
                continue;
            }

            Assert.Equal(ProcessRunState.Idle, after!.State);
            Assert.Null(after.HolderId);
            Assert.Null(after.LeaseUntil);
        }
    }

    [Fact]
    public async Task AnEditThatThrowsStillReleasesTheLock()
    {
        InMemoryProcessRunStore runs = new();
        FakeTimeProvider time = new(_now);
        RunLock guard = new(runs, new InMemoryAuditLog(), time);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            guard.EditAsync<int>(
                Vessels.Nasha,
                _ => throw new InvalidOperationException("the write failed"),
                None
            )
        );

        TrackingRun after = await RecordAsync(runs);
        Assert.Equal(ProcessRunState.Idle, after.State);
        Assert.Null(after.HolderId);
    }

    [Fact]
    public async Task WhileAnEditHoldsTheLockASecondEditAndASettingSaveAnswerBusy()
    {
        InMemoryProcessRunStore runs = new();
        FakeTimeProvider time = new(_now);
        RunLock guard = new(runs, new InMemoryAuditLog(), time);
        Result<int>? second = null;
        Result<SettingState>? save = null;

        Result<int> first = await guard.EditAsync<int>(
            Vessels.Nasha,
            async token =>
            {
                second = await guard.EditAsync(
                    Vessels.Nasha,
                    _ => Task.FromResult<Result<int>>(2),
                    token
                );
                InMemorySettingsStore store = new();
                SettingsService service = new(
                    store,
                    new SettingsReader(store, time),
                    new InMemoryAuditLog(),
                    [],
                    [],
                    time,
                    runLock: guard
                );
                string key = SegmentOptions.SectionName + ":StayDiameterM";
                string etag = (await service.GetAsync(_owner, key, token))
                    .Value
                    .ETag;
                save = await service.SaveAsync(
                    new SettingsEdit("actor-1", _owner, key, etag)
                    {
                        Confirm = true,
                    },
                    JsonValue.Create(500),
                    token
                );
                return Result.Success(1);
            },
            None
        );

        Assert.Equal(1, first.Value);
        Assert.Equal(ErrorKind.Busy, second!.Error!.Kind);
        Assert.Equal(RunLock.RunningMessage, second.Error.Message);
        Assert.Equal(ErrorKind.Busy, save!.Error!.Kind);
    }

    [Fact]
    public async Task AnEditTakesOverACrashedRunAndTheWorkItOwedStaysOwed()
    {
        InMemoryProcessRunStore runs = new();
        FakeTimeProvider time = new(_now);
        InMemoryAuditLog audit = new();
        RunLock guard = new(runs, audit, time);
        await runs.TryWriteAsync(
            Vessels.Nasha,
            new TrackingRun(Vessels.Nasha, ProcessRunState.Running)
            {
                StartedAt = _now.AddMinutes(-5),
                LeaseUntil = _now.AddSeconds(-1),
                HolderId = "dead-run",
            },
            null,
            None
        );

        Result<int> edit = await guard.EditAsync(
            Vessels.Nasha,
            _ => Task.FromResult<Result<int>>(1),
            None
        );

        Assert.True(edit.IsSuccess);
        TrackingRun after = await RecordAsync(runs);
        Assert.Equal(ProcessRunState.Idle, after.State);
        Assert.True(after.PositionsPending);
        Assert.True(after.StatsPending);
        Assert.Contains(audit.Entries, entry =>
            entry.Action == AuditActions.TrackingProcessTakeover
        );
    }

    [Fact]
    public async Task AReprocessRequestedDuringAnEditIsKeptAndRunsAfterwards()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();
        RunLock guard = new(harness.RunStore, harness.Audit, harness.Time);
        ProcessHandling? during = null;

        await guard.EditAsync<int>(
            Vessels.Nasha,
            async token =>
            {
                await harness.Requests.RequestPressAsync(
                    Vessels.Nasha,
                    new ProcessPress("owner-1")
                    {
                        Reprocess = true,
                        ConfirmHiddenLoss = true,
                    },
                    token
                );
                during = await harness.Handler.HandleAsync(
                    Vessels.Nasha,
                    1,
                    token
                );
                return Result.Success(1);
            },
            None
        );

        Assert.Equal(ProcessHandling.Requeued, during);
        TrackingRun kept = await RecordAsync(harness.RunStore);
        Assert.True(kept.ReprocessRequested);
        Assert.Equal(ProcessRunState.Idle, kept.State);

        ProcessHandling after = await harness.Handler.HandleAsync(
            Vessels.Nasha,
            1,
            None
        );

        Assert.Equal(ProcessHandling.Handled, after);
        TrackingRun done = await RecordAsync(harness.RunStore);
        Assert.False(done.ReprocessRequested);
        Assert.True(done.LastSummary!.Reprocess);
        Assert.Equal(ProcessRunStatus.Done, done.LastSummary.Status);
    }

    [Fact]
    public async Task ARoleOutsideTheListIsForbiddenBeforeTheLockIsLookedAt()
    {
        InMemoryProcessRunStore runs = new();
        FakeTimeProvider time = new(_now);
        await HoldAsync(runs, time);
        InMemorySegmentStore segments = new();
        Segment leg = SegmentStoreContract.Make(5);
        await segments.UpsertAsync(Vessels.Nasha, [leg], None);

        Result<PassageVisibilityResponse> refused =
            await new PassageVisibilityApi(
                segments,
                new NoCache(),
                new InMemoryAuditLog(),
                new RunLock(runs, new InMemoryAuditLog(), time),
                new RoleGuard(),
                time
            ).SetAsync(
                LogbookApiFixture.As(LogbookCaller.Editor),
                leg.Id,
                new PassageVisibilityRequest(false),
                None
            );

        Assert.Equal(ErrorKind.Forbidden, refused.Error!.Kind);
    }
}
