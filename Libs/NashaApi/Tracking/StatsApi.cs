/*
 * Module Name
 *
 *      StatsApi.cs
 *
 * Abstract
 *
 *      Public lifetime stats (L9, S1, S3), anonymous by design: the stored derived record as counters only. Reads
 *      nothing else, so no GPS fixes, positions, GPS fix times or current stay. No record yet is all zeros, never an error.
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
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using NashaApi.Helpers;

using NashaLib.Common;
using NashaLib.Tracking;


namespace NashaApi.Apis;

public static class StatsRoutes
{
    public const string Lifetime = "stats/lifetime";
}

// Miles are nautical miles. Sources says what produced each counter ("pending" means no detector yet, so 0 is not a measurement).
// No computed-at or cutoff time on purpose: the site never reads one, and a precise cutoff narrows the delay (S3).
public sealed record LifetimeStatsResponse(
    double MilesSailed,
    int Passages,
    int NightsAtAnchor,
    int NightsOnMooring,
    int NightsInMarina,
    int CountriesVisited,
    DateTimeOffset Since,
    IReadOnlyDictionary<string, string> Sources);

public sealed class StatsApi(
    ILifetimeStatsStore store,
    IOptionsMonitor<LifetimeStatsOptions> options,
    IOptionsMonitor<PublicTrackingOptions> publicOptions,
    IOptionsMonitor<SiteOptions> site,
    TimeProvider timeProvider,
    IRateLimiter limiter,
    ILogger<StatsApi> logger)
{
    // An hour: the figures change only when the processor runs, and the delay already blurs them.
    public const string CacheControl = "public, max-age=3600";

    // Per client address and per instance, best effort; the hour of cache does the real work.
    public const int RateLimitPerMinute = SiteOptions.DefaultPublicRateLimitPerMinute;

    // The query string is never read: it cannot change the answer or the cache key (F6).
    public async Task<Result<LifetimeStatsResponse>> GetLifetimeAsync(string? callerAddress, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        if (!limiter.TryAcquire(RateLimitPolicies.PublicStats, callerAddress, site.CurrentValue.PublicRateLimitPerMinute, now))
        {
            return Error.RateLimited("Too many requests; try again in a minute.");
        }

        var stored = await store.GetAsync(Vessels.Nasha, cancellationToken);
        if (stored.IsFailure)
        {
            return stored.Error;
        }

        if (stored.Value is not { } stats)
        {
            return Pending();
        }

        // S3: a record newer than now minus the current delay (the delay was raised since) is never served.
        if (stats.ComputedThrough.ToUniversalTime() > now - publicOptions.CurrentValue.Delay)
        {
            logger.LogWarning("The stored lifetime stats are newer than the public delay allows; serving the pending form until they are recomputed.");
            return Pending();
        }

        return new LifetimeStatsResponse(
            stats.MilesSailedNm,
            stats.Passages,
            stats.NightsAtAnchor,
            stats.NightsOnMooring,
            stats.NightsInMarina,
            stats.CountriesVisited,
            stats.Since.ToUniversalTime(),
            new Dictionary<string, string>(stats.Sources, StringComparer.Ordinal));
    }

    private LifetimeStatsResponse Pending() => new(
        0,
        0,
        0,
        0,
        0,
        0,
        options.CurrentValue.Since.ToUniversalTime(),
        LifetimeCounters.All.ToDictionary(counter => counter, _ => LifetimeSources.Pending, StringComparer.Ordinal));

    // Only a good answer is cacheable; a failure must be asked again.
    public static void MarkPublicCache(HttpResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.Headers.CacheControl = CacheControl;
    }
}
