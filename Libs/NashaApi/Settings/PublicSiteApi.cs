/*
 * Module Name
 *
 *      PublicSiteApi.cs
 *
 * Abstract
 *
 *      GET /api/public/site: the stored settings the public site shows, for anyone. A fixed record, not a view of
 *      GET /api/settings: a field exists only for a catalog row that publishes and is wired. No parameter is read.
 *      Rules and how to add a value: docs/architecture/public-site-values.md.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Settings;


namespace NashaApi.Apis;

public static class PublicSiteRoutes
{
    public const string Site = "public/site";
}

// Version changes whenever any value does, so the browser can tell a change without conditional requests (a short hex hash of the values).
public sealed record PublicSiteResponse(string GeneralPlans, string Version);

public sealed class PublicSiteApi(
    ISettingsReader settings,
    IOptionsMonitor<SiteOptions> site,
    TimeProvider timeProvider,
    IRateLimiter limiter)
{
    // Field name on the wire (camelCase) to the catalog key it publishes; PublicSiteApiFacts pins this to the catalog's publishes and wired rows.
    public static readonly IReadOnlyDictionary<string, string> FieldKeys = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["generalPlans"] = "Nasha:General:GeneralPlans",
    };

    [FixedLimit(FixedLimitArea.Requests, "How long browsers and the edge may keep the public site values answer")]
    public const string CacheControl = "public, max-age=60";

    [FixedLimit(FixedLimitArea.Requests, "How long the public site values answer is kept in memory per instance")]
    public static readonly TimeSpan CacheLifetime = TimeSpan.FromSeconds(60);

    public const int RateLimitPerMinute = SiteOptions.DefaultPublicRateLimitPerMinute;

    private const int VersionLength = 8;

    private sealed record CacheEntry(PublicSiteResponse Response, DateTimeOffset At);

    private volatile CacheEntry? _cached;

    private long _generation;

    private IDisposable? _settingsWatch;

    // A saved setting drops the kept answer on this host at once; other hosts catch up within the cache windows.
    public PublicSiteApi WatchSettings()
    {
        _settingsWatch?.Dispose();
        _settingsWatch = ChangeToken.OnChange(settings.GetChangeToken, Clear);
        return this;
    }

    public void Clear()
    {
        Interlocked.Increment(ref _generation);
        _cached = null;
    }

    public async Task<Result<PublicSiteResponse>> GetAsync(string? callerAddress, CancellationToken cancellationToken)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        if (!limiter.TryAcquire(RateLimitPolicies.PublicSite, callerAddress, site.CurrentValue.PublicRateLimitPerMinute, now))
        {
            return Error.RateLimited("Too many requests; try again in a minute.");
        }

        CacheEntry? kept = _cached;
        if (kept is not null && now >= kept.At && now - kept.At < CacheLifetime)
        {
            return kept.Response;
        }

        long generation = Interlocked.Read(ref _generation);

        // Throws when the settings never loaded or cannot be read: the host answers its fixed 500, never the catalog defaults.
        SettingsSnapshot snapshot = await settings.GetAsync(cancellationToken);
        PublicSiteResponse response = ToResponse(snapshot);

        // A read that began before a Clear must not put its older answer back. Failures are never kept.
        if (generation == Interlocked.Read(ref _generation))
        {
            _cached = new CacheEntry(response, now);
        }

        return response;
    }

    // A text never saved is empty, not the catalog's sample sentence. An empty saved text is a real answer.
    private static PublicSiteResponse ToResponse(SettingsSnapshot snapshot)
    {
        string key = FieldKeys["generalPlans"];
        string generalPlans = snapshot.IsSet(key) ? snapshot.Get<string>(key) ?? string.Empty : string.Empty;
        string hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"generalPlans={generalPlans}")));
        return new PublicSiteResponse(generalPlans, hash[..VersionLength]);
    }

    // Only a good answer is cacheable; a failure must be asked again.
    public static void MarkPublicCache(HttpResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.Headers.CacheControl = CacheControl;
    }
}
