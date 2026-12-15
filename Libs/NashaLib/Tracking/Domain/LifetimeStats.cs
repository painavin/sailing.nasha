/*
 * Module Name
 *
 *      LifetimeStats.cs
 *
 * Abstract
 *
 *      The derived "Nasha by the numbers" record (docs/architecture/tracking/gps-fix-serving.md section 6 and docs/architecture/boat/boat-data.md section 1 and docs/architecture/tracking/gps-fix-privacy.md section 5): six public counters plus what produced each. No position
 *      and no per-GPS-fix time is ever in it. Definitions: docs/architecture/tracking/gps-fix-processing.md section 7. Pure data.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;

namespace NashaLib.Tracking;

// The names of the counters; the same names are the JSON fields of the public response.
public static class LifetimeCounters
{
    public const string MilesSailed = "milesSailed";

    public const string Passages = "passages";

    public const string NightsAtAnchor = "nightsAtAnchor";

    public const string NightsOnMooring = "nightsOnMooring";

    public const string NightsInMarina = "nightsInMarina";

    public const string NightsOnPassage = "nightsOnPassage";

    public const string DaysSailed = "daysSailed";

    public const string CountriesVisited = "countriesVisited";
}

// The numbers are live: ComputedAt is when we ran.
public sealed record LifetimeStats(
    double MilesSailedNm,
    int Passages,
    int NightsAtAnchor,
    int NightsOnMooring,
    int NightsInMarina,
    int CountriesVisited,
    DateTimeOffset Since,
    DateTimeOffset ComputedAt)
{
    // The `type` of the stored document in the logbook container.
    public const string DocumentType = "lifetime-stats";

    // Local midnights inside every stored Leg (docs/architecture/tracking/gps-fix-privacy.md section 5); a record stored before the counter existed reads 0 until the next recount.
    public int NightsOnPassage { get; init; }

    // Distinct local dates on which any stored Leg was underway (docs/architecture/tracking/gps-fix-processing.md section 7.1); a record stored before the counter existed reads 0 until the next recount.
    public int DaysSailed { get; init; }

    // Same numbers, whatever the times: ComputedAt moves with the clock, so it is not a change in the result.
    public bool SameResultAs(LifetimeStats? other) =>
        other is not null
        && MilesSailedNm == other.MilesSailedNm
        && Passages == other.Passages
        && NightsAtAnchor == other.NightsAtAnchor
        && NightsOnMooring == other.NightsOnMooring
        && NightsInMarina == other.NightsInMarina
        && NightsOnPassage == other.NightsOnPassage
        && DaysSailed == other.DaysSailed
        && CountriesVisited == other.CountriesVisited
        && Since == other.Since;
}
