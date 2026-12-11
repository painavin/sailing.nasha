/*
 * Module Name
 *
 *      StatsApi.cs
 *
 * Abstract
 *
 *      Public lifetime stats (L9, S1, S3), anonymous by design: the stored derived record as counters only. Reads
 *      nothing else, so no fixes, positions, fix times or current stay. No record yet is all zeros, never an error.
 *      Hosts add the public cache header on success only.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

using NashaLib.Common;
using NashaLib.Tracking;


namespace NashaApi.Apis;

public static class StatsRoutes
{
    public const string Lifetime = "stats/lifetime";
}

// Miles are nautical miles. Sources says what produced each counter ("pending" means no detector yet, so 0 is not a measurement).
// ComputedThrough is the delayed cutoff the numbers cover; null before the first run.
public sealed record LifetimeStatsResponse(
    double MilesSailed,
    int Passages,
    int NightsAtAnchor,
    int NightsOnMooring,
    int NightsInMarina,
    int CountriesVisited,
    DateTimeOffset Since,
    DateTimeOffset? ComputedThrough,
    IReadOnlyDictionary<string, string> Sources);

public sealed class StatsApi(ILifetimeStatsStore store, IOptionsMonitor<LifetimeStatsOptions> options)
{
    // An hour: the figures change only when the processor runs, and the delay already blurs them.
    public const string CacheControl = "public, max-age=3600";

    public async Task<Result<LifetimeStatsResponse>> GetLifetimeAsync(CancellationToken cancellationToken)
    {
        var stored = await store.GetAsync(Vessels.Nasha, cancellationToken);
        if (stored.IsFailure)
        {
            return stored.Error;
        }

        return stored.Value is { } stats
            ? new LifetimeStatsResponse(
                stats.MilesSailedNm,
                stats.Passages,
                stats.NightsAtAnchor,
                stats.NightsOnMooring,
                stats.NightsInMarina,
                stats.CountriesVisited,
                stats.Since.ToUniversalTime(),
                stats.ComputedThrough.ToUniversalTime(),
                new Dictionary<string, string>(stats.Sources, StringComparer.Ordinal))
            : new LifetimeStatsResponse(
                0,
                0,
                0,
                0,
                0,
                0,
                options.CurrentValue.Since.ToUniversalTime(),
                null,
                LifetimeCounters.All.ToDictionary(counter => counter, _ => LifetimeSources.Pending, StringComparer.Ordinal));
    }

    // Only a good answer is cacheable; a failure must be asked again.
    public static void MarkPublicCache(HttpResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.Headers.CacheControl = CacheControl;
    }
}
