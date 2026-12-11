/*
 * Module Name
 *
 *      SegmentOptions.cs
 *
 * Abstract
 *
 *      The thresholds of the leg and stay splitter (D1), bound from Nasha:Tracking:Segments and validated at startup. The
 *      catalog in the settings store carries the same defaults; docs/guides/passage-log.md owns the values.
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
using NashaLib.Logbook;


namespace NashaLib.Tracking;

public sealed class SegmentOptions
{
    public const string SectionName = NashaOptions.SectionName + ":Tracking:Segments";

    public const double DefaultStayDiameterM = 400;

    public const int DefaultStayMinMinutes = 30;

    public const double DefaultMovingSpeedKn = 0.5;

    public const int DefaultMovingMinutes = 10;

    public const double DefaultGapHours = 1;

    public const double DefaultMaxPlausibleSpeedKn = 20;

    // Ranges shared with the catalog (SettingsCatalog) so the two can't drift.
    public const double MinStayDiameterM = 50;

    public const double MaxStayDiameterM = 2_000;

    public const int MinStayMinutes = 5;

    public const int MaxStayMinutes = 720;

    public const double MinMovingSpeedKn = 0.1;

    public const double MaxMovingSpeedKn = 5;

    public const int MinMovingMinutes = 1;

    public const int MaxMovingMinutes = 60;

    public const double MinGapHours = 0.25;

    public const double MaxGapHours = 72;

    public const double MinPlausibleSpeedKn = 5;

    public const double MaxPlausibleSpeedKnLimit = 100;

    public const string DefaultBoatTimeZone = LogbookOptions.DefaultBoatTimeZone;

    public const int MaxBoatTimeZoneLength = 64;

    public const int DefaultMinLegGpsFixes = 2;

    public const int MinMinLegGpsFixes = 2;

    public const int MaxMinLegGpsFixes = 20;

    public const int DefaultApiRangeDays = 30;

    public const int DefaultApiMaxRangeDays = 366;

    public const int MinApiRangeDays = 1;

    public const int MaxApiRangeDays = 3_660;

    public const int DefaultApiMaxSegments = 2_000;

    public const int MinApiMaxSegments = 100;

    public const int MaxApiMaxSegments = 20_000;

    public double StayDiameterM { get; set; } = DefaultStayDiameterM;

    public int StayMinMinutes { get; set; } = DefaultStayMinMinutes;

    public double MovingSpeedKn { get; set; } = DefaultMovingSpeedKn;

    public int MovingMinutes { get; set; } = DefaultMovingMinutes;

    // In hours, fractions allowed. A gap is strictly longer than this.
    public double GapHours { get; set; } = DefaultGapHours;

    // A gate, not a filter: see PositionLogCleaner.
    public double MaxPlausibleSpeedKn { get; set; } = DefaultMaxPlausibleSpeedKn;

    // A leg of fewer GPS fixes is dropped and counted (2 is the least that makes a line).
    public int MinLegGpsFixes { get; set; } = DefaultMinLegGpsFixes;

    // An IANA id. A Stay must span a local midnight in this zone; one zone for the whole log (no per-position lookup yet).
    public string BoatTimeZone { get; set; } = DefaultBoatTimeZone;

    // The segments API: the range when none is given, the widest range allowed, and the most segments in one answer.
    public int ApiRangeDays { get; set; } = DefaultApiRangeDays;

    public int ApiMaxRangeDays { get; set; } = DefaultApiMaxRangeDays;

    public int ApiMaxSegments { get; set; } = DefaultApiMaxSegments;

    public TimeSpan StayMin => TimeSpan.FromMinutes(StayMinMinutes);

    public TimeSpan MovingSpan => TimeSpan.FromMinutes(MovingMinutes);

    public TimeSpan Gap => TimeSpan.FromHours(GapHours);

    // The rules' number plus every value that changes results, so a changed threshold is a different version and replaces cleanly.
    public string SplitterVersion => string.Create(
        CultureInfo.InvariantCulture,
        $"{LegStaySplitter.RulesVersion};stay={StayDiameterM:G}m/{StayMinMinutes}min;move={MovingSpeedKn:G}kn/{MovingMinutes}min;gap={GapHours:G}h;gate={MaxPlausibleSpeedKn:G}kn;minleg={MinLegGpsFixes};tz={BoatTimeZone}");
}

public sealed class SegmentOptionsValidator : IValidateOptions<SegmentOptions>
{
    public ValidateOptionsResult Validate(string? name, SegmentOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        // NaN fails every range comparison, so it is refused too.
        string?[] failures = new[]
        {
            Check(options.StayDiameterM is >= SegmentOptions.MinStayDiameterM and <= SegmentOptions.MaxStayDiameterM, "StayDiameterM", SegmentOptions.MinStayDiameterM, SegmentOptions.MaxStayDiameterM, "metres"),
            Check(options.StayMinMinutes is >= SegmentOptions.MinStayMinutes and <= SegmentOptions.MaxStayMinutes, "StayMinMinutes", SegmentOptions.MinStayMinutes, SegmentOptions.MaxStayMinutes, "minutes"),
            Check(options.MovingSpeedKn is >= SegmentOptions.MinMovingSpeedKn and <= SegmentOptions.MaxMovingSpeedKn, "MovingSpeedKn", SegmentOptions.MinMovingSpeedKn, SegmentOptions.MaxMovingSpeedKn, "knots"),
            Check(options.MovingMinutes is >= SegmentOptions.MinMovingMinutes and <= SegmentOptions.MaxMovingMinutes, "MovingMinutes", SegmentOptions.MinMovingMinutes, SegmentOptions.MaxMovingMinutes, "minutes"),
            Check(options.GapHours is >= SegmentOptions.MinGapHours and <= SegmentOptions.MaxGapHours, "GapHours", SegmentOptions.MinGapHours, SegmentOptions.MaxGapHours, "hours"),
            Check(options.MaxPlausibleSpeedKn is >= SegmentOptions.MinPlausibleSpeedKn and <= SegmentOptions.MaxPlausibleSpeedKnLimit, "MaxPlausibleSpeedKn", SegmentOptions.MinPlausibleSpeedKn, SegmentOptions.MaxPlausibleSpeedKnLimit, "knots"),
            Check(options.MinLegGpsFixes is >= SegmentOptions.MinMinLegGpsFixes and <= SegmentOptions.MaxMinLegGpsFixes, "MinLegGpsFixes", SegmentOptions.MinMinLegGpsFixes, SegmentOptions.MaxMinLegGpsFixes, "GPS fixes"),
            Check(options.ApiRangeDays is >= SegmentOptions.MinApiRangeDays and <= SegmentOptions.MaxApiRangeDays, "ApiRangeDays", SegmentOptions.MinApiRangeDays, SegmentOptions.MaxApiRangeDays, "days"),
            Check(options.ApiMaxRangeDays is >= SegmentOptions.MinApiRangeDays and <= SegmentOptions.MaxApiRangeDays && options.ApiMaxRangeDays >= options.ApiRangeDays, "ApiMaxRangeDays", Math.Max(SegmentOptions.MinApiRangeDays, options.ApiRangeDays), SegmentOptions.MaxApiRangeDays, "days (at least ApiRangeDays)"),
            Check(options.ApiMaxSegments is >= SegmentOptions.MinApiMaxSegments and <= SegmentOptions.MaxApiMaxSegments, "ApiMaxSegments", SegmentOptions.MinApiMaxSegments, SegmentOptions.MaxApiMaxSegments, "segments"),
            ZoneFailure(options.BoatTimeZone),
        };
        string? failed = Array.Find(failures, failure => failure is not null);
        return failed is null ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failed);
    }

    private static string? ZoneFailure(string? zone)
    {
        string message = $"{SegmentOptions.SectionName}:BoatTimeZone must be a time zone id such as America/New_York.";
        if (string.IsNullOrWhiteSpace(zone) || zone.Length > SegmentOptions.MaxBoatTimeZoneLength)
        {
            return message;
        }

        try
        {
            TimeZoneInfo.FindSystemTimeZoneById(zone);
            return null;
        }
        catch (Exception unknown) when (unknown is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return message;
        }
    }

    private static string? Check(bool ok, string field, double min, double max, string unit) =>
        ok ? null : string.Create(CultureInfo.InvariantCulture, $"{SegmentOptions.SectionName}:{field} must be from {min} to {max} {unit}.");
}
