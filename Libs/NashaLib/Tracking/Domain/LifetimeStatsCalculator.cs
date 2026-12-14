/*
 * Module Name
 *
 *      LifetimeStatsCalculator.cs
 *
 * Abstract
 *
 *      Works out the lifetime counters (L9, S3). Miles sailed and passages are measured today, both from the stored Leg segments,
 *      the open one included, that start at or after the owner's start date: the miles are their summed distance and a passage is
 *      one Leg (decision 99). The nights are the local midnights inside each stored Stay, by kind (decision 108). No delay, zones or hold-back.
 *      Countries are the distinct stored countries of the Stays and of the Leg starts and ends (decision #131). Pure.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;

namespace NashaLib.Tracking;

// A Leg counts, open or closed, when Since <= Start. A Stay counts for the nights it spans (S3), when Since <= Start.
public sealed class LifetimeStatsRequest(IReadOnlyList<Segment> segments, DateTimeOffset since, DateTimeOffset computedAt)
{
    public IReadOnlyList<Segment> Segments { get; } = segments ?? throw new ArgumentNullException(nameof(segments));

    public DateTimeOffset Since { get; } = since;

    public DateTimeOffset ComputedAt { get; } = computedAt;

    // S3: a night is a local midnight in the Stay's own stored zone; this only derives one that an older document lacks.
    public IPositionZones Zones { get; init; } = GeoPositionZones.Instance;
}

public static class LifetimeStatsCalculator
{
    public const string DetectorVersion = LifetimeSources.StoredLegs2;

    public const double MetresPerNauticalMile = 1852;

    public static LifetimeStats Calculate(LifetimeStatsRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        double metres = 0.0;
        int passages = 0;
        int atAnchor = 0, onMooring = 0, inMarina = 0, onPassage = 0;
        HashSet<string> daysSailed = new(StringComparer.Ordinal);
        HashSet<string> countries = new(StringComparer.Ordinal);
        foreach (Segment segment in request.Segments)
        {
            if (segment.Start < request.Since)
            {
                continue;
            }

            // A country counts when a stored Stay is in it; a Leg has none, and none stored counts for nothing.
            if (segment.Kind == SegmentKind.Stay && SegmentCountries.OrNull(segment.Country) is { } country)
            {
                countries.Add(country);
            }

            if (segment.Kind == SegmentKind.Leg)
            {
                metres += segment.DistanceM;
                passages++;

                // S3: a night on passage is a local midnight inside any stored Leg, open or hidden too, in the zone where the Leg starts (about one night off per zone change, and the ship's clocks are not modelled).
                TimeZoneInfo legZone = SegmentZones.StartZone(segment, request.Zones);
                onPassage += LegStaySplitter.LocalMidnightsBetween(segment.Start, segment.End, legZone);

                // Decision #119: every local date from the Leg's start to its end, compared as plain calendar dates across zones.
                DateTime lastDay = TimeZoneInfo.ConvertTime(segment.End, legZone).Date;
                for (DateTime day = TimeZoneInfo.ConvertTime(segment.Start, legZone).Date; day <= lastDay; day = day.AddDays(1))
                {
                    daysSailed.Add(day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
                }

                continue;
            }

            // S3: every stored Stay counts, the open one, a hidden one and one inside a privacy zone too; a Stay with no kind is a Marina.
            int nights = LegStaySplitter.LocalMidnightsBetween(segment.Start, segment.End, SegmentZones.StartZone(segment, request.Zones));
            switch (segment.StayKind ?? StayKind.Marina)
            {
                case StayKind.Anchor:
                    atAnchor += nights;
                    break;
                case StayKind.Mooring:
                    onMooring += nights;
                    break;
                case StayKind.LaidUp:
                    // Open item #123: a long stay is a year in a marina, not a year of nights; it has no counter.
                    break;
                default:
                    inMarina += nights;
                    break;
            }
        }

        Dictionary<string, string> sources = new(StringComparer.Ordinal);
        foreach (string counter in LifetimeCounters.All)
        {
            sources[counter] = counter switch
            {
                LifetimeCounters.MilesSailed or LifetimeCounters.Passages => LifetimeSources.StoredLegs2,
                LifetimeCounters.NightsOnPassage => LifetimeSources.StoredLegs3,
                LifetimeCounters.DaysSailed => LifetimeSources.StoredLegs4,
                LifetimeCounters.CountriesVisited => LifetimeSources.StoredCountries1,
                LifetimeCounters.NightsAtAnchor or LifetimeCounters.NightsOnMooring or LifetimeCounters.NightsInMarina => LifetimeSources.StoredStays2,
                _ => LifetimeSources.Pending,
            };
        }

        return new LifetimeStats(
            Math.Round(metres / MetresPerNauticalMile, 1),
            passages,
            NightsAtAnchor: atAnchor,
            NightsOnMooring: onMooring,
            NightsInMarina: inMarina,
            CountriesVisited: countries.Count,
            request.Since,
            request.ComputedAt,
            DetectorVersion,
            sources)
        {
            NightsOnPassage = onPassage,
            DaysSailed = daysSailed.Count,
        };
    }
}
