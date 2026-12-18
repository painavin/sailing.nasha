/*
 * Module Name
 *
 *      LifetimeStatsCalculator.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-serving.md section 6
 *      docs/architecture/tracking/gps-fix-privacy.md section 5
 *      docs/architecture/tracking/gps-fix-processing.md section 7.1
 *      docs/architecture/mapping/basemap-and-places.md#index-format-and-the-country-lookup
 *
 * Abstract
 *
 *      Works out the lifetime counters. Miles sailed and passages are measured
 *      today, both from the stored Leg segments, the open one included, that
 *      start at or after the owner's start date: the miles are their summed
 *      distance and a passage is one Leg. The nights are the local midnights
 *      inside each stored Stay, by kind. No delay, zones or hold-back.
 *      Countries are the distinct stored countries of the Stays and of the Leg
 *      starts and ends. Pure.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;

namespace NashaLib.Tracking;

// A Leg counts, open or closed, when Since <= Start. A Stay counts for the
// nights it spans, when Since <= Start.
public sealed class LifetimeStatsRequest(
    IReadOnlyList<Segment> segments,
    DateTimeOffset since,
    DateTimeOffset computedAt
)
{
    public IReadOnlyList<Segment> Segments { get; } =
        segments ?? throw new ArgumentNullException(nameof(segments));

    public DateTimeOffset Since { get; } = since;

    public DateTimeOffset ComputedAt { get; } = computedAt;

    // A night is a local midnight in the Stay's own stored zone; this only
    // derives one that an older document lacks.
    public IPositionZones Zones { get; init; } = GeoPositionZones.Instance;
}

public static class LifetimeStatsCalculator
{
    public const double MetresPerNauticalMile = 1852;

    public static LifetimeStats Calculate(LifetimeStatsRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        double metres = 0.0;
        int passages = 0;
        int atAnchor = 0,
            onMooring = 0,
            inMarina = 0,
            onPassage = 0;
        HashSet<string> daysSailed = new(StringComparer.Ordinal);
        HashSet<string> countries = new(StringComparer.Ordinal);
        foreach (Segment segment in request.Segments)
        {
            if (segment.Start < request.Since)
            {
                continue;
            }

            // A country counts when a stored Stay is in it; a Leg has none, and
            // none stored counts for nothing.
            if (
                segment.Kind == SegmentKind.Stay
                && SegmentCountries.OrNull(segment.Country) is { } country
            )
            {
                countries.Add(country);
            }

            if (segment.Kind == SegmentKind.Leg)
            {
                metres += segment.DistanceM;
                passages++;

                // A night on passage is a local midnight inside any stored Leg,
                // open or hidden too, in the zone where the Leg starts (about
                // one night off per zone change, and the ship's clocks are not
                // modelled).
                TimeZoneInfo legZone = SegmentZones.StartZone(
                    segment,
                    request.Zones
                );
                onPassage += LegStaySplitter.LocalMidnightsBetween(
                    segment.Start,
                    segment.End,
                    legZone
                );

                // Every local date from the Leg's start to its end, compared as
                // plain calendar dates across zones.
                DateTime lastDay = TimeZoneInfo
                    .ConvertTime(segment.End, legZone)
                    .Date;
                for (
                    DateTime day = TimeZoneInfo
                        .ConvertTime(segment.Start, legZone)
                        .Date;
                    day <= lastDay;
                    day = day.AddDays(1)
                )
                {
                    daysSailed.Add(
                        day.ToString(
                            "yyyy-MM-dd",
                            System.Globalization.CultureInfo.InvariantCulture
                        )
                    );
                }

                continue;
            }

            // Every stored Stay counts, the open one, a hidden one and one
            // inside a privacy zone too; a Stay with no kind is a Marina.
            int nights = LegStaySplitter.LocalMidnightsBetween(
                segment.Start,
                segment.End,
                SegmentZones.StartZone(segment, request.Zones)
            );
            switch (segment.StayKind ?? StayKind.Marina)
            {
                case StayKind.Anchor:
                    atAnchor += nights;
                    break;
                case StayKind.Mooring:
                    onMooring += nights;
                    break;
                case StayKind.LaidUp:
                    // Open item #123: a long stay is a year in a marina, not a
                    // year of nights; it has no counter.
                    break;
                default:
                    inMarina += nights;
                    break;
            }
        }

        return new LifetimeStats(
            Math.Round(metres / MetresPerNauticalMile, 1),
            passages,
            NightsAtAnchor: atAnchor,
            NightsOnMooring: onMooring,
            NightsInMarina: inMarina,
            CountriesVisited: countries.Count,
            request.Since,
            request.ComputedAt
        )
        {
            NightsOnPassage = onPassage,
            DaysSailed = daysSailed.Count,
        };
    }
}
