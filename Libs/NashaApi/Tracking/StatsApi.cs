/*
 * Module Name
 *
 *      StatsApi.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-serving.md section 6
 *      docs/architecture/boat/boat-data.md section 1
 *      docs/architecture/tracking/gps-fix-privacy.md section 5
 *      docs/architecture/tracking/gps-fix-privacy.md section 8
 *      docs/architecture/tracking/gps-fix-processing.md section 7.1
 *      docs/architecture/tracking/gps-fix-serving.md section 5
 *
 * Abstract
 *
 *      Public lifetime stats, anonymous by design: the stored derived record as
 *      counters only. Reads nothing else, so no GPS fixes, positions, GPS fix
 *      times or current stay. No record yet is all zeros, never an error. Hosts
 *      add the public cache header on success only.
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
using NashaLib.Settings;
using NashaLib.Tracking;

namespace NashaApi.Apis;

public static class StatsRoutes
{
    public const string Lifetime = "stats/lifetime";
}

// Miles are nautical miles. Before the first recount is stored every counter
// reads 0. No computed-at time on purpose: the site never reads one. The miles
// are live.
public sealed record LifetimeStatsResponse(
    double MilesSailed,
    int Passages,
    int NightsAtAnchor,
    int NightsOnMooring,
    int NightsInMarina,
    int NightsOnPassage,
    int DaysSailed,
    int CountriesVisited,
    DateTimeOffset Since
);

public sealed class StatsApi(
    ILifetimeStatsStore store,
    IOptionsMonitor<LifetimeStatsOptions> options,
    IOptionsMonitor<SiteOptions> site,
    TimeProvider timeProvider,
    IRateLimiter limiter
)
{
    // A minute: the counters are live, so a Stay kind change shows within the
    // queue's own latency, not an hour later.
    [FixedLimit(
        FixedLimitArea.Requests,
        "How long browsers and the edge may keep the lifetime stats answer"
    )]
    public const string CacheControl = "public, max-age=60";

    // Per client address and per instance, best effort; the minute of cache and
    // the limiter do the work.
    public const int RateLimitPerMinute =
        SiteOptions.DefaultPublicRateLimitPerMinute;

    // The query string is never read: it cannot change the answer or the cache
    // key.
    public async Task<Result<LifetimeStatsResponse>> GetLifetimeAsync(
        string? callerAddress,
        CancellationToken cancellationToken
    )
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        if (
            !limiter.TryAcquire(
                RateLimitPolicies.PublicStats,
                callerAddress,
                site.CurrentValue.PublicRateLimitPerMinute,
                now
            )
        )
        {
            return Error.RateLimited(
                "Too many requests; try again in a minute."
            );
        }

        Result<LifetimeStats?> stored = await store.GetAsync(
            Vessels.Nasha,
            cancellationToken
        );
        if (stored.IsFailure)
        {
            return stored.Error;
        }

        if (stored.Value is not { } stats)
        {
            return Pending();
        }

        return new LifetimeStatsResponse(
            stats.MilesSailedNm,
            stats.Passages,
            stats.NightsAtAnchor,
            stats.NightsOnMooring,
            stats.NightsInMarina,
            stats.NightsOnPassage,
            stats.DaysSailed,
            stats.CountriesVisited,
            stats.Since.ToUniversalTime()
        );
    }

    private LifetimeStatsResponse Pending() =>
        new(
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            options.CurrentValue.Since.ToUniversalTime()
        );

    // Only a good answer is cacheable; a failure must be asked again.
    public static void MarkPublicCache(HttpResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.Headers.CacheControl = CacheControl;
    }
}
