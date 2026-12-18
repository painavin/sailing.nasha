/*
 * Module Name
 *
 *      PublicFilesOptions.cs
 *
 * Reference
 *
 *      docs/architecture/site/public-files.md section 3
 *      docs/architecture/site/public-files-api.md section 3
 *
 * Abstract
 *
 *      Nasha:PublicFiles: the allowlist of public containers, each with its
 *      token lifetime, renewal margin and rate limit.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using NashaLib.Common;

namespace NashaApi.Apis;

public sealed class PublicContainerOptions
{
    public int TokenLifetimeMinutes { get; set; } = 60;

    // A cached token is reused until less than this remains, so every caller
    // gets at least this long.
    public int RenewalMarginMinutes { get; set; } = 15;

    // Per client address and per instance: best effort only.
    public int RateLimitPerMinute { get; set; } = 60;

    public TimeSpan TokenLifetime => TimeSpan.FromMinutes(TokenLifetimeMinutes);

    public TimeSpan RenewalMargin => TimeSpan.FromMinutes(RenewalMarginMinutes);
}

public sealed class PublicFilesOptions
{
    public const string SectionName = "Nasha:PublicFiles";

    // The key is the blob container name and the allowlist: nothing else is
    // ever signed.
    public Dictionary<string, PublicContainerOptions> Containers { get; set; } =
        new(StringComparer.Ordinal)
        {
            [PublicFilesRoutes.BasemapContainer] = new(),
            [PublicFilesRoutes.SiteContainer] = new(),
        };

    // How long a folder's list of files is trusted.
    public int ListingCacheMinutes { get; set; } = 5;

    // Local only: the folder behind /site-files (relative: under the repository
    // root).
    public string SiteFilesDirectory { get; set; } =
        NashaDataFolder.SiteFilesRelative;

    public TimeSpan ListingCacheLifetime =>
        TimeSpan.FromMinutes(ListingCacheMinutes);

    public string ResolvedSiteFilesDirectory =>
        NashaDataFolder.Resolve(SiteFilesDirectory);
}

public sealed partial class PublicFilesOptionsValidator
    : IValidateOptions<PublicFilesOptions>
{
    public ValidateOptionsResult Validate(
        string? name,
        PublicFilesOptions options
    )
    {
        ArgumentNullException.ThrowIfNull(options);

        if (options.Containers is null || options.Containers.Count == 0)
        {
            return ValidateOptionsResult.Fail(
                $"{PublicFilesOptions.SectionName}:Containers must name at least one container."
            );
        }

        if (options.ListingCacheMinutes is < 1 or > 60)
        {
            return ValidateOptionsResult.Fail(
                $"{PublicFilesOptions.SectionName}:ListingCacheMinutes must be 1 to 60."
            );
        }

        if (string.IsNullOrWhiteSpace(options.SiteFilesDirectory))
        {
            return ValidateOptionsResult.Fail(
                $"{PublicFilesOptions.SectionName}:SiteFilesDirectory must not be empty."
            );
        }

        foreach (
            (
                string container,
                PublicContainerOptions? entry
            ) in options.Containers.OrderBy(
                pair => pair.Key,
                StringComparer.Ordinal
            )
        )
        {
            string path =
                $"{PublicFilesOptions.SectionName}:Containers:{container}";
            if (!ContainerPattern().IsMatch(container))
            {
                return ValidateOptionsResult.Fail(
                    $"{path} must be a 3 to 63 character blob container name (lower case letters, digits, hyphens)."
                );
            }

            if (entry is null)
            {
                return ValidateOptionsResult.Fail(
                    $"{path} must have settings."
                );
            }

            if (entry.TokenLifetimeMinutes is < 5 or > 24 * 60)
            {
                return ValidateOptionsResult.Fail(
                    $"{path}:TokenLifetimeMinutes must be 5 to 1440."
                );
            }

            if (
                entry.RenewalMarginMinutes < 1
                || entry.RenewalMarginMinutes >= entry.TokenLifetimeMinutes
            )
            {
                return ValidateOptionsResult.Fail(
                    $"{path}:RenewalMarginMinutes must be at least 1 and less than TokenLifetimeMinutes."
                );
            }

            if (entry.RateLimitPerMinute < 1)
            {
                return ValidateOptionsResult.Fail(
                    $"{path}:RateLimitPerMinute must be at least 1."
                );
            }
        }

        return ValidateOptionsResult.Success;
    }

    [GeneratedRegex(
        "^[a-z0-9](?:[a-z0-9]|-(?=[a-z0-9])){2,62}$",
        RegexOptions.CultureInvariant
    )]
    private static partial Regex ContainerPattern();
}
