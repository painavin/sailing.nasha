/*
 * Module Name
 *
 *      ProcessOptions.cs
 *
 * Abstract
 *
 *      How the processing of new positions behaves (the delay, the run lease,
 *      the time budget), bound from Nasha:Tracking:Process and validated at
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

namespace NashaLib.Tracking;

public sealed class ProcessOptions
{
    public const string SectionName =
        NashaOptions.SectionName + ":Tracking:Process";

    public const int DefaultDelayMinutes = 5;

    public const int MinDelayMinutes = 1;

    public const int MaxDelayMinutes = 60;

    public const int DefaultRunLeaseMinutes = 12;

    public const int MinRunLeaseMinutes = 1;

    public const int MaxRunLeaseMinutes = 60;

    // The Functions timeout is 10 minutes (host.json), so the budget plus the
    // stop margin stays under it.
    public const int DefaultRunBudgetSeconds = 240;

    public const int MinRunBudgetSeconds = 15;

    public const int MaxRunBudgetSeconds = 540;

    // The processing loop stops this long before the budget, so the segments
    // finished so far are written and the rest is queued.
    public const int DefaultQueueStopMarginSeconds = 10;

    public const int MinQueueStopMarginSeconds = 1;

    public const int MaxQueueStopMarginSeconds = 30;

    public int DelayMinutes { get; set; } = DefaultDelayMinutes;

    public int RunLeaseMinutes { get; set; } = DefaultRunLeaseMinutes;

    public int RunBudgetSeconds { get; set; } = DefaultRunBudgetSeconds;

    public int QueueStopMarginSeconds { get; set; } =
        DefaultQueueStopMarginSeconds;

    public TimeSpan QueueStopMargin =>
        TimeSpan.FromSeconds(QueueStopMarginSeconds);

    public TimeSpan Delay => TimeSpan.FromMinutes(DelayMinutes);

    public TimeSpan RunLease => TimeSpan.FromMinutes(RunLeaseMinutes);

    public TimeSpan RunBudget => TimeSpan.FromSeconds(RunBudgetSeconds);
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
        )
            ?? Check(
                options.RunLeaseMinutes,
                nameof(ProcessOptions.RunLeaseMinutes),
                ProcessOptions.MinRunLeaseMinutes,
                ProcessOptions.MaxRunLeaseMinutes,
                "minutes"
            )
            ?? Check(
                options.RunBudgetSeconds,
                nameof(ProcessOptions.RunBudgetSeconds),
                ProcessOptions.MinRunBudgetSeconds,
                ProcessOptions.MaxRunBudgetSeconds,
                "seconds"
            )
            ?? Check(
                options.QueueStopMarginSeconds,
                nameof(ProcessOptions.QueueStopMarginSeconds),
                ProcessOptions.MinQueueStopMarginSeconds,
                ProcessOptions.MaxQueueStopMarginSeconds,
                "seconds"
            )
            ?? (
                options.QueueStopMarginSeconds < options.RunBudgetSeconds
                    ? null
                    : $"{ProcessOptions.SectionName}:QueueStopMarginSeconds must be less than the run budget."
            )
            ?? (
                options.RunLeaseMinutes * 60
                > options.RunBudgetSeconds + options.QueueStopMarginSeconds
                    ? null
                    : $"{ProcessOptions.SectionName}:RunLeaseMinutes must be longer than the run budget plus the stop margin, or another run could take the lock while this one is still working."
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
