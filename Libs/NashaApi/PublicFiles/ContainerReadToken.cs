/*
 * Module Name
 *
 *      ContainerReadToken.cs
 *
 * Reference
 *
 *      docs/architecture/site/public-files-api.md section 2
 *
 * Abstract
 *
 *      A cached read-only user delegation SAS for one public container, and its
 *      cached folder listing.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Sas;
using Microsoft.Extensions.Options;
using NashaLib.Settings;

namespace NashaApi.Apis;

public sealed record ContainerReadGrant(
    string BaseUrl,
    string Token,
    DateTimeOffset ExpiresAt
);

// The two storage calls the service makes; production fills them from the blob
// client, tests with counters.
public sealed record ContainerSource(
    Func<
        DateTimeOffset,
        DateTimeOffset,
        CancellationToken,
        Task<ContainerReadGrant>
    > SignAsync,
    Func<string, CancellationToken, Task<IReadOnlyList<string>>> ListAsync
)
{
    public static ContainerSource ForBlob(
        Lazy<BlobServiceClient> lazyService,
        string containerName
    ) =>
        new(
            async (starts, expires, cancellationToken) =>
            {
                BlobServiceClient service = lazyService.Value;
                Response<UserDelegationKey> key =
                    await service.GetUserDelegationKeyAsync(
                        starts,
                        expires,
                        cancellationToken
                    );
                BlobContainerClient container = service.GetBlobContainerClient(
                    containerName
                );

                // Read only: no list, write, create or delete, so the container's
                // contents can't be enumerated or changed with it.
                BlobSasBuilder sas = new(
                    BlobContainerSasPermissions.Read,
                    expires
                )
                {
                    BlobContainerName = container.Name,
                    Resource = "c",
                    Protocol = SasProtocol.Https,
                    StartsOn = starts,
                };
                string token = sas.ToSasQueryParameters(
                        key.Value,
                        service.AccountName
                    )
                    .ToString();
                return new ContainerReadGrant(
                    container.Uri.AbsoluteUri.TrimEnd('/'),
                    token,
                    expires
                );
            },
            async (prefix, cancellationToken) =>
            {
                List<string> names = [];
                BlobContainerClient container =
                    lazyService.Value.GetBlobContainerClient(containerName);
                await foreach (
                    BlobItem blob in container.GetBlobsAsync(
                        BlobTraits.None,
                        BlobStates.None,
                        prefix,
                        cancellationToken
                    )
                )
                {
                    names.Add(blob.Name);
                }

                return names;
            }
        );
}

public sealed class ContainerReadToken(
    string containerName,
    ContainerSource source,
    IOptionsMonitor<PublicFilesOptions> options,
    TimeProvider timeProvider
) : IPublicContainerListing
{
    // Starts a little in the past so a slightly slow client clock doesn't see
    // "not yet valid".
    [FixedLimit(
        FixedLimitArea.Time,
        "How far before now a public file signature starts, so a slow client clock still works"
    )]
    public static readonly TimeSpan ClockSkew = TimeSpan.FromMinutes(5);

    // Made-up folder names from strangers can't grow the cache past this.
    [FixedLimit(
        FixedLimitArea.Requests,
        "How many folder lists one public container keeps cached",
        "lists"
    )]
    public const int MaxCachedListings = 64;

    private readonly SemaphoreSlim _renewGate = new(1, 1);

    private readonly SemaphoreSlim _listGate = new(1, 1);

    private readonly ConcurrentDictionary<string, Listing> _listings = new(
        StringComparer.Ordinal
    );

    private volatile ContainerReadGrant? _cached;

    private sealed record Listing(
        IReadOnlyList<string> Names,
        DateTimeOffset At
    );

    public string ContainerName => containerName;

    public async Task<ContainerReadGrant> GetAsync(
        CancellationToken cancellationToken
    )
    {
        PublicContainerOptions settings = Settings();
        DateTimeOffset now = timeProvider.GetUtcNow();
        if (_cached is { } fresh && IsUsable(fresh, now, settings))
        {
            return fresh;
        }

        await _renewGate.WaitAsync(cancellationToken);
        try
        {
            now = timeProvider.GetUtcNow();
            if (_cached is { } renewed && IsUsable(renewed, now, settings))
            {
                return renewed;
            }

            // A failure here (no Blob Delegator role, Entra down) is
            // infrastructure: it throws, and the host answers 500.
            _cached = await source.SignAsync(
                now - ClockSkew,
                now + settings.TokenLifetime,
                cancellationToken
            );
            return _cached;
        }
        finally
        {
            _renewGate.Release();
        }
    }

    public async Task<IReadOnlyList<string>> ListAsync(
        string prefix,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(prefix);

        DateTimeOffset now = timeProvider.GetUtcNow();
        if (
            _listings.TryGetValue(prefix, out Listing? known)
            && IsListingFresh(known, now)
        )
        {
            return known.Names;
        }

        await _listGate.WaitAsync(cancellationToken);
        try
        {
            now = timeProvider.GetUtcNow();
            if (
                _listings.TryGetValue(prefix, out Listing? raced)
                && IsListingFresh(raced, now)
            )
            {
                return raced.Names;
            }

            // A listing failure is infrastructure: it throws, and the host
            // answers 500.
            Listing listed = new(
                await source.ListAsync(prefix, cancellationToken),
                now
            );
            Evict(now);
            _listings[prefix] = listed;
            return listed.Names;
        }
        finally
        {
            _listGate.Release();
        }
    }

    // Longest a miss may lean on the cache: a file uploaded since is found,
    // while a bad choice cannot make every request list the container.
    public static readonly TimeSpan MinRelistInterval = TimeSpan.FromSeconds(
        15
    );

    public async Task<IReadOnlyList<string>> ListAgainAsync(
        string prefix,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(prefix);

        await _listGate.WaitAsync(cancellationToken);
        try
        {
            DateTimeOffset now = timeProvider.GetUtcNow();
            if (
                _listings.TryGetValue(prefix, out Listing? known)
                && now >= known.At
                && now - known.At < MinRelistInterval
            )
            {
                return known.Names;
            }

            Listing listed = new(
                await source.ListAsync(prefix, cancellationToken),
                now
            );
            Evict(now);
            _listings[prefix] = listed;
            return listed.Names;
        }
        finally
        {
            _listGate.Release();
        }
    }

    private PublicContainerOptions Settings() =>
        options.CurrentValue.Containers[containerName];

    // A token signed under a longer lifetime that is now shorter is still
    // reused until its own margin is reached.
    private static bool IsUsable(
        ContainerReadGrant grant,
        DateTimeOffset now,
        PublicContainerOptions settings
    ) => grant.ExpiresAt - now >= settings.RenewalMargin;

    // A clock jump backwards counts as stale, so a bad clock can't pin an old
    // answer.
    private bool IsListingFresh(Listing listing, DateTimeOffset now) =>
        now >= listing.At
        && now - listing.At < options.CurrentValue.ListingCacheLifetime;

    // Called with the list gate held: room for one more entry, expired ones
    // first, then the oldest.
    private void Evict(DateTimeOffset now)
    {
        foreach (
            string stale in _listings
                .Where(pair => !IsListingFresh(pair.Value, now))
                .Select(pair => pair.Key)
                .ToList()
        )
        {
            _listings.TryRemove(stale, out _);
        }

        while (_listings.Count >= MaxCachedListings)
        {
            string oldest = _listings.MinBy(pair => pair.Value.At).Key;
            _listings.TryRemove(oldest, out _);
        }
    }
}

// One ContainerReadToken per allowlisted container, made on first use; a name
// outside the allowlist has none.
public sealed class ContainerReadTokens(
    Func<string, ContainerSource> sources,
    IOptionsMonitor<PublicFilesOptions> options,
    TimeProvider timeProvider
)
{
    private readonly ConcurrentDictionary<string, ContainerReadToken> _tokens =
        new(StringComparer.Ordinal);

    public ContainerReadToken? TryGet(string? containerName)
    {
        if (
            containerName is null
            || !options.CurrentValue.Containers.ContainsKey(containerName)
        )
        {
            return null;
        }

        return _tokens.GetOrAdd(containerName, name => new ContainerReadToken(
            name,
            sources(name),
            options,
            timeProvider
        ));
    }
}
