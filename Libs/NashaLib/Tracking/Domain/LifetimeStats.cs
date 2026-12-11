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

    public const string CountriesVisited = "countriesVisited";

    public static readonly IReadOnlyList<string> All =
        [MilesSailed, Passages, NightsAtAnchor, NightsOnMooring, NightsInMarina, CountriesVisited];
}

// What a Sources entry can say: a detector's version, or that no detector exists yet (0 then means "not built", not "none").
public static class LifetimeSources
{
    public const string Pending = "pending";

    public const string PublishedPassages1 = "published-passages-1";
}

// ComputedThrough is the cutoff the numbers cover (now minus the public delay when computed); ComputedAt is when we ran.
public sealed record LifetimeStats(
    double MilesSailedNm,
    int Passages,
    int NightsAtAnchor,
    int NightsOnMooring,
    int NightsInMarina,
    int CountriesVisited,
    DateTimeOffset Since,
    DateTimeOffset ComputedThrough,
    DateTimeOffset ComputedAt,
    string DetectorVersion,
    IReadOnlyDictionary<string, string> Sources)
{
    // The `type` of the stored document in the logbook container.
    public const string DocumentType = "lifetime-stats";

    // Same numbers and sources, whatever the times: ComputedThrough moves with the clock, so it is not a change in the result.
    public bool SameResultAs(LifetimeStats? other) =>
        other is not null
        && MilesSailedNm == other.MilesSailedNm
        && Passages == other.Passages
        && NightsAtAnchor == other.NightsAtAnchor
        && NightsOnMooring == other.NightsOnMooring
        && NightsInMarina == other.NightsInMarina
        && CountriesVisited == other.CountriesVisited
        && Since == other.Since
        && DetectorVersion == other.DetectorVersion
        && Sources.Count == other.Sources.Count
        && Sources.All(source => other.Sources.TryGetValue(source.Key, out var value) && value == source.Value);
}
