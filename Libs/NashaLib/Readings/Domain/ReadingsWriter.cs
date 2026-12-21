/*
 * Module Name
 *
 *      ReadingsWriter.cs
 *
 * Reference
 *
 *      docs/architecture/readings/readings.md section 6
 *
 * Abstract
 *
 *      The one set of rules every reading goes through, as a plain state
 *      machine: (series, input, now) gives what to write, and does no I/O.
 *      Manual, polled and pushed readings differ only in the input's source.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using Microsoft.Extensions.Options;
using NashaLib.Common;

namespace NashaLib.Readings;

public sealed record ReadingInput(
    double Value,
    DateTimeOffset At,
    ReadingSource Source,
    string? Key = null
)
{
    public bool AcceptLower { get; init; }

    // A gauge's one-minute summary; absent, both are the value.
    public double? Min { get; init; }

    public double? Max { get; init; }
}

// WriteHistory says whether the reading becomes a history document, MoveLatest
// whether the series' latest takes it, LowerThanLatest flags a reading below
// the latest for the audit entry.
public sealed record WriteDecision(
    Reading Reading,
    bool WriteHistory,
    bool MoveLatest,
    bool LowerThanLatest
)
{
    public bool IsNoOp => !WriteHistory && !MoveLatest;
}

public sealed class ReadingsWriter(
    TimeProvider clock,
    IOptionsMonitor<ReadingsOptions> options
)
{
    // The field the site reads to offer "Save anyway".
    public const string AcceptLowerField = "acceptLower";

    public DateTimeOffset Now => clock.GetUtcNow();

    // A reading at most five minutes ahead is accepted; whole seconds are
    // kept, so the id and the stored time agree.
    public Result<ReadingInput> Check(ReadingSeries series, ReadingInput input)
    {
        ArgumentNullException.ThrowIfNull(series);
        ArgumentNullException.ThrowIfNull(input);

        if (input.At > Now + ReadingLimits.MaxFuture)
        {
            return Error.Validation(
                "at",
                "The time can be at most 5 minutes ahead."
            );
        }

        Result<double> value = CheckValue(series.Kind, input.Value);
        if (value.IsFailure)
        {
            return value.Error;
        }

        if (series.Kind != SeriesKind.Gauge)
        {
            return input with
            {
                Value = value.Value,
                At = WholeSeconds(input.At),
            };
        }

        Result<double> min = CheckValue(series.Kind, input.Min ?? input.Value);
        Result<double> max = CheckValue(series.Kind, input.Max ?? input.Value);
        if (min.IsFailure || max.IsFailure)
        {
            return Error.Validation(
                "value",
                "The minimum and maximum must be numbers within range."
            );
        }

        return min.Value > value.Value || value.Value > max.Value
            ? Error.Validation(
                "value",
                "The minimum must not be above the average, nor the maximum below it."
            )
            : input with
            {
                Value = value.Value,
                Min = min.Value,
                Max = max.Value,
                At = WholeMinutes(input.At),
            };
    }

    public static Result<double> CheckValue(SeriesKind kind, double value)
    {
        double limit =
            kind == SeriesKind.Event
                ? ReadingLimits.MaxEventLengthSeconds
                : ReadingLimits.MaxValue;
        bool negativeAllowed = kind == SeriesKind.Gauge;
        double rounded = double.IsFinite(value)
            ? Math.Round(
                value,
                ReadingLimits.Decimals,
                MidpointRounding.AwayFromZero
            )
            : value;
        bool inRange =
            double.IsFinite(rounded)
            && (negativeAllowed ? Math.Abs(rounded) < limit : rounded >= 0)
            && (kind == SeriesKind.Event ? rounded <= limit : rounded < limit);
        return inRange
            ? rounded
            : Error.Validation(
                "value",
                kind switch
                {
                    SeriesKind.Event =>
                        "The length must be from 0 to 86,400 seconds.",
                    SeriesKind.Gauge =>
                        "The reading must be between -100,000,000 and 100,000,000.",
                    _ => "The reading must be 0 or more and below 100,000,000.",
                }
            );
    }

    public static Result<double> CheckValue(double value) =>
        CheckValue(SeriesKind.Counter, value);

    public Result<WriteDecision> Decide(
        ReadingSeries series,
        ReadingInput input
    )
    {
        Result<ReadingInput> checkedInput = Check(series, input);
        if (checkedInput.IsFailure)
        {
            return checkedInput.Error;
        }

        ReadingInput reading = checkedInput.Value;
        LatestReading? latest = series.Latest;
        bool newer = latest is null || reading.At > latest.At;
        if (series.Kind == SeriesKind.Gauge)
        {
            return DecideGauge(series, reading, newer);
        }

        if (series.Kind == SeriesKind.Event)
        {
            // Start and length: every run is kept, once by its start.
            return new WriteDecision(
                new Reading(
                    series.VesselId,
                    series.Id,
                    reading.Value,
                    reading.At,
                    reading.Source,
                    reading.Key
                ),
                true,
                newer,
                false
            );
        }

        if (
            reading.Source == ReadingSource.Manual
            && latest is not null
            && reading.At == latest.At
            && reading.Value != latest.Value
        )
        {
            // Busy is the 409 the API already uses for "that already exists".
            return Error.Busy(
                "A reading at that time already exists, use the edit icon."
            );
        }

        bool lower = latest is not null && reading.Value < latest.Value;
        Reading history = new(
            series.VesselId,
            series.Id,
            reading.Value,
            reading.At,
            reading.Source,
            reading.Key
        );

        if (reading.Source == ReadingSource.Manual)
        {
            // A backfill older than the latest is naturally lower, so only a
            // reading that would be the latest is held to the rule.
            bool wouldBeLatest = newer || reading.At == latest?.At;
            if (lower && wouldBeLatest && !reading.AcceptLower)
            {
                return LowerRefused();
            }

            return new WriteDecision(history, true, newer, lower && newer);
        }

        return DecideFeed(series, reading, history, newer, lower);
    }

    // One point a minute: a repeat in the minute the latest already holds
    // writes nothing, an older point is kept without moving the latest, and
    // the latest moves at most as often as the interval says.
    private WriteDecision DecideGauge(
        ReadingSeries series,
        ReadingInput reading,
        bool newer
    )
    {
        Reading point = new(
            series.VesselId,
            series.Id,
            reading.Value,
            reading.At,
            reading.Source,
            reading.Key
        )
        {
            IsPoint = true,
            Min = reading.Min,
            Max = reading.Max,
        };
        LatestReading? latest = series.Latest;
        if (reading.Source == ReadingSource.Manual)
        {
            // A manual point replaces its minute, so in the latest's minute
            // it is the latest too: the point and `latest` agree.
            bool inLatestMinute = latest is not null && reading.At == latest.At;
            return new WriteDecision(
                point,
                true,
                newer || inLatestMinute,
                false
            );
        }

        if (latest is not null && reading.At == latest.At)
        {
            return new WriteDecision(point, false, false, false);
        }

        bool due =
            latest is null
            || reading.At - latest.At >= options.CurrentValue.LatestInterval;
        return new WriteDecision(point, true, newer && due, false);
    }

    // The boat is the sensor, so a lower value is stored and flagged, never
    // refused; the feed is thinned.
    private WriteDecision DecideFeed(
        ReadingSeries series,
        ReadingInput reading,
        Reading history,
        bool newer,
        bool lower
    )
    {
        ReadingsOptions settings = options.CurrentValue;
        HistoryMark? mark = series.LastHistory;
        if (!newer)
        {
            // Out of order or a repeat: history only when far from the last
            // one written; the latest never moves backwards.
            bool far =
                mark is null
                || (reading.At - mark.At).Duration()
                    >= settings.HistoryInterval;
            return new WriteDecision(history, far, false, false);
        }

        bool jump =
            mark is { Step: > 0 } && reading.Value - mark.Value > 2 * mark.Step;
        bool historyDue =
            mark is null
            || reading.At - mark.At >= settings.HistoryInterval
            || jump
            || lower;
        bool latestDue =
            series.Latest is null
            || reading.At - series.Latest.At >= settings.LatestInterval;
        return new WriteDecision(
            history,
            historyDue,
            historyDue || latestDue,
            lower
        );
    }

    // The series after the decision was written.
    public static ReadingSeries Apply(
        ReadingSeries series,
        WriteDecision decision
    )
    {
        ArgumentNullException.ThrowIfNull(series);
        ArgumentNullException.ThrowIfNull(decision);

        ReadingSeries next = series;
        Reading reading = decision.Reading;
        if (decision.MoveLatest)
        {
            next = next with
            {
                Latest = new LatestReading(
                    reading.Value,
                    reading.At,
                    reading.Source,
                    reading.Key
                ),
            };
        }

        if (
            decision.WriteHistory
            && series.Kind == SeriesKind.Counter
            && reading.Source == ReadingSource.Push
            && (
                series.LastHistory is null || reading.At > series.LastHistory.At
            )
        )
        {
            double step =
                series.LastHistory is { } before && reading.Value > before.Value
                    ? reading.Value - before.Value
                    : series.LastHistory?.Step ?? 0;
            next = next with
            {
                LastHistory = new HistoryMark(reading.At, reading.Value, step),
            };
        }

        return next;
    }

    // Replaces the value of the latest reading, keeping its time and source.
    // An Editor corrects a manual reading only; the Owner corrects any.
    public static Result<ReadingSeries> Correct(
        ReadingSeries series,
        double value,
        bool isOwner
    )
    {
        ArgumentNullException.ThrowIfNull(series);

        if (series.Latest is not { } latest)
        {
            return Error.NotFound("There is no reading to correct.");
        }

        if (!isOwner && latest.Source != ReadingSource.Manual)
        {
            return Error.Forbidden(
                "Only the Owner can correct a reading from the boat."
            );
        }

        Result<double> checkedValue = CheckValue(series.Kind, value);
        return checkedValue.IsFailure
            ? checkedValue.Error
            : series with
            {
                Latest = latest with { Value = checkedValue.Value },
            };
    }

    public static DateTimeOffset WholeMinutes(DateTimeOffset at) =>
        DateTimeOffset.FromUnixTimeSeconds(at.ToUnixTimeSeconds() / 60 * 60);

    public static DateTimeOffset WholeSeconds(DateTimeOffset at) =>
        DateTimeOffset.FromUnixTimeSeconds(at.ToUnixTimeSeconds());

    private static Error LowerRefused() =>
        Error.Validation(
            AcceptLowerField,
            "The reading is lower than the latest. Send acceptLower to keep it."
        );
}
