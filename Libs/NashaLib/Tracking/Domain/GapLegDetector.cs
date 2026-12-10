/*
 * Module Name
 *
 *      GapLegDetector.cs
 *
 * Abstract
 *
 *      Placeholder for the D0 detector (gps-tracking §3): cuts a time-ordered run of fixes into legs wherever two
 *      neighbours are further apart in time than a gap. The real detector replaces it behind the same call. Pure.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;

namespace NashaLib.Tracking;

public static class GapLegDetector
{
    // Fixes must be oldest first (IFixStore's order); invalid fixes are skipped. A gap exactly equal to maxGap stays in the leg.
    public static IReadOnlyList<IReadOnlyList<PositionFix>> Split(IReadOnlyList<PositionFix> fixes, TimeSpan maxGap)
    {
        ArgumentNullException.ThrowIfNull(fixes);
        if (maxGap <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(maxGap), maxGap, "A gap must be positive.");
        }

        var legs = new List<IReadOnlyList<PositionFix>>();
        List<PositionFix>? current = null;
        foreach (var fix in fixes)
        {
            if (!fix.Valid)
            {
                continue;
            }

            if (current is not null && fix.Time - current[^1].Time > maxGap)
            {
                legs.Add(current);
                current = null;
            }

            current ??= [];
            current.Add(fix);
        }

        if (current is not null)
        {
            legs.Add(current);
        }

        return legs;
    }
}
