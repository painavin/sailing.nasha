/*
 * Module Name
 *
 *      BasemapApi.cs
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
using System.Collections.Generic;
using System.Text.Json;
using System.Text.RegularExpressions;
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
using NashaLib.Settings;


namespace NashaApi.Apis;

public sealed record BasemapTokenResponse(string BaseUrl, string Token, DateTimeOffset ExpiresAt, string TilesFile);

// Anonymous on purpose (the public Map card needs it). The token only keeps the raw blob URL from being hot-linked casually.
public sealed partial class BasemapApi(
    Lazy<BlobServiceClient> lazyService,
    IOptionsMonitor<BasemapTokenOptions> options,
    IOptions<NashaOptions> nasha,
    ISettingsReader ownerSettings,
    TimeProvider timeProvider,
    IRateLimiter limiter,
    ILogger<BasemapApi> logger)
{
    public const string Route = "basemap/token";

    // Lazy because Local registers no Azure client (design rule 2) and never signs.

    // Where the local host serves the same files (BasemapFiles.Prefix), with no token.
    public const string LocalBaseUrl = "/basemap";

    // The archive read when current.json is absent (and always in Local).
    public const string DefaultTilesFile = "tiles.pmtiles";

    // A tiny blob in the basemap container naming the archive to read: {"tiles":"tiles-20261209.pmtiles"}.
    public const string CurrentBlobName = "current.json";

    // How long a read of current.json is trusted, so a switch or rollback shows within this plus one token renewal.
    [FixedLimit(FixedLimitArea.Requests, "How long the map tiles file answer is cached")]
    public static readonly TimeSpan TilesFileCacheLifetime = TimeSpan.FromMinutes(5);

    // Starts a little in the past so a slightly slow client clock doesn't see "not yet valid".
    [FixedLimit(FixedLimitArea.Time, "How far before now a map tile signature starts, so a slow client clock still works")]
    public static readonly TimeSpan ClockSkew = TimeSpan.FromMinutes(5);

    private readonly SemaphoreSlim _renewGate = new(1, 1);

    private readonly SemaphoreSlim _tilesGate = new(1, 1);

    private BasemapTokenResponse? _cached;

    private string? _tilesFile;

    private DateTimeOffset _tilesFileReadAt;

    public async Task<Result<BasemapTokenResponse>> GetTokenAsync(string? callerAddress, CancellationToken cancellationToken)
    {
        BasemapTokenOptions settings = options.CurrentValue;
        DateTimeOffset now = timeProvider.GetUtcNow();
        if (nasha.Value.Environment == NashaEnvironment.Local)
        {
            return new BasemapTokenResponse(LocalBaseUrl, string.Empty, now + settings.TokenLifetime, DefaultTilesFile);
        }

        if (!limiter.TryAcquire(RateLimitPolicies.Basemap, callerAddress, settings.RateLimitPerMinute, now))
        {
            return Error.RateLimited("Too many map token requests; try again in a minute.");
        }

        // Decision #88: the owner's choice wins; current.json stays as the fallback for one release.
        string? chosen = (await ownerSettings.GetAsync(cancellationToken)).Get<string>(SettingKeys.BasemapTilesFile);
        string tilesFile = string.IsNullOrEmpty(chosen) ? await GetTilesFileAsync(settings, now, cancellationToken) : chosen;
        if (_cached is { } fresh && fresh.ExpiresAt - now >= settings.RenewalMargin)
        {
            return fresh with { TilesFile = tilesFile };
        }

        await _renewGate.WaitAsync(cancellationToken);
        try
        {
            now = timeProvider.GetUtcNow();
            if (_cached is { } renewed && renewed.ExpiresAt - now >= settings.RenewalMargin)
            {
                return renewed with { TilesFile = tilesFile };
            }

            // A failure here (no Blob Delegator role, Entra down) is infrastructure: it throws, and the host answers 500.
            _cached = await SignAsync(settings, now, cancellationToken);
            return _cached with { TilesFile = tilesFile };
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
        return new BasemapTokenResponse(container.Uri.AbsoluteUri.TrimEnd('/'), token, expires, DefaultTilesFile);
    }

    // Host start (Azure only): sign the first SAS and read current.json so the first real call is a cache hit.
    public async Task WarmUpAsync(CancellationToken cancellationToken)
    {
        if (nasha.Value.Environment == NashaEnvironment.Local)
        {
            return;
        }

        Result<BasemapTokenResponse> result = await GetTokenAsync("warm-up", cancellationToken);
        if (result.IsFailure)
        {
            throw new InvalidOperationException($"Basemap warm-up refused: {result.Error.Message}");
        }
    }

    private async Task<string> GetTilesFileAsync(BasemapTokenOptions settings, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (_tilesFile is { } known && IsTilesFileFresh(now))
        {
            return known;
        }

        await _tilesGate.WaitAsync(cancellationToken);
        try
        {
            now = timeProvider.GetUtcNow();
            if (_tilesFile is { } raced && IsTilesFileFresh(now))
            {
                return raced;
            }

            string name = await ReadCurrentAsync(settings, cancellationToken);
            _tilesFile = name;
            _tilesFileReadAt = now;
            return name;
        }
        finally
        {
            _tilesGate.Release();
        }
    }

    // A clock jump backwards counts as stale, so a bad clock can't pin an old answer.
    private bool IsTilesFileFresh(DateTimeOffset now) => now >= _tilesFileReadAt && now - _tilesFileReadAt < TilesFileCacheLifetime;

    // Only a missing current.json falls back; a present but invalid one throws (and is logged), never guessed around.
    private async Task<string> ReadCurrentAsync(BasemapTokenOptions settings, CancellationToken cancellationToken)
    {
        BlobClient blob = lazyService.Value.GetBlobContainerClient(settings.ContainerName).GetBlobClient(CurrentBlobName);
        string json;
        try
        {
            Response<BlobDownloadResult> download = await blob.DownloadContentAsync(cancellationToken);
            json = download.Value.Content.ToString();
        }
        catch (RequestFailedException missing) when (missing.Status == 404)
        {
            return DefaultTilesFile;
        }

        string? name = null;
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("tiles", out JsonElement tiles)
                && tiles.ValueKind == JsonValueKind.String)
            {
                name = tiles.GetString();
            }
        }
        catch (JsonException)
        {
            // Falls through to the invalid-file error below.
        }

        if (name is null || !TilesFilePattern().IsMatch(name) || name.Contains("..", StringComparison.Ordinal))
        {
            string message = $"{CurrentBlobName} in the '{settings.ContainerName}' container is invalid: it must be a JSON object with \"tiles\" set to a plain <name>.pmtiles file name.";
            logger.LogError("{Message}", message);
            throw new InvalidOperationException(message);
        }

        return name;
    }

    [GeneratedRegex(@"^[A-Za-z0-9._-]+\.pmtiles$", RegexOptions.CultureInvariant)]
    private static partial Regex TilesFilePattern();
}
