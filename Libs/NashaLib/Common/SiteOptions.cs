/*
 * Module Name
 *
 *      SiteOptions.cs
 *
 * Reference
 *
 *      docs/architecture/settings/settings.md
 *
 * Abstract
 *
 *      Limits that apply to the whole site. Bound from Nasha:Site and validated
 *      at startup; the owner's stored value replaces the configured one.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using Microsoft.Extensions.Options;

namespace NashaLib.Common;

public sealed class SiteOptions
{
    public const string SectionName = NashaOptions.SectionName + ":Site";

    // Today's limit on each anonymous public route, per caller address and per
    // instance.
    public const int DefaultPublicRateLimitPerMinute = 60;

    public const int MinPublicRateLimitPerMinute = 10;

    public const int MaxPublicRateLimitPerMinute = 1000;

    public int PublicRateLimitPerMinute { get; set; } =
        DefaultPublicRateLimitPerMinute;

    // The site's public address: the Pushover return links are built from it,
    // and Pushover needs them to start with the subscription's own base
    // address.
    public const string DefaultPublicUrl = "https://www.sailingnasha.com/";

    public Uri PublicUrl { get; set; } = new(DefaultPublicUrl);
}

public sealed class SiteOptionsValidator : IValidateOptions<SiteOptions>
{
    public ValidateOptionsResult Validate(string? name, SiteOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (
            options.PublicUrl is not { IsAbsoluteUri: true } publicUrl
            || publicUrl.Scheme != Uri.UriSchemeHttps
            || publicUrl.AbsolutePath != "/"
            || publicUrl.Query.Length > 0
            || publicUrl.Fragment.Length > 0
        )
        {
            return ValidateOptionsResult.Fail(
                $"{SiteOptions.SectionName}:PublicUrl must be an https address with no path, like {SiteOptions.DefaultPublicUrl}"
            );
        }

        return
            options.PublicRateLimitPerMinute
                is < SiteOptions.MinPublicRateLimitPerMinute
                    or > SiteOptions.MaxPublicRateLimitPerMinute
            ? ValidateOptionsResult.Fail(
                $"{SiteOptions.SectionName}:PublicRateLimitPerMinute must be from {SiteOptions.MinPublicRateLimitPerMinute} to {SiteOptions.MaxPublicRateLimitPerMinute}."
            )
            : ValidateOptionsResult.Success;
    }
}
