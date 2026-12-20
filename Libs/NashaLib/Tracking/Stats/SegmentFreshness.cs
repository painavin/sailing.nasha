/*
 * Module Name
 *
 *      SegmentFreshness.cs
 *
 * Abstract
 *
 *      Whether the stored segments cover the newest GPS fix. The segments are
 *      built by their own step; the public passages and the stats only read
 *      them, so a command says plainly when they are behind. Times only, never
 *      a position.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace NashaLib.Tracking;

// SegmentsEndAt is the end of the newest stored segment (what the segments were
// last built through); NewestGpsFixAt the newest GPS fix.
public sealed record SegmentFreshness(
    DateTimeOffset? SegmentsEndAt,
    DateTimeOffset? NewestGpsFixAt
)
{
    public bool Behind =>
        NewestGpsFixAt is { } gpsFix
        && (SegmentsEndAt is not { } end || gpsFix > end);

    public static SegmentFreshness Of(
        IEnumerable<Segment> segments,
        IEnumerable<GpsFix> newestGpsFixes
    )
    {
        ArgumentNullException.ThrowIfNull(segments);
        ArgumentNullException.ThrowIfNull(newestGpsFixes);

        List<DateTimeOffset?> ends = segments
            .Select(segment => (DateTimeOffset?)segment.End)
            .ToList();
        List<DateTimeOffset?> times = newestGpsFixes
            .Where(gpsFix => gpsFix.Valid)
            .Select(gpsFix => (DateTimeOffset?)gpsFix.Time)
            .ToList();
        return new SegmentFreshness(ends.Max(), times.Max());
    }

    // The lines a command prints.
    public IEnumerable<string> Lines()
    {
        yield return SegmentsEndAt is { } end
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"  Segments last built through {Stamp(end)}."
            )
            : "  No segments are stored.";
        if (Behind)
        {
            yield return "  Warning: the segments are older than the newest GPS fix. Run NashaApp tracking process first; this command does not reprocess them.";
        }
    }

    private static string Stamp(DateTimeOffset time) =>
        time.ToUniversalTime()
            .ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);
}
