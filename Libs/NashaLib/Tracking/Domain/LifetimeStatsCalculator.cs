/*
 * Module Name
 *
 *      LifetimeStatsCalculator.cs
 *
 * Abstract
 *
 *      Works out the lifetime counters (L9, S3). Only miles sailed is measured today: the sum of the distance of the published
 *      passages that ended by the cutoff, so the miles never include what the public cannot see (inside a zone, the latest leg,
 *      a held-back leg). The other five are 0 and marked pending until their detectors exist. Pure.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;

namespace NashaLib.Tracking;

// A published passage counts when Since <= StartedAt and EndedAt <= ComputedThrough, both ends inclusive. DroppedOldestDistanceM is the length of the oldest
// published passages the stored record's cap left out; they are older than every passage in the list.
public sealed class LifetimeStatsRequest(IReadOnlyList<PublicPassage> passages, double droppedOldestDistanceM, DateTimeOffset since, DateTimeOffset computedThrough, DateTimeOffset computedAt)
{
    public IReadOnlyList<PublicPassage> Passages { get; } = passages ?? throw new ArgumentNullException(nameof(passages));

    public double DroppedOldestDistanceM { get; } = droppedOldestDistanceM;

    public DateTimeOffset Since { get; } = since;

    public DateTimeOffset ComputedThrough { get; } = computedThrough;

    public DateTimeOffset ComputedAt { get; } = computedAt;
}

public static class LifetimeStatsCalculator
{
    public const string DetectorVersion = LifetimeSources.PublishedPassages1;

    public const double MetresPerNauticalMile = 1852;

    // The public cutoff is whole UTC days, so the stored and served record never carries a finer time than a day.
    public static DateTimeOffset PublicCutoff(DateTimeOffset now, TimeSpan delay)
    {
        // Rules off (delay 0): no cutoff, everything published up to now counts.
        if (delay == TimeSpan.Zero)
        {
            return now.ToUniversalTime();
        }

        var cutoff = (now - delay).ToUniversalTime();
        return new DateTimeOffset(cutoff.Year, cutoff.Month, cutoff.Day, 0, 0, 0, TimeSpan.Zero);
    }

    public static LifetimeStats Calculate(LifetimeStatsRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var metres = request.DroppedOldestDistanceM;
        foreach (var passage in request.Passages)
        {
            if (passage.StartedAt >= request.Since && passage.EndedAt <= request.ComputedThrough)
            {
                metres += passage.DistanceM;
            }
        }

        var sources = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var counter in LifetimeCounters.All)
        {
            sources[counter] = counter == LifetimeCounters.MilesSailed ? LifetimeSources.PublishedPassages1 : LifetimeSources.Pending;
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
