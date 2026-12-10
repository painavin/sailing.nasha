/*
 * Module Name
 *
 *      PublicTrackingOptions.cs
 *
 * Abstract
 *
 *      The public delay (S3): public figures count only fixes older than now minus this. Bound from Nasha:Public and
 *      validated at startup. The value and its meaning are owned by docs/guides/lifetime-stats.md.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;

using Microsoft.Extensions.Options;

using NashaLib.Common;


namespace NashaLib.Tracking;

public sealed class PublicTrackingOptions
{
    public const string SectionName = NashaOptions.SectionName + ":Public";

    public const int DefaultDelayHours = 24;

    public const int MaxDelayHours = 24 * 30;

    public int DelayHours { get; set; } = DefaultDelayHours;

    public TimeSpan Delay => TimeSpan.FromHours(DelayHours);
}

public sealed class PublicTrackingOptionsValidator : IValidateOptions<PublicTrackingOptions>
{
    public ValidateOptionsResult Validate(string? name, PublicTrackingOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return options.DelayHours is < 0 or > PublicTrackingOptions.MaxDelayHours
            ? ValidateOptionsResult.Fail($"{PublicTrackingOptions.SectionName}:DelayHours must be from 0 to {PublicTrackingOptions.MaxDelayHours} hours.")
            : ValidateOptionsResult.Success;
    }
}
