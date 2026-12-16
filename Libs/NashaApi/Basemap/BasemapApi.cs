/*
 * Module Name
 *
 *      BasemapApi.cs
 *
 * Reference
 *
 *      docs/architecture/mapping/basemap-and-places.md#dated-map-files
 *
 * Abstract
 *
 *      GET /api/basemap/token: a short-lived read-only SAS for the private basemap container (Local: no token, same-origin files).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Sas;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using NashaApi.Helpers;

using NashaLib.Common;
using NashaLib.Mapping;
using NashaLib.Mapping.Basemap;
using NashaLib.Mapping.GeoNames;
using NashaLib.Settings;


namespace NashaApi.Apis;

public sealed record BasemapTokenResponse(string BaseUrl, string Token, DateTimeOffset ExpiresAt, string TilesFile, string? GeoNamesFile = null, string? SeamapFile = null);

// Anonymous on purpose (the public Map card needs it). The token only keeps the raw blob URL from being hot-linked casually.
public sealed class BasemapApi(
    Lazy<BlobServiceClient> lazyService,
    IOptionsMonitor<BasemapTokenOptions> options,
    IOptions<NashaOptions> nasha,
    IOptions<PlacesOptions> places,
    IOptions<BasemapOptions> basemapFiles,
    ISettingsReader ownerSettings,
    TimeProvider timeProvider,
    IRateLimiter limiter,
    ILogger<BasemapApi> logger)
{
    public const string Route = "basemap/token";

    // Lazy because Local registers no Azure client (design rule 2) and never signs.

    // Where the local host serves the same files (BasemapFiles.Prefix), with no token.
    public const string LocalBaseUrl = "/basemap";

    // Local only: the host serves this file from the local folder. Azure has no default; the Owner chooses a maptiles file.
    public const string DefaultTilesFile = "tiles.pmtiles";

    // Local only: the host serves the configured GeoNames file under this name when it exists.
    public const string LocalGeoNamesFile = "geonames.pmtiles";

    // Local only: the host serves the configured Seamap file under this name when it exists. Azure answers the Owner's chosen seamap-<yyyymmdd>.pmtiles.
    public const string LocalSeamapFile = "seamap.pmtiles";

    // How long the list of map files in the container is trusted, so a deleted file shows within this plus one token renewal.
    [FixedLimit(FixedLimitArea.Requests, "How long the list of map files in the container is cached")]
    public static readonly TimeSpan ListingCacheLifetime = TimeSpan.FromMinutes(5);

    // Starts a little in the past so a slightly slow client clock doesn't see "not yet valid".
    [FixedLimit(FixedLimitArea.Time, "How far before now a map tile signature starts, so a slow client clock still works")]
    public static readonly TimeSpan ClockSkew = TimeSpan.FromMinutes(5);

    private readonly SemaphoreSlim _renewGate = new(1, 1);

    private readonly SemaphoreSlim _listGate = new(1, 1);

    private BasemapTokenResponse? _cached;

    private readonly ConcurrentDictionary<string, Listing> _listings = new(StringComparer.Ordinal);

    private sealed record Listing(IReadOnlyList<string> Files, DateTimeOffset At);

    private DateTimeOffset _warnedAt;

    public async Task<Result<BasemapTokenResponse>> GetTokenAsync(string? callerAddress, CancellationToken cancellationToken)
    {
        BasemapTokenOptions settings = options.CurrentValue;
        DateTimeOffset now = timeProvider.GetUtcNow();
        if (nasha.Value.Environment == NashaEnvironment.Local)
        {
            return new BasemapTokenResponse(LocalBaseUrl, string.Empty, now + settings.TokenLifetime, DefaultTilesFile, File.Exists(places.Value.ResolvedFile) ? LocalGeoNamesFile : null, File.Exists(basemapFiles.Value.ResolvedLocalSeamapFile) ? LocalSeamapFile : null);
        }

        if (!limiter.TryAcquire(RateLimitPolicies.Basemap, callerAddress, settings.RateLimitPerMinute, now))
        {
            return Error.RateLimited("Too many map token requests; try again in a minute.");
        }

        // The Owner's choice and nothing else; with none, or one that is gone, there is no map.
        Result<string> chosen = await ChosenFileAsync(settings, now, cancellationToken);
        if (chosen.IsFailure)
        {
            return chosen.Error;
        }

        string tilesFile = chosen.Value;
        string? geoNamesFile = await ChosenOptionalAsync(SettingKeys.PlacesGeoNamesFile, DatedFiles.GeoNamesPrefix, settings, now, cancellationToken);
        string? seamapFile = await ChosenOptionalAsync(SettingKeys.BasemapSeamapFile, DatedFiles.SeamapPrefix, settings, now, cancellationToken);
        if (_cached is { } fresh && fresh.ExpiresAt - now >= settings.RenewalMargin)
        {
            return fresh with { TilesFile = tilesFile, GeoNamesFile = geoNamesFile, SeamapFile = seamapFile };
        }

        await _renewGate.WaitAsync(cancellationToken);
        try
        {
            now = timeProvider.GetUtcNow();
            if (_cached is { } renewed && renewed.ExpiresAt - now >= settings.RenewalMargin)
            {
                return renewed with { TilesFile = tilesFile, GeoNamesFile = geoNamesFile, SeamapFile = seamapFile };
            }

            // A failure here (no Blob Delegator role, Entra down) is infrastructure: it throws, and the host answers 500.
            _cached = await SignAsync(settings, now, cancellationToken);
            return _cached with { TilesFile = tilesFile, GeoNamesFile = geoNamesFile, SeamapFile = seamapFile };
        }
        finally
        {
            _renewGate.Release();
        }
    }

    private async Task<BasemapTokenResponse> SignAsync(BasemapTokenOptions settings, DateTimeOffset now, CancellationToken cancellationToken)
    {
        BlobServiceClient service = lazyService.Value;
        DateTimeOffset starts = now - ClockSkew;
        DateTimeOffset expires = now + settings.TokenLifetime;
        Response<UserDelegationKey> key = await service.GetUserDelegationKeyAsync(starts, expires, cancellationToken);
        BlobContainerClient container = service.GetBlobContainerClient(settings.ContainerName);

        // Read only: no list, write, create or delete, so the container's contents can't be enumerated or changed with it.
        BlobSasBuilder sas = new(BlobContainerSasPermissions.Read, expires)
        {
            BlobContainerName = container.Name,
            Resource = "c",
            Protocol = SasProtocol.Https,
            StartsOn = starts,
        };
        string token = sas.ToSasQueryParameters(key.Value, service.AccountName).ToString();
        return new BasemapTokenResponse(container.Uri.AbsoluteUri.TrimEnd('/'), token, expires, string.Empty);
    }

    // Host start (Azure only): read the chosen file, check it is listed and sign the first SAS, so the first real call is a cache hit.
    // No choice or a missing file is logged once by the check itself and the host carries on.
    public async Task WarmUpAsync(CancellationToken cancellationToken)
    {
        if (nasha.Value.Environment == NashaEnvironment.Local)
        {
            return;
        }

        _ = await GetTokenAsync("warm-up", cancellationToken);
    }

    private async Task<Result<string>> ChosenFileAsync(BasemapTokenOptions settings, DateTimeOffset now, CancellationToken cancellationToken)
    {
        string? chosen = (await ownerSettings.GetAsync(cancellationToken)).Get<string>(SettingKeys.BasemapTilesFile);
        string? problem = null;
        if (string.IsNullOrEmpty(chosen))
        {
            problem = "No basemap file is chosen.";
        }
        else if (!DatedFiles.IsMatch(chosen, DatedFiles.MapTilesPrefix))
        {
            problem = "The chosen basemap file name is not maptiles-yyyymmdd.pmtiles.";
        }
        else if (!(await ListedAsync(settings, DatedFiles.MapTilesPrefix, now, cancellationToken)).Contains(chosen, StringComparer.Ordinal))
        {
            problem = "The chosen basemap file is not in the container.";
        }

        if (problem is null)
        {
            return chosen!;
        }

        // One warning per cache lifetime, not one per map load.
        if (now < _warnedAt || now - _warnedAt >= ListingCacheLifetime)
        {
            _warnedAt = now;
            logger.LogWarning("Basemap: {Problem} The map is not set up until the Owner chooses a file in Settings.", problem);
        }

        return Error.NotFound(problem);
    }

    // A chosen file the map does not need (GeoNames, Seamap): null when none is chosen, it is misnamed or it is not in the container; the map is not affected.
    private async Task<string?> ChosenOptionalAsync(string key, string prefix, BasemapTokenOptions settings, DateTimeOffset now, CancellationToken cancellationToken)
    {
        string? chosen = (await ownerSettings.GetAsync(cancellationToken)).Get<string>(key);
        return !string.IsNullOrEmpty(chosen)
            && DatedFiles.IsMatch(chosen, prefix)
            && (await ListedAsync(settings, prefix, now, cancellationToken)).Contains(chosen, StringComparer.Ordinal)
            ? chosen
            : null;
    }

    private async Task<IReadOnlyList<string>> ListedAsync(BasemapTokenOptions settings, string prefix, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (_listings.TryGetValue(prefix, out Listing? known) && IsListingFresh(known, now))
        {
            return known.Files;
        }

        await _listGate.WaitAsync(cancellationToken);
        try
        {
            now = timeProvider.GetUtcNow();
            if (_listings.TryGetValue(prefix, out Listing? raced) && IsListingFresh(raced, now))
            {
                return raced.Files;
            }

            // A listing failure is infrastructure: it throws, and the host answers 500.
            Listing listed = new(await DatedFiles.ListAsync(lazyService.Value.GetBlobContainerClient(settings.ContainerName), prefix, cancellationToken), now);
            _listings[prefix] = listed;
            return listed.Files;
        }
        finally
        {
            _listGate.Release();
        }
    }

    // A clock jump backwards counts as stale, so a bad clock can't pin an old answer.
    private static bool IsListingFresh(Listing listing, DateTimeOffset now) => now >= listing.At && now - listing.At < ListingCacheLifetime;
}
