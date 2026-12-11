/*
 * Module Name
 *
 *      LifetimeStatsCalculator.cs
 *
 * Abstract
 *
 *      Works out the lifetime counters from fixes (L9, S3). Only miles sailed is measured today (a distance sum over the
 *      legs the splitter returns); the other five are 0 and marked pending until their detectors exist. Pure.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;

namespace NashaLib.Tracking;

public delegate IReadOnlyList<IReadOnlyList<PositionFix>> LegSplitter(IReadOnlyList<PositionFix> fixes);

// Fixes are oldest first (IFixStore's order). A fix counts when Since <= time <= ComputedThrough, both ends inclusive.
public sealed class LifetimeStatsRequest(IReadOnlyList<PositionFix> fixes, DateTimeOffset since, DateTimeOffset computedThrough, DateTimeOffset computedAt)
{
    public IReadOnlyList<PositionFix> Fixes { get; } = fixes ?? throw new ArgumentNullException(nameof(fixes));

    public DateTimeOffset Since { get; } = since;

    public DateTimeOffset ComputedThrough { get; } = computedThrough;

    public DateTimeOffset ComputedAt { get; } = computedAt;

    // The D0 placeholder until the real detector exists; it is swapped here, in one place.
    public LegSplitter LegSplitter { get; init; } = LifetimeStatsCalculator.PlaceholderSplit;
}

public static class LifetimeStatsCalculator
{
    public const string DetectorVersion = LifetimeSources.GapLegs0;

    // Same as the track API's default gap, so the miles and the map agree on what a leg is.
    public static readonly TimeSpan PlaceholderMaxGap = TimeSpan.FromHours(6);

    // Below this from the last counted position is GPS wander, not sailing; the position is not advanced, so slow drift still adds up.
    public const double MinStepMetres = 25;

    // Faster than any plausible Lagoon 42 (about 10 kn under sail): the fix is a glitch and is dropped.
    public const double MaxSpeedKnots = 30;

    // After this many glitches in a row the next fix becomes the new start, so one bad first fix can't silence a leg.
    public const int MaxConsecutiveDrops = 3;

    public const double MetresPerNauticalMile = 1852;

    public static LegSplitter PlaceholderSplit { get; } = fixes => GapLegDetector.Split(fixes, PlaceholderMaxGap);

    // F1: the public cutoff is whole UTC days, so the stored and served record never carries a finer time than a day.
    public static DateTimeOffset PublicCutoff(DateTimeOffset now, TimeSpan delay)
    {
        var cutoff = (now - delay).ToUniversalTime();
        return new DateTimeOffset(cutoff.Year, cutoff.Month, cutoff.Day, 0, 0, 0, TimeSpan.Zero);
    }

    public static LifetimeStats Calculate(LifetimeStatsRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var inRange = new List<PositionFix>(request.Fixes.Count);
        foreach (var fix in request.Fixes)
        {
            if (fix.Time >= request.Since && fix.Time <= request.ComputedThrough)
            {
                inRange.Add(fix);
            }
        }

        var metres = 0.0;
        foreach (var leg in request.LegSplitter(inRange))
        {
            metres += LegMetres(leg);
        }

        var sources = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var counter in LifetimeCounters.All)
        {
            sources[counter] = counter == LifetimeCounters.MilesSailed ? LifetimeSources.GapLegs0 : LifetimeSources.Pending;
        }

        return new LifetimeStats(
            Math.Round(metres / MetresPerNauticalMile, 1),
            Passages: 0,
            NightsAtAnchor: 0,
            NightsOnMooring: 0,
            NightsInMarina: 0,
            CountriesVisited: 0,
            request.Since,
            request.ComputedThrough,
            request.ComputedAt,
            DetectorVersion,
            sources);
    }

    private static double LegMetres(IReadOnlyList<PositionFix> leg)
    {
        var maxMetresPerSecond = MaxSpeedKnots * MetresPerNauticalMile / 3600;
        PositionFix? last = null;
        var drops = 0;
        var total = 0.0;
        foreach (var fix in leg)
        {
            if (last is null)
            {
                last = fix;
                continue;
            }

            var step = TrackSimplifier.DistanceMetres(last, fix);
            if (step < MinStepMetres)
            {
                continue;
            }

            var seconds = (fix.Time - last.Time).TotalSeconds;
            if (seconds <= 0 || step / seconds > maxMetresPerSecond)
            {
                drops++;
                if (drops > MaxConsecutiveDrops)
                {
                    last = fix;
                    drops = 0;
                }

                continue;
            }

            total += step;
            last = fix;
            drops = 0;
        }

        return total;
    }
}
