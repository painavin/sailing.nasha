/*
 * Module Name
 *
 *      ISegmentStore.cs
 *
 * Abstract
 *
 *      The derived Legs and Stays of a vessel (D0), one document each. Upsert writes by deterministic id and leaves an
 *      identical document alone, so a rerun with the same splitter version changes nothing. Upsert never changes the Owner's
 *      public flag (S5) of a stored segment; only SetPublicVisibleAsync does. Segments are private data.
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

// What a rebuild keeps of a stored segment: its id and the Owner's public flag (S5). A flag that cannot be read as a boolean reads as false.
// Start and End are read tolerantly and are null when the stored document has no readable time span.
public sealed record StoredLegVisibility(string Id, bool PublicVisible, DateTimeOffset? Start = null, DateTimeOffset? End = null);

public interface ISegmentStore
{
    // Oldest start first.
    Task<Result<IReadOnlyList<Segment>>> ListAsync(string vesselId, SegmentRange range, CancellationToken cancellationToken);

    Task<Result<SegmentWriteCounts>> UpsertAsync(string vesselId, IReadOnlyList<Segment> segments, CancellationToken cancellationToken);

    // Id and flag of every stored segment, read without the rest of the document, so one in an old shape is still listed. Never throws for a malformed field: a flag that is not a boolean reads as hidden (fail closed).
    Task<Result<IReadOnlyList<StoredLegVisibility>>> ListVisibilityAsync(string vesselId, CancellationToken cancellationToken);

    // Sets the flag of one stored Leg; true when it changed, false when it already had that value. NotFound for an unknown id or a Stay.
    Task<Result<bool>> SetPublicVisibleAsync(string vesselId, string segmentId, bool visible, CancellationToken cancellationToken);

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

    public static Error NoSuchPassage => Error.NotFound("There is no such passage.");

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
