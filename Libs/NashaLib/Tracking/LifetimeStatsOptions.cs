/*
 * Module Name
 *
 *      LifetimeStatsOptions.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-serving.md section 6
 *      docs/architecture/common/time-and-dates.md section 1
 *
 * Abstract
 *
 *      Where "lifetime" starts: the first real Nasha data. Bound from
 *      Nasha:Stats and validated at startup. The value is owned by
 *      docs/guides/settings-reference.md.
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

public sealed class LifetimeStatsOptions
{
    public const string SectionName = NashaOptions.SectionName + ":Stats";

    public static readonly DateTimeOffset DefaultSince = new(
        2025,
        1,
        1,
        0,
        0,
        0,
        TimeSpan.Zero
    );

    public DateTimeOffset Since { get; set; } = DefaultSince;
}

public sealed class LifetimeStatsOptionsValidator
    : IValidateOptions<LifetimeStatsOptions>
{
    public ValidateOptionsResult Validate(
        string? name,
        LifetimeStatsOptions options
    )
    {
        ArgumentNullException.ThrowIfNull(options);

        // Offset zero: stored and sent in UTC, and a local offset would hide a
        // wrong start.
        return
            options.Since.Offset != TimeSpan.Zero
            || options.Since < GpsFix.Earliest
            ? ValidateOptionsResult.Fail(
                $"{LifetimeStatsOptions.SectionName}:Since must be a UTC time (ending in Z) from 1970 on."
            )
            : ValidateOptionsResult.Success;
    }
}
