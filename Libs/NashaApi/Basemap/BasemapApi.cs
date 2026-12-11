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
using Azure.Storage.Sas;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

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
    public static readonly TimeSpan TilesFileCacheLifetime = TimeSpan.FromMinutes(5);

    // Starts a little in the past so a slightly slow client clock doesn't see "not yet valid".
    public static readonly TimeSpan ClockSkew = TimeSpan.FromMinutes(5);

    // Distinct callers tracked per window; past this, new callers are refused rather than growing memory.
    public const int MaxTrackedCallers = 10_000;

    public static readonly TimeSpan RateWindow = TimeSpan.FromMinutes(1);

    private readonly SemaphoreSlim _renewGate = new(1, 1);

    private readonly Lock _rateGate = new();

    private readonly Dictionary<string, int> _calls = new(StringComparer.Ordinal);

    private DateTimeOffset _windowStart;

    private readonly SemaphoreSlim _tilesGate = new(1, 1);

    private BasemapTokenResponse? _cached;

    private string? _tilesFile;

    private DateTimeOffset _tilesFileReadAt;

    public async Task<Result<BasemapTokenResponse>> GetTokenAsync(string? callerAddress, CancellationToken cancellationToken)
    {
        var settings = options.CurrentValue;
        var now = timeProvider.GetUtcNow();
        if (nasha.Value.Environment == NashaEnvironment.Local)
        {
            return new BasemapTokenResponse(LocalBaseUrl, string.Empty, now + settings.TokenLifetime, DefaultTilesFile);
        }

        if (!TryCountCall(callerAddress, now, settings.RateLimitPerMinute))
        {
            return Error.RateLimited("Too many map token requests; try again in a minute.");
        }

        // Decision #88: the owner's choice wins; current.json stays as the fallback for one release.
        var chosen = (await ownerSettings.GetAsync(cancellationToken)).Get<string>(SettingKeys.BasemapTilesFile);
        var tilesFile = string.IsNullOrEmpty(chosen) ? await GetTilesFileAsync(settings, now, cancellationToken) : chosen;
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
        var service = lazyService.Value;
        var starts = now - ClockSkew;
        var expires = now + settings.TokenLifetime;
        var key = await service.GetUserDelegationKeyAsync(starts, expires, cancellationToken);
        var container = service.GetBlobContainerClient(settings.ContainerName);

        // Read only: no list, write, create or delete, so the container's contents can't be enumerated or changed with it.
        var sas = new BlobSasBuilder(BlobContainerSasPermissions.Read, expires)
        {
            BlobContainerName = container.Name,
            Resource = "c",
            Protocol = SasProtocol.Https,
            StartsOn = starts,
        };
        var token = sas.ToSasQueryParameters(key.Value, service.AccountName).ToString();
        return new BasemapTokenResponse(container.Uri.AbsoluteUri.TrimEnd('/'), token, expires, DefaultTilesFile);
    }

    // Host start (Azure only): sign the first SAS and read current.json so the first real call is a cache hit.
    public async Task WarmUpAsync(CancellationToken cancellationToken)
    {
        if (nasha.Value.Environment == NashaEnvironment.Local)
        {
            return;
        }

        var result = await GetTokenAsync("warm-up", cancellationToken);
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

            var name = await ReadCurrentAsync(settings, cancellationToken);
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
        var blob = lazyService.Value.GetBlobContainerClient(settings.ContainerName).GetBlobClient(CurrentBlobName);
        string json;
        try
        {
            var download = await blob.DownloadContentAsync(cancellationToken);
            json = download.Value.Content.ToString();
        }
        catch (RequestFailedException missing) when (missing.Status == 404)
        {
            return DefaultTilesFile;
        }

        string? name = null;
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("tiles", out var tiles)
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
            var message = $"{CurrentBlobName} in the '{settings.ContainerName}' container is invalid: it must be a JSON object with \"tiles\" set to a plain <name>.pmtiles file name.";
            logger.LogError("{Message}", message);
            throw new InvalidOperationException(message);
        }

        return name;
    }

    [GeneratedRegex(@"^[A-Za-z0-9._-]+\.pmtiles$", RegexOptions.CultureInvariant)]
    private static partial Regex TilesFilePattern();

    private bool TryCountCall(string? callerAddress, DateTimeOffset now, int limit)
    {
        lock (_rateGate)
        {
            if (now - _windowStart >= RateWindow || now < _windowStart)
            {
                _windowStart = now;
                _calls.Clear();
            }

            var caller = string.IsNullOrEmpty(callerAddress) ? "unknown" : callerAddress;
            if (!_calls.TryGetValue(caller, out var count) && _calls.Count >= MaxTrackedCallers)
            {
                return false;
            }

            _calls[caller] = count + 1;
            return count < limit;
        }
    }
}
