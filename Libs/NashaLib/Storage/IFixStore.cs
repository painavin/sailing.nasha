/*
 * Module Name
 *
 *      IFixStore.cs
 *
 * Abstract
 *
 *      The hot telemetry store (T4, T5, X7): position fixes written once and read by vessel and time. In memory and
 *      Sqlite for Local, the Cosmos `telemetry` container elsewhere. Expected failures come back as a Result.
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

using NashaLib.Domain;
using NashaLib.Domain.Tracking;

namespace NashaLib.Storage;

// Written is new fixes; Duplicates is fixes already stored under the same id, which are left as they were.
public sealed record FixWriteCounts(int Written, int Duplicates)
{
    public static FixWriteCounts operator +(FixWriteCounts left, FixWriteCounts right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);

        return new(left.Written + right.Written, left.Duplicates + right.Duplicates);
    }
}

// Day is the UTC date of the fixes (yyyy-MM-dd).
public sealed record FixCount(string VesselId, string Source, string Day, int Count);

public sealed class FixRangeQuery(string vesselId, DateTimeOffset from, DateTimeOffset to)
{
    public string VesselId { get; } = vesselId ?? throw new ArgumentNullException(nameof(vesselId));

    // Inclusive.
    public DateTimeOffset From { get; } = from;

    // Exclusive.
    public DateTimeOffset To { get; } = to;

    public string? Source { get; init; }
}

public interface IFixStore
{
    // Fails with NotFound when the store's container doesn't exist; it never creates one.
    Task<Result> CheckReadyAsync(CancellationToken cancellationToken);

    // Writing a fix that is already stored is not an error: it is counted and left alone, so a rerun is a no-op.
    Task<Result<FixWriteCounts>> WriteAsync(IReadOnlyList<PositionFix> fixes, CancellationToken cancellationToken);

    // Oldest first; equal times in id order.
    Task<Result<IReadOnlyList<PositionFix>>> ReadAsync(FixRangeQuery query, CancellationToken cancellationToken);

    // One entry per source and day, ordered by source then day; source narrows it to one source.
    Task<Result<IReadOnlyList<FixCount>>> CountAsync(string vesselId, string? source, CancellationToken cancellationToken);

    // For the simulator's reset; returns how many were removed.
    Task<Result<int>> DeleteVesselAsync(string vesselId, CancellationToken cancellationToken);
}

internal static class FixStoreChecks
{
    // A bad fix is a bug in the caller, so the whole batch is refused and nothing is written.
    public static Error? CheckBatch(IReadOnlyList<PositionFix> fixes)
    {
        ArgumentNullException.ThrowIfNull(fixes);

        foreach (var fix in fixes)
        {
            if (fix.Check() is { } error)
            {
                return error;
            }
        }

        return null;
    }

    public static Error? CheckVessel(string vesselId) =>
        Vessels.IsKnown(vesselId) ? null : Error.NotFound("There is no such vessel.");

    // Equal times fall back to the id so every store orders the same way.
    public static int Compare(PositionFix left, PositionFix right)
    {
        var byTime = left.Time.CompareTo(right.Time);
        return byTime != 0 ? byTime : string.CompareOrdinal(left.Id, right.Id);
    }
}
