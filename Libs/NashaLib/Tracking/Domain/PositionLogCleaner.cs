/*
 * Module Name
 *
 *      PositionLogCleaner.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-processing.md section 5.3
 *
 * Abstract
 *
 *      Step 1 of the leg and stay splitter: drops invalid GPS fixes, duplicates
 *      and speed outliers. The speed gate compares a GPS fix with the last
 *      accepted one, so it can only be a gate, never a filter: a bad first
 *      GPS fix would make every later one look implausible, and an outlier that
 *      happens to be plausible gets through. Over a gap nothing is compared,
 *      because after a long silence any position is possible. Pure.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;

namespace NashaLib.Tracking;

public sealed record CleanedGpsFixes(
    IReadOnlyList<GpsFix> Accepted,
    int Invalid,
    int Duplicates,
    int Outliers
);

public static class PositionLogCleaner
{
    public const double MetresPerSecondPerKnot = 1852.0 / 3600.0;

    // Oldest first, equal times in id order (IGpsFixStore's order), so a
    // caller's order never changes the answer.
    public static CleanedGpsFixes Clean(
        IReadOnlyList<GpsFix> gpsFixes,
        SegmentOptions options
    ) => Clean(gpsFixes, options, null);

    // trace only observes: the verdicts are the same with or without it.
    public static CleanedGpsFixes Clean(
        IReadOnlyList<GpsFix> gpsFixes,
        SegmentOptions options,
        ISplitTrace? trace
    )
    {
        ArgumentNullException.ThrowIfNull(gpsFixes);
        ArgumentNullException.ThrowIfNull(options);

        List<GpsFix> ordered = new(gpsFixes);
        ordered.Sort(
            (left, right) =>
            {
                int byTime = left.Time.CompareTo(right.Time);
                return byTime != 0
                    ? byTime
                    : string.CompareOrdinal(left.Id, right.Id);
            }
        );

        List<GpsFix> accepted = new(ordered.Count);
        HashSet<string> seenIds = new(StringComparer.Ordinal);
        int invalid = 0,
            duplicates = 0,
            outliers = 0;
        double gateMps = options.MaxPlausibleSpeedKn * MetresPerSecondPerKnot;
        for (int orderedIdx = 0; orderedIdx < ordered.Count; orderedIdx++)
        {
            GpsFix gpsFix = ordered[orderedIdx];
            if (!gpsFix.Valid)
            {
                invalid++;
                trace?.Emit(
                    new CleanVerdictEvent(
                        orderedIdx,
                        gpsFix.Id,
                        gpsFix.Time,
                        CleanVerdict.Invalid,
                        "Marked invalid by the source",
                        null,
                        null,
                        gateMps
                    )
                );
                continue;
            }

            GpsFix? last = accepted.Count > 0 ? accepted[^1] : null;
            bool idSeen = !seenIds.Add(gpsFix.Id);
            if (idSeen || last is not null && gpsFix.Time == last.Time)
            {
                duplicates++;
                trace?.Emit(
                    new CleanVerdictEvent(
                        orderedIdx,
                        gpsFix.Id,
                        gpsFix.Time,
                        CleanVerdict.Duplicate,
                        idSeen
                            ? "Same id as an earlier GPS fix"
                            : "Same time as the last accepted GPS fix",
                        null,
                        null,
                        gateMps
                    )
                );
                continue;
            }

            double? impliedMps = null;
            if (last is not null && gpsFix.Time - last.Time <= options.Gap)
            {
                impliedMps =
                    TrackSimplifier.DistanceMetres(last, gpsFix)
                    / (gpsFix.Time - last.Time).TotalSeconds;
                if (impliedMps > gateMps)
                {
                    outliers++;
                    trace?.Emit(
                        new CleanVerdictEvent(
                            orderedIdx,
                            gpsFix.Id,
                            gpsFix.Time,
                            CleanVerdict.Outlier,
                            "Implied speed above the plausible speed",
                            null,
                            impliedMps,
                            gateMps
                        )
                    );
                    continue;
                }
            }

            trace?.Emit(
                new CleanVerdictEvent(
                    orderedIdx,
                    gpsFix.Id,
                    gpsFix.Time,
                    CleanVerdict.Kept,
                    null,
                    accepted.Count,
                    impliedMps,
                    gateMps
                )
            );
            accepted.Add(gpsFix);
        }

        return new CleanedGpsFixes(accepted, invalid, duplicates, outliers);
    }
}
