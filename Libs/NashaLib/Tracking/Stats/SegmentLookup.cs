/*
 * Module Name
 *
 *      SegmentLookup.cs
 *
 * Abstract
 *
 *      Finds one stored segment by its start without listing them all: growing
 *      windows back from the bound, so a recent one reads a few segments. The
 *      passage log restarts from it and the ingest compares a new GPS fix with
 *      the end of the newest one.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;

namespace NashaLib.Tracking;

internal static class SegmentLookup
{
    // 2 days times 4 each time: 7 windows, the largest 8,192 days, reach back
    // over 22 years.
    private const int MaxWidenings = 7;

    // The stored segment with the latest start at or before the bound
    // (inclusive) or before it; null when none is stored that far back.
    public static async Task<Result<Segment?>> LatestStartingAsync(
        ISegmentStore store,
        string vesselId,
        DateTimeOffset bound,
        bool inclusive,
        CancellationToken cancellationToken
    )
    {
        DateTimeOffset until = inclusive ? bound.AddMilliseconds(1) : bound;
        TimeSpan window = TimeSpan.FromDays(2);
        for (int widenIdx = 0; widenIdx < MaxWidenings; widenIdx++)
        {
            Result<IReadOnlyList<Segment>> listed = await store.ListAsync(
                vesselId,
                new SegmentRange(until - window, until),
                cancellationToken
            );
            if (listed.IsFailure)
            {
                return listed.Error;
            }

            Segment? latest = listed
                .Value.Where(segment => segment.Start < until)
                .MaxBy(segment => segment.Start);
            if (latest is not null)
            {
                return latest;
            }

            window *= 4;
        }

        return (Segment?)null;
    }
}
