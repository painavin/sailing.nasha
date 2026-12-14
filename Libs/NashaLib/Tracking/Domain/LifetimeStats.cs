/*
 * Module Name
 *
 *      LifetimeStats.cs
 *
 * Abstract
 *
 *      The derived "Nasha by the numbers" record (L9, S1, S3): six public counters plus what produced each. No position
 *      and no per-GPS-fix time is ever in it. Definitions and noise rules: docs/guides/lifetime-stats.md. Pure data.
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

// The keys of LifetimeStats.Sources; the same names are the JSON fields of the public response.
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

    public static readonly IReadOnlyList<string> All =
        [MilesSailed, Passages, NightsAtAnchor, NightsOnMooring, NightsInMarina, NightsOnPassage, DaysSailed, CountriesVisited];
}

// What a Sources entry can say: a detector's version, or that no recount has been stored yet (0 then means "not counted", not "none").
public static class LifetimeSources
{
    public const string Pending = "pending";

    public const string StoredLegs2 = "stored-legs-2";

    // Open item #75: the three night counters, counted from the stored Stays by kind; a Laid up Stay counts in none (open item #123).
    public const string StoredStays2 = "stored-stays-2";

    // Nights on passage, counted from every stored Leg; stored-legs-2 stays the label of the miles and passages.
    public const string StoredLegs3 = "stored-legs-3";

    // Days sailed (decision #119): the distinct local dates touched by every stored Leg.
    public const string StoredLegs4 = "stored-legs-4";

    // Countries visited (decision #131): the distinct stored countries of every Stay and of every Leg's start and end.
    public const string StoredCountries1 = "stored-countries-1";
}

// The numbers are live: ComputedAt is when we ran. Old stored records may still carry a ComputedThrough, which is ignored.
public sealed record LifetimeStats(
    double MilesSailedNm,
    int Passages,
    int NightsAtAnchor,
    int NightsOnMooring,
    int NightsInMarina,
    int CountriesVisited,
    DateTimeOffset Since,
    DateTimeOffset ComputedAt,
    string DetectorVersion,
    IReadOnlyDictionary<string, string> Sources)
{
    // The `type` of the stored document in the logbook container.
    public const string DocumentType = "lifetime-stats";

    // Local midnights inside every stored Leg (S3); a record stored before the counter existed reads 0 until the next recount.
    public int NightsOnPassage { get; init; }

    // Distinct local dates on which any stored Leg was underway (decision #119); a record stored before the counter existed reads 0 until the next recount.
    public int DaysSailed { get; init; }

    // Same numbers and sources, whatever the times: ComputedAt moves with the clock, so it is not a change in the result.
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
        && Since == other.Since
        && DetectorVersion == other.DetectorVersion
        && Sources.Count == other.Sources.Count
        && Sources.All(source => other.Sources.TryGetValue(source.Key, out string? value) && value == source.Value);
}
