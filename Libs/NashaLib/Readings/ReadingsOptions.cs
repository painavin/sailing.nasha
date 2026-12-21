/*
 * Module Name
 *
 *      ReadingsOptions.cs
 *
 * Reference
 *
 *      docs/architecture/readings/readings.md section 8
 *
 * Abstract
 *
 *      Settings for readings: how long a reading is kept and how often the
 *      boat's feed moves the latest value and writes history. Bound from
 *      Nasha:Readings and validated at startup.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Extensions.Options;
using NashaLib.Common;
using NashaLib.Settings;

namespace NashaLib.Readings;

public sealed class ReadingsOptions
{
    public const string SectionName = NashaOptions.SectionName + ":Readings";

    public const int DefaultRetainDays = 90;

    public const int MinRetainDays = 1;

    public const int MaxRetainDays = 365;

    public const int DefaultLatestIntervalSeconds = 60;

    public const int MinLatestIntervalSeconds = 1;

    public const int MaxLatestIntervalSeconds = 3600;

    public const int DefaultHistoryIntervalMinutes = 60;

    public const int MinHistoryIntervalMinutes = 1;

    public const int MaxHistoryIntervalMinutes = 1440;

    public int RetainDays { get; set; } = DefaultRetainDays;

    // The boat's feed moves a series' latest at most this often.
    public int LatestIntervalSeconds { get; set; } =
        DefaultLatestIntervalSeconds;

    // The boat's feed writes a history document at most this often.
    public int HistoryIntervalMinutes { get; set; } =
        DefaultHistoryIntervalMinutes;

    public int RetainSeconds => checked(RetainDays * 24 * 3600);

    public TimeSpan LatestInterval =>
        TimeSpan.FromSeconds(LatestIntervalSeconds);

    public TimeSpan HistoryInterval =>
        TimeSpan.FromMinutes(HistoryIntervalMinutes);
}

public sealed class ReadingsOptionsValidator : IValidateOptions<ReadingsOptions>
{
    public ValidateOptionsResult Validate(string? name, ReadingsOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        List<string> failures = [];
        Check(
            failures,
            options.RetainDays,
            nameof(ReadingsOptions.RetainDays),
            ReadingsOptions.MinRetainDays,
            ReadingsOptions.MaxRetainDays
        );
        Check(
            failures,
            options.LatestIntervalSeconds,
            nameof(ReadingsOptions.LatestIntervalSeconds),
            ReadingsOptions.MinLatestIntervalSeconds,
            ReadingsOptions.MaxLatestIntervalSeconds
        );
        Check(
            failures,
            options.HistoryIntervalMinutes,
            nameof(ReadingsOptions.HistoryIntervalMinutes),
            ReadingsOptions.MinHistoryIntervalMinutes,
            ReadingsOptions.MaxHistoryIntervalMinutes
        );
        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }

    private static void Check(
        List<string> failures,
        int value,
        string field,
        int min,
        int max
    )
    {
        if (value < min || value > max)
        {
            failures.Add(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{ReadingsOptions.SectionName}:{field} must be from {min} to {max}."
                )
            );
        }
    }
}

public static class ReadingLimits
{
    [FixedLimit(
        FixedLimitArea.Logbook,
        "Most readings series one vessel may have",
        "series"
    )]
    public const int MaxSeries = 50;

    [FixedLimit(
        FixedLimitArea.Logbook,
        "Longest name of a readings series",
        "characters"
    )]
    public const int MaxNameLength = 60;

    [FixedLimit(
        FixedLimitArea.Logbook,
        "Longest unit of a readings series",
        "characters"
    )]
    public const int MaxUnitLength = 10;

    [FixedLimit(
        FixedLimitArea.Logbook,
        "Longest Signal K path of a series' feed",
        "characters"
    )]
    public const int MaxPathLength = 200;

    // A counter value is below this (exclusive).
    [FixedLimit(
        FixedLimitArea.Logbook,
        "A counter reading must be below this value"
    )]
    public const double MaxValue = 100_000_000;

    public const int Decimals = 2;

    [FixedLimit(
        FixedLimitArea.Logbook,
        "Longest run of an event series",
        "seconds"
    )]
    public const int MaxEventLengthSeconds = 24 * 3600;

    [FixedLimit(
        FixedLimitArea.Logbook,
        "Most one-minute points one gauge hour document holds",
        "points"
    )]
    public const int MaxPointsPerHour = 60;

    [FixedLimit(
        FixedLimitArea.Time,
        "How far ahead of the server clock a reading's time may be",
        "minutes"
    )]
    public const int MaxFutureMinutes = 5;

    public static readonly TimeSpan MaxFuture = TimeSpan.FromMinutes(
        MaxFutureMinutes
    );

    [FixedLimit(
        FixedLimitArea.Requests,
        "Most readings one history answer carries, newest first",
        "readings"
    )]
    public const int MaxHistoryItems = 500;

    [FixedLimit(
        FixedLimitArea.Logbook,
        "Most Signal K paths kept in the seen-paths list",
        "paths"
    )]
    public const int MaxSeenPaths = 200;
}
