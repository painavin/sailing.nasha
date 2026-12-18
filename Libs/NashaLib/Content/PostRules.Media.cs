/*
 * Module Name
 *
 *      PostRules.Media.cs
 *
 * Reference
 *
 *      docs/architecture/content/post-api.md section 4.3
 *      docs/architecture/content/post-api.md section 7
 *
 * Abstract
 *
 *      The half-hour rounding of a photo's read link expiry.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;

namespace NashaLib.Content;

public static partial class PostRules
{
    // A link always has at least this long to live, so a page that loads it
    // late still works.
    public static readonly TimeSpan MinReadLinkLifetime = TimeSpan.FromMinutes(
        10
    );

    private static readonly TimeSpan _readLinkStep = TimeSpan.FromMinutes(30);

    // The next half-hour boundary at least MinReadLinkLifetime away: the same
    // photo has the same address within a window.
    public static DateTimeOffset ReadLinkExpiry(DateTimeOffset now)
    {
        long stepTicks = _readLinkStep.Ticks;
        long earliest = now.UtcTicks + MinReadLinkLifetime.Ticks;
        long boundary = (earliest + stepTicks - 1) / stepTicks * stepTicks;
        return new DateTimeOffset(boundary, TimeSpan.Zero);
    }
}
