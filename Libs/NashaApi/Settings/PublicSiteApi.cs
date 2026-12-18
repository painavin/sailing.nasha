/*
 * Module Name
 *
 *      PublicSiteApi.cs
 *
 * Reference
 *
 *      docs/architecture/site/public-site-values.md
 *
 * Abstract
 *
 *      GET /api/public/site: the stored settings the public site shows, for
 *      anyone. A fixed record, not a view of GET /api/settings: a field exists
 *      only for a catalog row that publishes and is wired, plus the named
 *      computed fields (the region of the last public GPS fix). No parameter is
 *      read. Rules and how to add a value: public-site-values.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Mapping.GeoNames;
using NashaLib.Settings;
using NashaLib.Tracking;

namespace NashaApi.Apis;

public static class PublicSiteRoutes
{
    public const string Site = "public/site";
}

// Version changes whenever any value does, so the browser can tell a change
// without conditional requests (a short hex hash of the values). Region is
// computed (the public region text at the last public GPS fix), empty when
// there is none; the four switches are display switches only.
public sealed record PublicSiteResponse(
    string GeneralPlans,
    string CruisingRegion,
    string Region,
    bool GeoNamesPublic,
    bool GeoNamesPrivate,
    bool SeamapPublic,
    bool SeamapPrivate,
    string Version
);

public sealed class PublicSiteApi(
    ISettingsReader settings,
    IOptionsMonitor<SiteOptions> site,
    TimeProvider timeProvider,
    IRateLimiter limiter,
    IPublicPassageSource passages,
    IRegionNames regions
)
{
    // Field name on the wire (camelCase) to the catalog key it publishes;
    // PublicSiteApiFacts pins this to the catalog's publishes and wired rows.
    public static readonly IReadOnlyDictionary<string, string> FieldKeys =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["generalPlans"] = "Nasha:General:GeneralPlans",
            ["cruisingRegion"] = "Nasha:General:CruisingRegion",
            ["geoNamesPublic"] = SettingKeys.BasemapGeoNamesPublic,
            ["geoNamesPrivate"] = SettingKeys.BasemapGeoNamesPrivate,
            ["seamapPublic"] = SettingKeys.BasemapSeamapPublic,
            ["seamapPrivate"] = SettingKeys.BasemapSeamapPrivate,
        };

    // The fields that are not a stored setting; PublicSiteApiFacts pins this
    // list so nothing else joins unnoticed.
    public static readonly IReadOnlyList<string> ComputedFields = ["region"];

    [FixedLimit(
        FixedLimitArea.Requests,
        "How long browsers and the edge may keep the public site values answer"
    )]
    public const string CacheControl = "public, max-age=60";

    [FixedLimit(
        FixedLimitArea.Requests,
        "How long the public site values answer is kept in memory per instance"
    )]
    public static readonly TimeSpan CacheLifetime = TimeSpan.FromSeconds(60);

    public const int RateLimitPerMinute =
        SiteOptions.DefaultPublicRateLimitPerMinute;

    private const int VersionLength = 8;

    private sealed record CacheEntry(
        PublicSiteResponse Response,
        DateTimeOffset At
    );

    private volatile CacheEntry? _cached;

    private long _generation;

    private IDisposable? _settingsWatch;

    // A saved setting drops the kept answer on this host at once; other hosts
    // catch up within the cache windows.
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

    public async Task<Result<PublicSiteResponse>> GetAsync(
        string? callerAddress,
        CancellationToken cancellationToken
    )
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        if (
            !limiter.TryAcquire(
                RateLimitPolicies.PublicSite,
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

        CacheEntry? kept = _cached;
        if (kept is not null && now >= kept.At && now - kept.At < CacheLifetime)
        {
            return kept.Response;
        }

        long generation = Interlocked.Read(ref _generation);

        // Throws when the settings never loaded or cannot be read: the host
        // answers its fixed 500, never the catalog defaults.
        SettingsSnapshot snapshot = await settings.GetAsync(cancellationToken);
        PublicSiteResponse response = ToResponse(
            snapshot,
            await RegionAsync(cancellationToken)
        );

        // A read that began before a Clear must not put its older answer back.
        // Failures are never kept.
        if (generation == Interlocked.Read(ref _generation))
        {
            _cached = new CacheEntry(response, now);
        }

        return response;
    }

    // The region text at the last public GPS fix, taken from the same public
    // passages the public map shows (after the delay, zones trimmed, hold-back
    // applied), so it can never name a place the public cannot see. No public
    // GPS fix, or no name, is empty. An unreadable public source throws: the
    // host answers its fixed 500, never a guess.
    private async Task<string> RegionAsync(CancellationToken cancellationToken)
    {
        Result<PublicPassageSet> set = await passages.GetAsync(
            Vessels.Nasha,
            cancellationToken
        );
        if (set.IsFailure)
        {
            throw new InvalidOperationException(
                $"The public passages could not be read, so the public site answer is not given: {set.Error.Message}"
            );
        }

        PublicPoint? last = set
            .Value.Passages.SelectMany(passage => passage.Points)
            .MaxBy(point => point.Time);
        return last is null
            ? string.Empty
            : SegmentPlaces.OrNull(
                await regions.RegionTextAtAsync(
                    last.Latitude,
                    last.Longitude,
                    cancellationToken
                )
            ) ?? string.Empty;
    }

    // The general plans default is empty, so a text never saved and an empty
    // saved text both answer empty; the cruising region is the Owner's text as
    // saved, else its catalog default; a switch never saved is off.
    private static PublicSiteResponse ToResponse(
        SettingsSnapshot snapshot,
        string region
    )
    {
        string generalPlans = snapshot.Get<string>(FieldKeys["generalPlans"])
            ?? string.Empty;
        string cruisingRegion = snapshot.Get<string>(
            FieldKeys["cruisingRegion"]
        ) ?? string.Empty;
        bool geoNamesPublic = snapshot.Get<bool>(FieldKeys["geoNamesPublic"]);
        bool geoNamesPrivate = snapshot.Get<bool>(FieldKeys["geoNamesPrivate"]);
        bool seamapPublic = snapshot.Get<bool>(FieldKeys["seamapPublic"]);
        bool seamapPrivate = snapshot.Get<bool>(FieldKeys["seamapPrivate"]);
        string values =
            $"generalPlans={generalPlans}\ncruisingRegion={cruisingRegion}\nregion={region}\ngeoNamesPublic={geoNamesPublic}\ngeoNamesPrivate={geoNamesPrivate}\nseamapPublic={seamapPublic}\nseamapPrivate={seamapPrivate}";
        string hash = Convert.ToHexStringLower(
            SHA256.HashData(Encoding.UTF8.GetBytes(values))
        );
        return new PublicSiteResponse(
            generalPlans,
            cruisingRegion,
            region,
            geoNamesPublic,
            geoNamesPrivate,
            seamapPublic,
            seamapPrivate,
            hash[..VersionLength]
        );
    }

    // Only a good answer is cacheable; a failure must be asked again.
    public static void MarkPublicCache(HttpResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.Headers.CacheControl = CacheControl;
    }
}
