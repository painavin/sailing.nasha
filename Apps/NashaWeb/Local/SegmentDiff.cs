/*
 * Module Name
 *
 *      SegmentDiff.cs
 *
 * Abstract
 *
 *      Compares two lists of segment spans (stored against a rerun, or a prefix
 *      result against the final one). Matched by kind and start; then by kind
 *      and overlap, so a start that moved is a move and not a removal plus an
 *      addition. Pure.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using NashaLib.Tracking;

namespace NashaWeb.Local;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SegmentChangeKind
{
    Added = 1,
    Removed = 2,
    StartMoved = 3,
    EndMoved = 4,
    BothMoved = 5,
}

public sealed record SpanRef(
    string? Id,
    SegmentKind Kind,
    DateTimeOffset Start,
    DateTimeOffset End,
    bool Open
);

// Before is the stored (or prefix) side, After the rerun (or final) side; the
// moves are After minus Before, in seconds.
public sealed record SegmentChange(
    SegmentChangeKind Change,
    SegmentKind Kind,
    SpanRef? Before,
    SpanRef? After,
    double? StartMovedSeconds,
    double? EndMovedSeconds
);

public sealed record SegmentComparison(
    IReadOnlyList<SegmentChange> Changes,
    int Unchanged
);

public static class SegmentDiff
{
    // growingIsSame: a Before segment that is still open and ends no later than
    // After has only had less time, which is no change.
    public static SegmentComparison Compare(
        IReadOnlyList<SpanRef> before,
        IReadOnlyList<SpanRef> after,
        bool growingIsSame = false
    )
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);

        List<SegmentChange> changes = [];
        int unchanged = 0;
        List<SpanRef> leftovers = [];
        HashSet<int> usedAfter = [];
        foreach (SpanRef left in before)
        {
            int matchIdx = IndexOfExact(after, usedAfter, left);
            if (matchIdx < 0)
            {
                leftovers.Add(left);
                continue;
            }

            usedAfter.Add(matchIdx);
            SpanRef right = after[matchIdx];
            if (
                left.End == right.End
                || growingIsSame && left.Open && left.End <= right.End
            )
            {
                unchanged++;
            }
            else
            {
                changes.Add(Pair(SegmentChangeKind.EndMoved, left, right));
            }
        }

        foreach (SpanRef left in leftovers)
        {
            int matchIdx = IndexOfOverlap(after, usedAfter, left);
            if (matchIdx < 0)
            {
                changes.Add(
                    new SegmentChange(
                        SegmentChangeKind.Removed,
                        left.Kind,
                        left,
                        null,
                        null,
                        null
                    )
                );
                continue;
            }

            usedAfter.Add(matchIdx);
            SpanRef right = after[matchIdx];
            bool endMoved =
                left.End != right.End
                && !(growingIsSame && left.Open && left.End <= right.End);
            changes.Add(
                Pair(
                    endMoved
                        ? SegmentChangeKind.BothMoved
                        : SegmentChangeKind.StartMoved,
                    left,
                    right
                )
            );
        }

        for (int afterIdx = 0; afterIdx < after.Count; afterIdx++)
        {
            if (!usedAfter.Contains(afterIdx))
            {
                changes.Add(
                    new SegmentChange(
                        SegmentChangeKind.Added,
                        after[afterIdx].Kind,
                        null,
                        after[afterIdx],
                        null,
                        null
                    )
                );
            }
        }

        return new SegmentComparison(
            [
                .. changes.OrderBy(change =>
                    (change.Before ?? change.After)!.Start
                ),
            ],
            unchanged
        );
    }

    private static SegmentChange Pair(
        SegmentChangeKind kind,
        SpanRef before,
        SpanRef after
    ) =>
        new(
            kind,
            before.Kind,
            before,
            after,
            (after.Start - before.Start).TotalSeconds,
            (after.End - before.End).TotalSeconds
        );

    private static int IndexOfExact(
        IReadOnlyList<SpanRef> after,
        HashSet<int> used,
        SpanRef left
    )
    {
        for (int afterIdx = 0; afterIdx < after.Count; afterIdx++)
        {
            if (
                !used.Contains(afterIdx)
                && after[afterIdx].Kind == left.Kind
                && after[afterIdx].Start == left.Start
            )
            {
                return afterIdx;
            }
        }

        return -1;
    }

    private static int IndexOfOverlap(
        IReadOnlyList<SpanRef> after,
        HashSet<int> used,
        SpanRef left
    )
    {
        int best = -1;
        double bestGap = double.MaxValue;
        for (int afterIdx = 0; afterIdx < after.Count; afterIdx++)
        {
            SpanRef right = after[afterIdx];
            if (
                used.Contains(afterIdx)
                || right.Kind != left.Kind
                || right.Start > left.End
                || left.Start > right.End
            )
            {
                continue;
            }

            double gap = Math.Abs((right.Start - left.Start).TotalSeconds);
            if (gap < bestGap)
            {
                best = afterIdx;
                bestGap = gap;
            }
        }

        return best;
    }
}
