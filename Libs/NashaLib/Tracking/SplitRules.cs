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
