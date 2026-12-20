/*
 * Module Name
 *
 *      RunLock.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-processing.md section 3.5
 *      docs/architecture/tracking/gps-fix-privacy.md section 9
 *
 * Abstract
 *
 *      The run lock the edit routes take: the hide route, the Stay-kind route
 *      and a save of a setting a run reads. An edit takes the same lock a run
 *      does (a short lease on the run record, holder kind Edit), does its
 *      audit write and its store write, and releases it. While a run or
 *      another edit holds it the answer is Busy. A run asks for the same lock
 *      itself in ProcessRunner; a crash is recovered by the lease lapsing.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Settings;

namespace NashaLib.Tracking;

public sealed class RunLock(
    IProcessRunStore store,
    IAuditLog auditLog,
    TimeProvider timeProvider
)
{
    public const string RunningMessage =
        "Processing is running, try again in a few minutes.";

    [FixedLimit(
        FixedLimitArea.Processing,
        "Tries to take or release the run lock when the record keeps changing",
        "attempts"
    )]
    private const int Attempts = 3;

    // Live: a lock whose lease is still in the future (a run or an edit).
    public static bool IsLive(TrackingRun? run, DateTimeOffset now) =>
        run is { State: ProcessRunState.Running, LeaseUntil: { } until }
        && until > now;

    // A run (not an edit) holds it: what the Process card calls running.
    public static bool IsRun(TrackingRun? run, DateTimeOffset now) =>
        IsLive(run, now) && run is { HolderKind: LockHolderKind.Run };

    // Takes the lock for the vessel, runs the edit and releases it, also
    // when the edit throws. Busy while a run or another edit holds the lock.
    public async Task<Result<T>> EditAsync<T>(
        string vesselId,
        Func<CancellationToken, Task<Result<T>>> edit,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(edit);

        return await EditAllAsync([vesselId], edit, cancellationToken);
    }

    // The same for every known vessel: a setting a run reads is shared by all
    // of them.
    public Task<Result<T>> EditAllAsync<T>(
        Func<CancellationToken, Task<Result<T>>> edit,
        CancellationToken cancellationToken
    ) => EditAllAsync(Vessels.All, edit, cancellationToken);

    private async Task<Result<T>> EditAllAsync<T>(
        IReadOnlyList<string> vesselIds,
        Func<CancellationToken, Task<Result<T>>> edit,
        CancellationToken cancellationToken
    )
    {
        List<(string VesselId, string HolderId)> held = [];
        try
        {
            foreach (string vesselId in vesselIds)
            {
                Result<string> taken = await AcquireAsync(
                    vesselId,
                    cancellationToken
                );
                if (taken.IsFailure)
                {
                    return taken.Error;
                }

                held.Add((vesselId, taken.Value));
            }

            return await edit(cancellationToken);
        }
        finally
        {
            foreach ((string vesselId, string holderId) in held)
            {
                await ReleaseAsync(vesselId, holderId);
            }
        }
    }

    private async Task<Result<string>> AcquireAsync(
        string vesselId,
        CancellationToken cancellationToken
    )
    {
        for (int attemptIdx = 0; attemptIdx < Attempts; attemptIdx++)
        {
            Result<StoredRun?> read = await store.GetAsync(
                vesselId,
                cancellationToken
            );
            if (read.IsFailure)
            {
                return read.Error;
            }

            DateTimeOffset now = timeProvider.GetUtcNow();
            TrackingRun run = read.Value?.Run
                ?? new TrackingRun(vesselId, ProcessRunState.Idle);
            if (IsLive(run, now))
            {
                return Error.Busy(RunningMessage);
            }

            // A run that died leaves the record Running with a lapsed lease:
            // the edit takes it over, and the work that run owed stays owed.
            bool takeover = run.State == ProcessRunState.Running;
            bool crashedRun = takeover && run.HolderKind == LockHolderKind.Run;
            string holderId = Guid.NewGuid().ToString("N");
            Result<bool> written = await store.TryWriteAsync(
                vesselId,
                run with
                {
                    State = ProcessRunState.Running,
                    HolderKind = LockHolderKind.Edit,
                    HolderId = holderId,
                    StartedAt = now,
                    FinishedAt = null,
                    LeaseUntil = now + ProcessOptions.Lease,
                    PositionsPending = run.PositionsPending || crashedRun,
                    StatsPending = run.StatsPending || crashedRun,
                },
                read.Value?.ETag,
                cancellationToken
            );
            if (written.IsFailure)
            {
                return written.Error;
            }

            if (!written.Value)
            {
                continue;
            }

            if (takeover)
            {
                await auditLog.AppendAsync(
                    new AuditEntry(
                        now,
                        "edit",
                        vesselId,
                        AuditActions.TrackingProcessTakeover,
                        TrackingRun.DocumentType,
                        TrackingRun.IdOf(vesselId),
                        ["lease", "edit"]
                    ),
                    cancellationToken
                );
            }

            return holderId;
        }

        return Error.Busy(RunningMessage);
    }

    // Only this holder's own lease is released; flags set meanwhile by the
    // GPS ingest or a button stay.
    private async Task ReleaseAsync(string vesselId, string holderId)
    {
        for (int attemptIdx = 0; attemptIdx < Attempts; attemptIdx++)
        {
            Result<StoredRun?> read = await store.GetAsync(
                vesselId,
                CancellationToken.None
            );
            if (
                read.IsFailure
                || read.Value is not { } stored
                || stored.Run.HolderId != holderId
                || stored.Run.State != ProcessRunState.Running
            )
            {
                return;
            }

            Result<bool> written = await store.TryWriteAsync(
                vesselId,
                stored.Run with
                {
                    State = ProcessRunState.Idle,
                    HolderId = null,
                    HolderKind = LockHolderKind.Run,
                    LeaseUntil = null,
                    FinishedAt = timeProvider.GetUtcNow(),
                },
                stored.ETag,
                CancellationToken.None
            );
            if (written.IsSuccess && written.Value)
            {
                return;
            }
        }
    }
}
