/*
 * Module Name
 *
 *      SegmentFreshness.cs
 *
 * Abstract
 *
 *      Whether the stored segments cover the newest fix. The segments are built by their own step; the public passages and the
 *      stats only read them, so a command says plainly when they are behind. Times only, never a position.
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

// SegmentsEndAt is the end of the newest stored segment (what the segments were last built through); NewestFixAt the newest fix.
public sealed record SegmentFreshness(DateTimeOffset? SegmentsEndAt, DateTimeOffset? NewestFixAt)
{
    public bool Behind => NewestFixAt is { } fix && (SegmentsEndAt is not { } end || fix > end);

    public static SegmentFreshness Of(IEnumerable<Segment> segments, IEnumerable<PositionFix> newestFixes)
    {
        ArgumentNullException.ThrowIfNull(segments);
        ArgumentNullException.ThrowIfNull(newestFixes);

        var ends = segments.Select(segment => (DateTimeOffset?)segment.End).ToList();
        var times = newestFixes.Where(fix => fix.Valid).Select(fix => (DateTimeOffset?)fix.Time).ToList();
        return new SegmentFreshness(ends.Max(), times.Max());
    }

    // The lines a command prints.
    public IEnumerable<string> Lines()
    {
        yield return SegmentsEndAt is { } end
            ? string.Create(CultureInfo.InvariantCulture, $"  Segments last built through {Stamp(end)}.")
            : "  No segments are stored.";
        if (Behind)
        {
            yield return "  Warning: the segments are older than the newest fix. Run NashaApp tracking process first; this command does not rebuild them.";
        }
    }

    private static string Stamp(DateTimeOffset time) => time.ToUniversalTime().ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);
}
