/*
 * Module Name
 *
 *      IGpsFixStore.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/position-data.md section 1
 *      docs/architecture/tracking/position-data.md section 9
 *      docs/architecture/boat/vessels.md section 1
 *
 * Abstract
 *
 *      The hot telemetry store: GPS fixes written once and read by vessel and
 *      time. In memory and Sqlite for Local, the Cosmos `telemetry` container
 *      elsewhere. Expected failures come back as a Result.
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

namespace NashaLib.Tracking;

// Written is new GPS fixes; Duplicates is GPS fixes already stored under the
// same id, which are left as they were.
public sealed record GpsFixWriteCounts(int Written, int Duplicates)
{
    public static GpsFixWriteCounts operator +(
        GpsFixWriteCounts left,
        GpsFixWriteCounts right
    )
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);

        return new(
            left.Written + right.Written,
            left.Duplicates + right.Duplicates
        );
    }
}

// Day is the UTC date of the GPS fixes (yyyy-MM-dd).
public sealed record GpsFixCount(
    string VesselId,
    string Source,
    string Day,
    int Count
);

public sealed class GpsFixRangeQuery(
    string vesselId,
    DateTimeOffset from,
    DateTimeOffset to
)
{
    public string VesselId { get; } =
        vesselId ?? throw new ArgumentNullException(nameof(vesselId));

    // Inclusive.
    public DateTimeOffset From { get; } = from;

    // Exclusive.
    public DateTimeOffset To { get; } = to;

    public string? Source { get; init; }
}

// The oldest and the newest GPS fix time of a vessel (UTC).
public sealed record GpsFixTimeBounds(
    DateTimeOffset Oldest,
    DateTimeOffset Newest
);

public interface IGpsFixStore
{
    // Fails with NotFound when the store's container doesn't exist; it never
    // creates one.
    Task<Result> CheckReadyAsync(CancellationToken cancellationToken);

    // Writing a GPS fix that is already stored is not an error: it is counted
    // and left alone, so a rerun is a no-op.
    Task<Result<GpsFixWriteCounts>> WriteAsync(
        IReadOnlyList<GpsFix> gpsFixes,
        CancellationToken cancellationToken
    );

    // Oldest first; equal times in id order.
    Task<Result<IReadOnlyList<GpsFix>>> ReadAsync(
        GpsFixRangeQuery query,
        CancellationToken cancellationToken
    );

    // Null when the vessel has no GPS fix. Two single-row queries, never a
    // recount of the days: a run reads the newest once and pins its end to it.
    Task<Result<GpsFixTimeBounds?>> TimeBoundsAsync(
        string vesselId,
        CancellationToken cancellationToken
    );

    // How many GPS fixes of the vessel have a time up to and including end: a
    // count only, so a Reprocess can tell whether any arrived while it ran.
    Task<Result<int>> CountUpToAsync(
        string vesselId,
        DateTimeOffset end,
        CancellationToken cancellationToken
    );

    // One entry per source and day, ordered by source then day; source narrows
    // it to one source.
    Task<Result<IReadOnlyList<GpsFixCount>>> CountAsync(
        string vesselId,
        string? source,
        CancellationToken cancellationToken
    );

    // For the simulator's reset; returns how many were removed.
    Task<Result<int>> DeleteVesselAsync(
        string vesselId,
        CancellationToken cancellationToken
    );
}

// Only the import uses it (--overwrite); ingest stays write-once through
// IGpsFixStore.WriteAsync.
public interface IGpsFixReplacer
{
    // Writes each GPS fix, replacing a stored one with the same id.
    Task<Result> ReplaceAsync(
        IReadOnlyList<GpsFix> gpsFixes,
        CancellationToken cancellationToken
    );
}

internal static class GpsFixStoreChecks
{
    // A bad GPS fix is a bug in the caller, so the whole batch is refused and
    // nothing is written.
    public static Error? CheckBatch(IReadOnlyList<GpsFix> gpsFixes)
    {
        ArgumentNullException.ThrowIfNull(gpsFixes);

        foreach (GpsFix gpsFix in gpsFixes)
        {
            if (gpsFix.Check() is { } error)
            {
                return error;
            }
        }

        return null;
    }

    public static Error? CheckVessel(string vesselId) =>
        Vessels.IsKnown(vesselId)
            ? null
            : Error.NotFound("There is no such vessel.");

    // Equal times fall back to the id so every store orders the same way.
    public static int Compare(GpsFix left, GpsFix right)
    {
        int byTime = left.Time.CompareTo(right.Time);
        return byTime != 0 ? byTime : string.CompareOrdinal(left.Id, right.Id);
    }
}
