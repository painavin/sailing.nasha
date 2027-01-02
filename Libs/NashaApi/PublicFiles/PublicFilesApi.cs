/*
 * Module Name
 *
 *      PublicFilesApi.cs
 *
 * Reference
 *
 *      docs/architecture/site/public-files.md section 3
 *      docs/architecture/site/public-files-api.md section 1
 *
 * Abstract
 *
 *      GET /api/public-files/token: a short-lived read-only token for an
 *      allowlisted public container, the names in a folder and the container
 *      profile's choices. Anonymous on purpose; the token only keeps raw blob
 *      URLs from being hot-linked.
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
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using NashaApi.Helpers;
using NashaLib.Common;

namespace NashaApi.Apis;

public sealed record PublicFilesRequest(
    string? Container,
    string? Folder,
    string? CallerAddress
);

public sealed partial class PublicFilesApi(
    ContainerReadTokens tokens,
    IEnumerable<IPublicContainerProfile> profiles,
    LocalPublicFiles local,
    IOptionsMonitor<PublicFilesOptions> options,
    IOptions<NashaOptions> nasha,
    TimeProvider timeProvider,
    IRateLimiter limiter
)
{
    private static readonly ConcurrentDictionary<
        string,
        RateLimitPolicy
    > _policies = new(StringComparer.Ordinal);

    // a-z, 0-9 and hyphen words joined by single slashes: no "..", no leading
    // or trailing slash. \z, not $, which also matches before a final newline.
    [GeneratedRegex(
        "\\A[a-z0-9-]+(?:/[a-z0-9-]+)*\\z",
        RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 100
    )]
    private static partial Regex FolderPattern();

    public static bool IsValidFolder(string folder) =>
        folder.Length <= PublicFilesRoutes.MaxFolderLength
        && FolderPattern().IsMatch(folder);

    public async Task<Result<PublicFilesTokenResponse>> GetTokenAsync(
        PublicFilesRequest request,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        // The allowlist first: a name outside it signs, lists and counts
        // nothing.
        ContainerReadToken? token = tokens.TryGet(request.Container);
        if (token is null)
        {
            return Error.NotFound("Not a public container.");
        }

        Result<string> folder = NormalizeFolder(request.Folder);
        if (folder.IsFailure)
        {
            return folder.Error;
        }

        if (nasha.Value.Environment == NashaEnvironment.Local)
        {
            return await local.AnswerAsync(
                token.ContainerName,
                folder.Value,
                cancellationToken
            );
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        RateLimitPolicy policy = _policies.GetOrAdd(
            token.ContainerName,
            name => new RateLimitPolicy(
                "public-files-" + name,
                TimeSpan.FromMinutes(1)
            )
        );
        if (
            !limiter.TryAcquire(
                policy,
                request.CallerAddress,
                options
                    .CurrentValue
                    .Containers[token.ContainerName]
                    .RateLimitPerMinute,
                now
            )
        )
        {
            return Error.RateLimited(
                "Too many public file token requests; try again in a minute."
            );
        }

        IReadOnlyDictionary<string, string> selected =
            new Dictionary<string, string>();
        IPublicContainerProfile? profile = profiles.FirstOrDefault(candidate =>
            string.Equals(
                candidate.ContainerName,
                token.ContainerName,
                StringComparison.Ordinal
            )
        );
        if (profile is not null)
        {
            Result<IReadOnlyDictionary<string, string>> chosen =
                await profile.SelectAsync(token, now, cancellationToken);
            if (chosen.IsFailure)
            {
                return chosen.Error;
            }

            selected = chosen.Value;
        }

        ContainerReadGrant grant = await token.GetAsync(cancellationToken);
        IReadOnlyList<string> files =
            folder.Value.Length == 0
                ? []
                : await FolderFilesAsync(
                    token,
                    folder.Value,
                    cancellationToken
                );
        return new PublicFilesTokenResponse(
            grant.BaseUrl,
            grant.Token,
            grant.ExpiresAt,
            files,
            selected
        );
    }

    // Host start (Azure only): sign every container's first token and check the
    // basemap choice, so the first real call is a cache hit. No choice or a
    // missing file is logged once by the profile and the host carries on.
    public async Task WarmUpAsync(CancellationToken cancellationToken)
    {
        if (nasha.Value.Environment == NashaEnvironment.Local)
        {
            return;
        }

        foreach (
            string container in options.CurrentValue.Containers.Keys.Order(
                StringComparer.Ordinal
            )
        )
        {
            _ = await GetTokenAsync(
                new PublicFilesRequest(container, null, "warm-up"),
                cancellationToken
            );
        }
    }

    private static Result<string> NormalizeFolder(string? folder)
    {
        if (string.IsNullOrEmpty(folder))
        {
            return string.Empty;
        }

        return IsValidFolder(folder)
            ? folder
            : Error.Validation(
                PublicFilesRoutes.FolderParameter,
                "A folder is at most 64 characters of a-z, 0-9, hyphen and slash."
            );
    }

    // The direct children of the folder, by name relative to it.
    private static async Task<IReadOnlyList<string>> FolderFilesAsync(
        ContainerReadToken token,
        string folder,
        CancellationToken cancellationToken
    )
    {
        string prefix = folder + "/";
        IReadOnlyList<string> names = await token.ListAsync(
            prefix,
            cancellationToken
        );
        return
        [
            .. names
                .Where(name =>
                    name.StartsWith(prefix, StringComparison.Ordinal)
                )
                .Select(name => name[prefix.Length..])
                .Where(name =>
                    name.Length > 0
                    && !name.Contains('/', StringComparison.Ordinal)
                )
                .Order(StringComparer.Ordinal),
        ];
    }
}
