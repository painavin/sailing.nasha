/*
 * Module Name
 *
 *      SiteOptions.cs
 *
 * Abstract
 *
 *      Limits that apply to the whole site. Bound from Nasha:Site and validated at startup; the owner's stored value
 *      replaces the configured one (docs/guides/admin-settings.md).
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

    // Today's limit on each anonymous public route, per caller address and per instance.
    public const int DefaultPublicRateLimitPerMinute = 60;

    public const int MinPublicRateLimitPerMinute = 10;

    public const int MaxPublicRateLimitPerMinute = 1000;

    public int PublicRateLimitPerMinute { get; set; } = DefaultPublicRateLimitPerMinute;
}

public sealed class SiteOptionsValidator : IValidateOptions<SiteOptions>
{
    public ValidateOptionsResult Validate(string? name, SiteOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return options.PublicRateLimitPerMinute is < SiteOptions.MinPublicRateLimitPerMinute or > SiteOptions.MaxPublicRateLimitPerMinute
            ? ValidateOptionsResult.Fail($"{SiteOptions.SectionName}:PublicRateLimitPerMinute must be from {SiteOptions.MinPublicRateLimitPerMinute} to {SiteOptions.MaxPublicRateLimitPerMinute}.")
            : ValidateOptionsResult.Success;
    }
}
