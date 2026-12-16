/*
 * Module Name
 *
 *      BasemapTokenOptions.cs
 *
 * Reference
 *
 *      docs/architecture/mapping/basemap-and-places.md
 *
 * Abstract
 *
 *      The token half of "Nasha:Basemap": which container, how long a token lives, and its startup validation.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Text.RegularExpressions;

using Microsoft.Extensions.Options;


namespace NashaApi.Apis;

public sealed class BasemapTokenOptions
{
    public const string SectionName = "Nasha:Basemap";

    public string ContainerName { get; set; } = "basemap";

    public int TokenLifetimeMinutes { get; set; } = 60;

    // A cached token is reused until less than this remains, so every caller gets at least this long.
    public int RenewalMarginMinutes { get; set; } = 15;

    // Per client address and per instance: best effort only.
    public int RateLimitPerMinute { get; set; } = 60;

    public TimeSpan TokenLifetime => TimeSpan.FromMinutes(TokenLifetimeMinutes);

    public TimeSpan RenewalMargin => TimeSpan.FromMinutes(RenewalMarginMinutes);
}

public sealed partial class BasemapTokenOptionsValidator : IValidateOptions<BasemapTokenOptions>
{
    public ValidateOptionsResult Validate(string? name, BasemapTokenOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (!ContainerPattern().IsMatch(options.ContainerName ?? string.Empty))
        {
            return ValidateOptionsResult.Fail($"{BasemapTokenOptions.SectionName}:ContainerName must be a 3 to 63 character blob container name (lower case letters, digits, hyphens).");
        }

        if (options.TokenLifetimeMinutes is < 5 or > 24 * 60)
        {
            return ValidateOptionsResult.Fail($"{BasemapTokenOptions.SectionName}:TokenLifetimeMinutes must be 5 to 1440.");
        }

        if (options.RenewalMarginMinutes < 1 || options.RenewalMarginMinutes >= options.TokenLifetimeMinutes)
        {
            return ValidateOptionsResult.Fail($"{BasemapTokenOptions.SectionName}:RenewalMarginMinutes must be at least 1 and less than TokenLifetimeMinutes.");
        }

        return options.RateLimitPerMinute < 1
            ? ValidateOptionsResult.Fail($"{BasemapTokenOptions.SectionName}:RateLimitPerMinute must be at least 1.")
            : ValidateOptionsResult.Success;
    }

    [GeneratedRegex("^[a-z0-9](?:[a-z0-9]|-(?=[a-z0-9])){2,62}$", RegexOptions.CultureInvariant)]
    private static partial Regex ContainerPattern();
}
