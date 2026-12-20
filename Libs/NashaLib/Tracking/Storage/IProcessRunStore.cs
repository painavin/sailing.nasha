/*
 * Module Name
 *
 *      IProcessRunStore.cs
 *
 * Reference
 *
 *      docs/architecture/common/time-and-dates.md section 1
 *
 * Abstract
 *
 *      The run record of a vessel, with its ETag so the lock and the
 *      "requested" flag are taken with a checked write: a write that lost the
 *      race reports false and changes nothing.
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

namespace NashaLib.Tracking;

public sealed record StoredRun(TrackingRun Run, string ETag);

public interface IProcessRunStore
{
    // Null when the vessel has never been processed.
    Task<Result<StoredRun?>> GetAsync(
        string vesselId,
        CancellationToken cancellationToken
    );

    // A null ifMatch creates the record; false means someone else wrote first
    // (or created it first), and nothing was written.
    Task<Result<bool>> TryWriteAsync(
        string vesselId,
        TrackingRun run,
        string? ifMatch,
        CancellationToken cancellationToken
    );
}

internal static class ProcessRunChecks
{
    public static Error? CheckVessel(string vesselId) =>
        Vessels.IsKnown(vesselId)
            ? null
            : Error.NotFound("There is no such vessel.");

    // Stored times are epoch milliseconds.
    public static TrackingRun ToStoredPrecision(TrackingRun run) =>
        run with
        {
            StartedAt = Trim(run.StartedAt),
            FinishedAt = Trim(run.FinishedAt),
            LeaseUntil = Trim(run.LeaseUntil),
            RequestedAt = Trim(run.RequestedAt),
            ReprocessFailure = run.ReprocessFailure is null
                ? null
                : run.ReprocessFailure with
                {
                    At = Trim(run.ReprocessFailure.At),
                },
            LastSummary = run.LastSummary is null
                ? null
                : run.LastSummary with
                {
                    StartedAt = Trim(run.LastSummary.StartedAt),
                    FinishedAt = Trim(run.LastSummary.FinishedAt),
                },
        };

    private static DateTimeOffset Trim(DateTimeOffset value) =>
        StoredInstant.FromEpochMilliseconds(
            StoredInstant.ToEpochMilliseconds(value)
        );

    private static DateTimeOffset? Trim(DateTimeOffset? value) =>
        value is { } time ? Trim(time) : null;
}
