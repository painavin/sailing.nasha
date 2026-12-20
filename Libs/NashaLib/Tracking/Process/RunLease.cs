/*
 * Module Name
 *
 *      RunLease.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-processing.md section 3.5
 *
 * Abstract
 *
 *      The lease a run holds on its vessel's run record: short (a constant),
 *      renewed after every successful operation of the run by a
 *      compare-and-swap on the record's ETag, never by a timer. A run whose
 *      renewal finds the record owned by another holder stops at once
 *      (LeaseLostException); a hung run stops renewing and its lease lapses
 *      on its own.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Settings;

namespace NashaLib.Tracking;

// What the processors and their store wrappers need of a lease.
public interface IRunLease
{
    // The holder id of the lock, used as the run id in the telemetry lines.
    string RunId { get; }

    // Renewals so far, and the longest time between two of them (or between
    // taking the lease and the first one), in milliseconds.
    int Renewals { get; }

    long LongestGapMs { get; }

    // Throws LeaseLostException when the lock is no longer this holder's.
    Task RenewAsync(CancellationToken cancellationToken);
}

// For a processor called with no lock (a unit test, a dry run).
public sealed class NoRunLease : IRunLease
{
    public static readonly NoRunLease Instance = new();

    public string RunId => "none";

    public int Renewals => 0;

    public long LongestGapMs => 0;

    public Task RenewAsync(CancellationToken cancellationToken) =>
        Task.CompletedTask;
}

// The run's lock is gone: another holder owns the record, or it could not be
// renewed. Not a cancel by the Owner: the lock failed.
public sealed class LeaseLostException(string vesselId, string reason)
    : Exception(
        $"The run for {vesselId} lost its lock and stopped without writing anything more: {reason}"
    )
{
    public string VesselId { get; } = vesselId;

    public string Reason { get; } = reason;
}

public sealed class LockLease(
    IProcessRunStore store,
    TimeProvider timeProvider,
    string vesselId,
    string holderId,
    DateTimeOffset takenAt
) : IRunLease
{
    // Tries to renew when the record keeps changing under us (GPS fixes
    // arriving set flags on it).
    [FixedLimit(
        FixedLimitArea.Processing,
        "Tries to renew the run lock when the record keeps changing",
        "attempts"
    )]
    private const int RenewAttempts = 5;

    private DateTimeOffset _last = takenAt;

    public string RunId => holderId;

    public int Renewals { get; private set; }

    public long LongestGapMs { get; private set; }

    public bool Lost { get; private set; }

    public async Task RenewAsync(CancellationToken cancellationToken)
    {
        if (Lost)
        {
            throw new LeaseLostException(vesselId, "the lock was lost earlier");
        }

        for (int attemptIdx = 0; attemptIdx < RenewAttempts; attemptIdx++)
        {
            Result<StoredRun?> read = await store.GetAsync(
                vesselId,
                cancellationToken
            );
            if (read.IsFailure)
            {
                throw new InvalidOperationException(
                    "The run record couldn't be read to renew the lock: "
                        + read.Error.Message
                );
            }

            if (
                read.Value is not { } stored
                || stored.Run.State != ProcessRunState.Running
                || stored.Run.HolderId != holderId
            )
            {
                Lost = true;
                throw new LeaseLostException(
                    vesselId,
                    "the run record is owned by another holder"
                );
            }

            DateTimeOffset now = timeProvider.GetUtcNow();
            Result<bool> written = await store.TryWriteAsync(
                vesselId,
                stored.Run with
                {
                    LeaseUntil = now + ProcessOptions.Lease,
                },
                stored.ETag,
                cancellationToken
            );
            if (written.IsFailure)
            {
                throw new InvalidOperationException(
                    "The run lock couldn't be renewed: " + written.Error.Message
                );
            }

            if (written.Value)
            {
                long gap = (long)(now - _last).TotalMilliseconds;
                LongestGapMs = Math.Max(LongestGapMs, gap);
                _last = now;
                Renewals++;
                return;
            }
        }

        Lost = true;
        throw new LeaseLostException(
            vesselId,
            "the run record kept changing and the lock could not be renewed"
        );
    }
}
