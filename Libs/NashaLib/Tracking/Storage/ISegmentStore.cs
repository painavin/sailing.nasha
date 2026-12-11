/*
 * Module Name
 *
 *      ISegmentStore.cs
 *
 * Abstract
 *
 *      The derived Legs and Stays of a vessel (D0), one document each. Upsert writes by deterministic id and leaves an
 *      identical document alone, so a rerun with the same splitter version changes nothing. Segments are private data.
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

// Segments overlapping [From, Until): they end at or after From and start before Until. Either end may be open.
public sealed record SegmentRange(DateTimeOffset? From = null, DateTimeOffset? Until = null);

public sealed record SegmentWriteCounts(int Created, int Updated, int Unchanged);

public interface ISegmentStore
{
    // Oldest start first.
    Task<Result<IReadOnlyList<Segment>>> ListAsync(string vesselId, SegmentRange range, CancellationToken cancellationToken);

    Task<Result<SegmentWriteCounts>> UpsertAsync(string vesselId, IReadOnlyList<Segment> segments, CancellationToken cancellationToken);

    // Ids already gone are skipped; returns how many were removed.
    Task<Result<int>> DeleteAsync(string vesselId, IReadOnlyList<string> ids, CancellationToken cancellationToken);

    // Removes every stored segment of the vessel without reading it, so a document in an old shape goes too; returns how many.
    Task<Result<int>> DeleteAllAsync(string vesselId, CancellationToken cancellationToken);
}

internal static class SegmentChecks
{
    public static Error? CheckVessel(string vesselId) =>
        Vessels.IsKnown(vesselId) ? null : Error.NotFound("There is no such vessel.");

    // A segment of another vessel, or one the splitter could not have made, is a bug in the caller.
    public static Error? CheckBatch(string vesselId, IReadOnlyList<Segment> segments)
    {
        ArgumentNullException.ThrowIfNull(segments);

        foreach (Segment segment in segments)
        {
            if (segment.VesselId != vesselId)
            {
                return Error.Validation("A segment belongs to another vessel.");
            }

            if (segment.End < segment.Start || segment.GpsFixes < 1 || string.IsNullOrEmpty(segment.SplitterVersion))
            {
                return Error.Validation("A segment needs a start before its end, a GPS fix and a splitter version.");
            }
        }

        return null;
    }

    public static bool Overlaps(Segment segment, SegmentRange range) =>
        (range.From is not { } from || segment.End >= from) && (range.Until is not { } until || segment.Start < until);

    // Stored times are epoch milliseconds (decision #83).
    public static Segment ToStoredPrecision(Segment segment) => segment with
    {
        Start = Trim(segment.Start),
        End = Trim(segment.End),
    };

    private static DateTimeOffset Trim(DateTimeOffset value) => StoredInstant.FromEpochMilliseconds(StoredInstant.ToEpochMilliseconds(value));
}
