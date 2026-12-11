/*
 * Module Name
 *
 *      LifetimeStatsCalculator.cs
 *
 * Abstract
 *
 *      Works out the lifetime counters (L9, S3). Only miles sailed is measured today: the sum of the distance of the stored Leg
 *      segments of the passage log that lie wholly between the public start and the cutoff (a silent gap's straight line is
 *      already not in a segment's distance). The other five are 0 and marked pending until their detectors exist. Pure.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;

namespace NashaLib.Tracking;

// A Leg counts when Since <= Start and End <= ComputedThrough, both ends inclusive; Stays and anything else are ignored.
public sealed class LifetimeStatsRequest(IReadOnlyList<Segment> segments, DateTimeOffset since, DateTimeOffset computedThrough, DateTimeOffset computedAt)
{
    public IReadOnlyList<Segment> Segments { get; } = segments ?? throw new ArgumentNullException(nameof(segments));

    public DateTimeOffset Since { get; } = since;

    public DateTimeOffset ComputedThrough { get; } = computedThrough;

    public DateTimeOffset ComputedAt { get; } = computedAt;
}

public static class LifetimeStatsCalculator
{
    public const string DetectorVersion = LifetimeSources.StoredLegs1;

    public const double MetresPerNauticalMile = 1852;

    // F1: the public cutoff is whole UTC days, so the stored and served record never carries a finer time than a day.
    public static DateTimeOffset PublicCutoff(DateTimeOffset now, TimeSpan delay)
    {
        var cutoff = (now - delay).ToUniversalTime();
        return new DateTimeOffset(cutoff.Year, cutoff.Month, cutoff.Day, 0, 0, 0, TimeSpan.Zero);
    }

    public static LifetimeStats Calculate(LifetimeStatsRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var metres = 0.0;
        foreach (var segment in request.Segments)
        {
            if (segment.Kind == SegmentKind.Leg && segment.Start >= request.Since && segment.End <= request.ComputedThrough)
            {
                metres += segment.DistanceM;
            }
        }

        var sources = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var counter in LifetimeCounters.All)
        {
            sources[counter] = counter == LifetimeCounters.MilesSailed ? LifetimeSources.StoredLegs1 : LifetimeSources.Pending;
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
}
