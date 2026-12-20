/*
 * Module Name
 *
 *      ProcessOptions.cs
 *
 * Abstract
 *
 *      How the processing of new positions behaves (the delay and the run
 *      lease), bound from Nasha:Tracking:Process and validated at
 *      startup. docs/guides/settings-reference.md owns the values.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Globalization;
using Microsoft.Extensions.Options;
using NashaLib.Common;
using NashaLib.Settings;

namespace NashaLib.Tracking;

public sealed class ProcessOptions
{
    public const string SectionName =
        NashaOptions.SectionName + ":Tracking:Process";

    public const int DefaultDelayMinutes = 5;

    public const int MinDelayMinutes = 1;

    public const int MaxDelayMinutes = 60;

    // The run lock's lease: renewed by its holder after every successful
    // operation, so a hung or dead holder is passed over after this long.
    [FixedLimit(
        FixedLimitArea.Processing,
        "How long the run lock lasts without a renewal",
        "seconds"
    )]
    public const int LeaseSeconds = 60;

    public static readonly TimeSpan Lease = TimeSpan.FromSeconds(LeaseSeconds);

    public int DelayMinutes { get; set; } = DefaultDelayMinutes;

    public TimeSpan Delay => TimeSpan.FromMinutes(DelayMinutes);
}

public sealed class ProcessOptionsValidator : IValidateOptions<ProcessOptions>
{
    public ValidateOptionsResult Validate(string? name, ProcessOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        string? failed = Check(
            options.DelayMinutes,
            nameof(ProcessOptions.DelayMinutes),
            ProcessOptions.MinDelayMinutes,
            ProcessOptions.MaxDelayMinutes,
            "minutes"
        );
        return failed is null
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failed);
    }

    private static string? Check(
        int value,
        string field,
        int min,
        int max,
        string unit
    ) =>
        value >= min && value <= max
            ? null
            : string.Create(
                CultureInfo.InvariantCulture,
                $"{ProcessOptions.SectionName}:{field} must be from {min} to {max} {unit}."
            );
}
