/*
 * Module Name
 *
 *      PositionLogCleaner.cs
 *
 * Abstract
 *
 *      Step 1 of the leg and stay splitter: drops invalid GPS fixes, duplicates and speed outliers (D1). The speed gate compares
 *      a GPS fix with the last accepted one, so it can only be a gate, never a filter: a bad first GPS fix would make every
 *      later one look implausible, and an outlier that happens to be plausible gets through. Over a gap nothing is
 *      compared, because after a long silence any position is possible. Pure.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;

namespace NashaLib.Tracking;

public sealed record CleanedGpsFixes(IReadOnlyList<GpsFix> Accepted, int Invalid, int Duplicates, int Outliers);

public static class PositionLogCleaner
{
    public const double MetresPerSecondPerKnot = 1852.0 / 3600.0;

    // Oldest first, equal times in id order (IGpsFixStore's order), so a caller's order never changes the answer.
    public static CleanedGpsFixes Clean(IReadOnlyList<GpsFix> gpsFixes, SegmentOptions options)
    {
        ArgumentNullException.ThrowIfNull(gpsFixes);
        ArgumentNullException.ThrowIfNull(options);

        var ordered = new List<GpsFix>(gpsFixes);
        ordered.Sort((left, right) =>
        {
            var byTime = left.Time.CompareTo(right.Time);
            return byTime != 0 ? byTime : string.CompareOrdinal(left.Id, right.Id);
        });

        var accepted = new List<GpsFix>(ordered.Count);
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        int invalid = 0, duplicates = 0, outliers = 0;
        var gateMps = options.MaxPlausibleSpeedKn * MetresPerSecondPerKnot;
        foreach (var gpsFix in ordered)
        {
            if (!gpsFix.Valid)
            {
                invalid++;
                continue;
            }

            var last = accepted.Count > 0 ? accepted[^1] : null;
            if (!seenIds.Add(gpsFix.Id) || last is not null && gpsFix.Time == last.Time)
            {
                duplicates++;
                continue;
            }

            if (last is not null && gpsFix.Time - last.Time <= options.Gap
                && TrackSimplifier.DistanceMetres(last, gpsFix) / (gpsFix.Time - last.Time).TotalSeconds > gateMps)
            {
                outliers++;
                continue;
            }

            accepted.Add(gpsFix);
        }

        return new CleanedGpsFixes(accepted, invalid, duplicates, outliers);
    }
}
