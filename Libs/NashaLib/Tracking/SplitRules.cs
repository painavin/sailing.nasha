/*
 * Module Name
 *
 *      SplitRules.cs
 *
 * Abstract
 *
 *      Everything the leg and stay splitter reads: the thresholds (SegmentOptions) and the Stay kind guess
 *      (StayKindDetector). The version names them for information; a change applies forward only. BoatTimeZone is only the
 *      fallback when no zone is found from a position.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Globalization;

using Microsoft.Extensions.Options;

using NashaLib.Logbook;

namespace NashaLib.Tracking;

public sealed record SplitRules(SegmentOptions Segments, string BoatTimeZone = LogbookOptions.DefaultBoatTimeZone)
{
    public string SplitterVersion => $"{LegStaySplitter.RulesVersion};{Segments.ThresholdVersion};stay-kind={StayKindDetector.Version}";
}

// The current rules from the two settings-backed sections, so a saved change is seen on the next read.
public sealed class SplitRulesSource(IOptionsMonitor<SegmentOptions> segments, IOptionsMonitor<LogbookOptions> logbook)
{
    public SplitRules Current => new(segments.CurrentValue, logbook.CurrentValue.BoatTimeZone);
}

public static class SplitterVersions
{
    // The oldest rules number still trusted: 3 is what production stores. Older, malformed or newer-than-this-build stamps fail closed.
    public const int LowestAccepted = 3;

    // A rule change applies forward only, so segments of an older rules version stay valid; a malformed stamp or one from a newer build is not trusted (fails closed).
    public static bool IsAccepted(string? version)
    {
        if (string.IsNullOrEmpty(version))
        {
            return false;
        }

        int separator = version.IndexOf(';', StringComparison.Ordinal);
        return separator > 0
            && int.TryParse(version.AsSpan(0, separator), NumberStyles.None, CultureInfo.InvariantCulture, out int rules)
            && rules >= LowestAccepted
            && rules <= int.Parse(LegStaySplitter.RulesVersion, CultureInfo.InvariantCulture);
    }
}
