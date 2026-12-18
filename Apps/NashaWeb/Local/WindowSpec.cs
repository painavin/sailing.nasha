/*
 * Module Name
 *
 *      WindowSpec.cs
 *
 * Abstract
 *
 *      Local development only: what an analyzer request asks for (a window of
 *      GPS fixes, by time range or by a stored segment's span) and the
 *      threshold overrides, parsed from the query string. Overrides are applied
 *      to a copy and never saved.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.AspNetCore.Http;
using NashaLib.Common;
using NashaLib.Tracking;

namespace NashaWeb.Local;

public sealed record ThresholdOverrides
{
    public static readonly ThresholdOverrides None = new();

    public double? MovingSpeedKn { get; init; }

    public int? MovingMinutes { get; init; }

    public double? StayDiameterM { get; init; }

    public int? StayMinMinutes { get; init; }

    public double? GapHours { get; init; }

    public int? MinLegGpsFixes { get; init; }

    public string Key =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"{MovingSpeedKn}/{MovingMinutes}/{StayDiameterM}/{StayMinMinutes}/{GapHours}/{MinLegGpsFixes}"
        );

    // A copy of the options with the overrides on it; the settings themselves
    // are never touched. Out of range is a validation error.
    public Result<SegmentOptions> ApplyTo(SegmentOptions settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        SegmentOptions copy = new()
        {
            StayDiameterM = StayDiameterM ?? settings.StayDiameterM,
            StayMinMinutes = StayMinMinutes ?? settings.StayMinMinutes,
            MovingSpeedKn = MovingSpeedKn ?? settings.MovingSpeedKn,
            MovingMinutes = MovingMinutes ?? settings.MovingMinutes,
            GapHours = GapHours ?? settings.GapHours,
            MaxPlausibleSpeedKn = settings.MaxPlausibleSpeedKn,
            MinLegGpsFixes = MinLegGpsFixes ?? settings.MinLegGpsFixes,
            ApiMaxRangeDays = settings.ApiMaxRangeDays,
            ApiMaxSegments = settings.ApiMaxSegments,
        };
        Microsoft.Extensions.Options.ValidateOptionsResult checkedCopy =
            new SegmentOptionsValidator().Validate(null, copy);
        return checkedCopy.Failed
            ? Error.Validation(
                checkedCopy.FailureMessage ?? "The thresholds are out of range."
            )
            : copy;
    }

    public IReadOnlyList<string> Names()
    {
        List<string> names = [];
        AddIf(names, "movingSpeedKn", MovingSpeedKn is not null);
        AddIf(names, "movingMinutes", MovingMinutes is not null);
        AddIf(names, "stayDiameterM", StayDiameterM is not null);
        AddIf(names, "stayMinMinutes", StayMinMinutes is not null);
        AddIf(names, "gapHours", GapHours is not null);
        AddIf(names, "minLegGpsFixes", MinLegGpsFixes is not null);
        return names;
    }

    private static void AddIf(List<string> names, string name, bool present)
    {
        if (present)
        {
            names.Add(name);
        }
    }
}

// Either From and To (inclusive start, exclusive end) or a stored segment with
// Context neighbours each side.
public sealed record WindowSpec(string VesselId)
{
    public DateTimeOffset? From { get; init; }

    public DateTimeOffset? To { get; init; }

    public string? SegmentId { get; init; }

    public int Context { get; init; } = 1;

    public ThresholdOverrides Overrides { get; init; } =
        ThresholdOverrides.None;

    public string WindowKey =>
        $"{VesselId}|{From?.ToUnixTimeMilliseconds()}|{To?.ToUnixTimeMilliseconds()}|{SegmentId}|{Context}";

    public string RunKey => $"{WindowKey}|{Overrides.Key}";

    public const int MaxContext = 5;

    public static Result<WindowSpec> Parse(
        IQueryCollection query,
        bool windowRequired = true
    )
    {
        ArgumentNullException.ThrowIfNull(query);

        string vessel = query["vessel"].ToString() is { Length: > 0 } given
            ? given
            : Vessels.Nasha;
        if (!Vessels.IsKnown(vessel))
        {
            return Error.NotFound("There is no such vessel.");
        }

        Dictionary<string, string[]> problems = new(StringComparer.Ordinal);
        DateTimeOffset? from = Instant(query, "from", problems);
        DateTimeOffset? to = Instant(query, "to", problems);
        int context = Whole(query, "context", problems) ?? 1;
        if (context is < 0 or > MaxContext)
        {
            problems["context"] = [$"context must be from 0 to {MaxContext}."];
        }

        ThresholdOverrides overrides = new()
        {
            MovingSpeedKn = Decimal(query, "movingSpeedKn", problems),
            MovingMinutes = Whole(query, "movingMinutes", problems),
            StayDiameterM = Decimal(query, "stayDiameterM", problems),
            StayMinMinutes = Whole(query, "stayMinMinutes", problems),
            GapHours = Decimal(query, "gapHours", problems),
            MinLegGpsFixes = Whole(query, "minLegGpsFixes", problems),
        };
        string? segment = query["segment"].ToString() is { Length: > 0 } id
            ? id
            : null;
        if (
            windowRequired
            && segment is null
            && (from is null || to is null)
            && problems.Count == 0
        )
        {
            problems["window"] =
            [
                "Give from and to, or the id of a stored segment.",
            ];
        }

        if (from is { } start && to is { } end && end <= start)
        {
            problems["to"] = ["to must be after from."];
        }

        return problems.Count > 0
            ? Error.Validation(problems)
            : new WindowSpec(vessel)
            {
                From = from,
                To = to,
                SegmentId = segment,
                Context = context,
                Overrides = overrides,
            };
    }

    // ISO 8601 with an offset, or epoch milliseconds.
    private static DateTimeOffset? Instant(
        IQueryCollection query,
        string name,
        Dictionary<string, string[]> problems
    )
    {
        string text = query[name].ToString();
        if (text.Length == 0)
        {
            return null;
        }

        if (
            long.TryParse(
                text,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out long milliseconds
            )
            && milliseconds <= DateTimeOffset.MaxValue.ToUnixTimeMilliseconds()
        )
        {
            return DateTimeOffset.FromUnixTimeMilliseconds(milliseconds);
        }

        if (
            DateTimeOffset.TryParse(
                text,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal
                    | DateTimeStyles.AdjustToUniversal,
                out DateTimeOffset parsed
            )
        )
        {
            return parsed;
        }

        problems[name] = [$"{name} is an ISO 8601 time or epoch milliseconds."];
        return null;
    }

    private static double? Decimal(
        IQueryCollection query,
        string name,
        Dictionary<string, string[]> problems
    )
    {
        string text = query[name].ToString();
        if (text.Length == 0)
        {
            return null;
        }

        if (
            double.TryParse(
                text,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out double value
            ) && double.IsFinite(value)
        )
        {
            return value;
        }

        problems[name] = [$"{name} is a number."];
        return null;
    }

    private static int? Whole(
        IQueryCollection query,
        string name,
        Dictionary<string, string[]> problems
    )
    {
        string text = query[name].ToString();
        if (text.Length == 0)
        {
            return null;
        }

        if (
            int.TryParse(
                text,
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out int value
            )
        )
        {
            return value;
        }

        problems[name] = [$"{name} is a whole number."];
        return null;
    }
}
