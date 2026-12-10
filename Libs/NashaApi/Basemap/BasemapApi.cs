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
using System.Threading;
using System.Threading.Tasks;

using Azure.Storage.Blobs;
using Azure.Storage.Sas;

using Microsoft.Extensions.Options;

using NashaLib.Common;


namespace NashaApi.Apis;

public sealed record BasemapTokenResponse(string BaseUrl, string Token, DateTimeOffset ExpiresAt);

// Anonymous on purpose (the public Map card needs it). The token only keeps the raw blob URL from being hot-linked casually.
public sealed class BasemapApi(
    Lazy<BlobServiceClient> lazyService,
    IOptions<BasemapTokenOptions> options,
    IOptions<NashaOptions> nasha,
    TimeProvider timeProvider)
{
    public const string Route = "basemap/token";

    // Lazy because Local registers no Azure client (design rule 2) and never signs.

    // Where the local host serves the same files (BasemapFiles.Prefix), with no token.
    public const string LocalBaseUrl = "/basemap";

    // Starts a little in the past so a slightly slow client clock doesn't see "not yet valid".
    public static readonly TimeSpan ClockSkew = TimeSpan.FromMinutes(5);

    // Distinct callers tracked per window; past this, new callers are refused rather than growing memory.
    public const int MaxTrackedCallers = 10_000;

    public static readonly TimeSpan RateWindow = TimeSpan.FromMinutes(1);

    private readonly SemaphoreSlim _renewGate = new(1, 1);

    private readonly Lock _rateGate = new();

    private readonly Dictionary<string, int> _calls = new(StringComparer.Ordinal);

    private DateTimeOffset _windowStart;

    private BasemapTokenResponse? _cached;

    public async Task<Result<BasemapTokenResponse>> GetTokenAsync(string? callerAddress, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var now = timeProvider.GetUtcNow();
        if (nasha.Value.Environment == NashaEnvironment.Local)
        {
            return new BasemapTokenResponse(LocalBaseUrl, string.Empty, now + settings.TokenLifetime);
        }

        if (!TryCountCall(callerAddress, now, settings.RateLimitPerMinute))
        {
            return Error.RateLimited("Too many map token requests; try again in a minute.");
        }

        if (_cached is { } fresh && fresh.ExpiresAt - now >= settings.RenewalMargin)
        {
            return fresh;
        }

        await _renewGate.WaitAsync(cancellationToken);
        try
        {
            now = timeProvider.GetUtcNow();
            if (_cached is { } renewed && renewed.ExpiresAt - now >= settings.RenewalMargin)
            {
                return renewed;
            }

            // A failure here (no Blob Delegator role, Entra down) is infrastructure: it throws, and the host answers 500.
            _cached = await SignAsync(settings, now, cancellationToken);
            return _cached;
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
        return new BasemapTokenResponse(container.Uri.AbsoluteUri.TrimEnd('/'), token, expires);
    }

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
