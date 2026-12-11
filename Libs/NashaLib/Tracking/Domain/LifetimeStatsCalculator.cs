/*
 * Module Name
 *
 *      LifetimeStatsCalculator.cs
 *
 * Abstract
 *
 *      Works out the lifetime counters (L9, S3). Only miles sailed is measured today: the sum of the distance of the stored
 *      Leg segments, the open one included, that start at or after the owner's start date. No delay, zones or hold-back: the
 *      miles are the true live miles. The other five are 0 and marked pending until their detectors exist. Pure.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;

namespace NashaLib.Tracking;

// A Leg counts, open or closed, when Since <= Start. Stays never count.
public sealed class LifetimeStatsRequest(IReadOnlyList<Segment> segments, DateTimeOffset since, DateTimeOffset computedAt)
{
    public IReadOnlyList<Segment> Segments { get; } = segments ?? throw new ArgumentNullException(nameof(segments));

    public DateTimeOffset Since { get; } = since;

    public DateTimeOffset ComputedAt { get; } = computedAt;
}

public static class LifetimeStatsCalculator
{
    public const string DetectorVersion = LifetimeSources.StoredLegs2;

    public const double MetresPerNauticalMile = 1852;

    public static LifetimeStats Calculate(LifetimeStatsRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        double metres = 0.0;
        foreach (Segment segment in request.Segments)
        {
            if (segment.Kind == SegmentKind.Leg && segment.Start >= request.Since)
            {
                metres += segment.DistanceM;
            }
        }

        Dictionary<string, string> sources = new(StringComparer.Ordinal);
        foreach (string counter in LifetimeCounters.All)
        {
            sources[counter] = counter == LifetimeCounters.MilesSailed ? LifetimeSources.StoredLegs2 : LifetimeSources.Pending;
        }

        return new LifetimeStats(
            Math.Round(metres / MetresPerNauticalMile, 1),
            Passages: 0,
            NightsAtAnchor: 0,
            NightsOnMooring: 0,
            NightsInMarina: 0,
            CountriesVisited: 0,
            request.Since,
            request.ComputedAt,
            DetectorVersion,
            sources);
    }
}
