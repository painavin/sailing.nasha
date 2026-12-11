/*
 * Module Name
 *
 *      ProcessOptions.cs
 *
 * Abstract
 *
 *      How the processing of new positions behaves (the delay, the run lease, the time budget), bound from
 *      Nasha:Tracking:Process and validated at startup. docs/guides/passage-log.md owns the values.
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
    public const string SectionName = NashaOptions.SectionName + ":Tracking:Process";

    public const int DefaultDelayMinutes = 5;

    public const int MinDelayMinutes = 1;

    public const int MaxDelayMinutes = 60;

    public const int DefaultRunLeaseMinutes = 5;

    public const int MinRunLeaseMinutes = 1;

    public const int MaxRunLeaseMinutes = 60;

    // The Functions timeout is 60 s (host.json), so the budget stays under it.
    public const int DefaultRunBudgetSeconds = 45;

    public const int MinRunBudgetSeconds = 10;

    public const int MaxRunBudgetSeconds = 55;

    public int DelayMinutes { get; set; } = DefaultDelayMinutes;

    public int RunLeaseMinutes { get; set; } = DefaultRunLeaseMinutes;

    public int RunBudgetSeconds { get; set; } = DefaultRunBudgetSeconds;

    public TimeSpan Delay => TimeSpan.FromMinutes(DelayMinutes);

    public TimeSpan RunLease => TimeSpan.FromMinutes(RunLeaseMinutes);

    public TimeSpan RunBudget => TimeSpan.FromSeconds(RunBudgetSeconds);
}

public sealed class ProcessOptionsValidator : IValidateOptions<ProcessOptions>
{
    public ValidateOptionsResult Validate(string? name, ProcessOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        string? failed = Check(options.DelayMinutes, nameof(ProcessOptions.DelayMinutes), ProcessOptions.MinDelayMinutes, ProcessOptions.MaxDelayMinutes, "minutes")
            ?? Check(options.RunLeaseMinutes, nameof(ProcessOptions.RunLeaseMinutes), ProcessOptions.MinRunLeaseMinutes, ProcessOptions.MaxRunLeaseMinutes, "minutes")
            ?? Check(options.RunBudgetSeconds, nameof(ProcessOptions.RunBudgetSeconds), ProcessOptions.MinRunBudgetSeconds, ProcessOptions.MaxRunBudgetSeconds, "seconds");
        return failed is null ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failed);
    }

    private static string? Check(int value, string field, int min, int max, string unit) =>
        value >= min && value <= max
            ? null
            : string.Create(CultureInfo.InvariantCulture, $"{ProcessOptions.SectionName}:{field} must be from {min} to {max} {unit}.");
}
