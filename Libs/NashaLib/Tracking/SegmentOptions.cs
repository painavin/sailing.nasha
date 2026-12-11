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


namespace NashaLib.Tracking;

public sealed class SegmentOptions
{
    public const string SectionName = NashaOptions.SectionName + ":Tracking:Segments";

    public const double DefaultStayRadiusM = 200;

    public const int DefaultStayMinMinutes = 30;

    public const double DefaultMovingSpeedKn = 0.5;

    public const int DefaultMovingMinutes = 10;

    public const double DefaultGapHours = 1;

    public const double DefaultMaxPlausibleSpeedKn = 20;

    // Ranges shared with the catalog (SettingsCatalog) so the two can't drift.
    public const double MinStayRadiusM = 20;

    public const double MaxStayRadiusM = 2_000;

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

    public double StayRadiusM { get; set; } = DefaultStayRadiusM;

    public int StayMinMinutes { get; set; } = DefaultStayMinMinutes;

    public double MovingSpeedKn { get; set; } = DefaultMovingSpeedKn;

    public int MovingMinutes { get; set; } = DefaultMovingMinutes;

    // In hours, fractions allowed. A gap is strictly longer than this.
    public double GapHours { get; set; } = DefaultGapHours;

    // A gate, not a filter: see PositionLogCleaner.
    public double MaxPlausibleSpeedKn { get; set; } = DefaultMaxPlausibleSpeedKn;

    public TimeSpan StayMin => TimeSpan.FromMinutes(StayMinMinutes);

    public TimeSpan MovingSpan => TimeSpan.FromMinutes(MovingMinutes);

    public TimeSpan Gap => TimeSpan.FromHours(GapHours);

    // The rules' number plus every value that changes results, so a changed threshold is a different version and replaces cleanly.
    public string SplitterVersion => string.Create(
        CultureInfo.InvariantCulture,
        $"{LegStaySplitter.RulesVersion};stay={StayRadiusM:G}m/{StayMinMinutes}min;move={MovingSpeedKn:G}kn/{MovingMinutes}min;gap={GapHours:G}h;gate={MaxPlausibleSpeedKn:G}kn");
}

public sealed class SegmentOptionsValidator : IValidateOptions<SegmentOptions>
{
    public ValidateOptionsResult Validate(string? name, SegmentOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        // NaN fails every range comparison, so it is refused too.
        var failures = new[]
        {
            Check(options.StayRadiusM is >= SegmentOptions.MinStayRadiusM and <= SegmentOptions.MaxStayRadiusM, "StayRadiusM", SegmentOptions.MinStayRadiusM, SegmentOptions.MaxStayRadiusM, "metres"),
            Check(options.StayMinMinutes is >= SegmentOptions.MinStayMinutes and <= SegmentOptions.MaxStayMinutes, "StayMinMinutes", SegmentOptions.MinStayMinutes, SegmentOptions.MaxStayMinutes, "minutes"),
            Check(options.MovingSpeedKn is >= SegmentOptions.MinMovingSpeedKn and <= SegmentOptions.MaxMovingSpeedKn, "MovingSpeedKn", SegmentOptions.MinMovingSpeedKn, SegmentOptions.MaxMovingSpeedKn, "knots"),
            Check(options.MovingMinutes is >= SegmentOptions.MinMovingMinutes and <= SegmentOptions.MaxMovingMinutes, "MovingMinutes", SegmentOptions.MinMovingMinutes, SegmentOptions.MaxMovingMinutes, "minutes"),
            Check(options.GapHours is >= SegmentOptions.MinGapHours and <= SegmentOptions.MaxGapHours, "GapHours", SegmentOptions.MinGapHours, SegmentOptions.MaxGapHours, "hours"),
            Check(options.MaxPlausibleSpeedKn is >= SegmentOptions.MinPlausibleSpeedKn and <= SegmentOptions.MaxPlausibleSpeedKnLimit, "MaxPlausibleSpeedKn", SegmentOptions.MinPlausibleSpeedKn, SegmentOptions.MaxPlausibleSpeedKnLimit, "knots"),
        };
        var failed = Array.Find(failures, failure => failure is not null);
        return failed is null ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failed);
    }

    private static string? Check(bool ok, string field, double min, double max, string unit) =>
        ok ? null : string.Create(CultureInfo.InvariantCulture, $"{SegmentOptions.SectionName}:{field} must be from {min} to {max} {unit}.");
}
