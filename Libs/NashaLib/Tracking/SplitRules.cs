/*
 * Module Name
 *
 *      SplitRules.cs
 *
 * Abstract
 *
 *      Everything the leg and stay splitter reads: the thresholds (SegmentOptions) and the boat's time zone
 *      (Nasha:Logbook:BoatTimeZone, the one zone setting). The version names both, so a changed zone needs --rebuild.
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
    public string SplitterVersion => $"{LegStaySplitter.RulesVersion};{Segments.ThresholdVersion};tz={BoatTimeZone}";
}

// The current rules from the two settings-backed sections, so a saved change is seen on the next read.
public sealed class SplitRulesSource(IOptionsMonitor<SegmentOptions> segments, IOptionsMonitor<LogbookOptions> logbook)
{
    public SplitRules Current => new(segments.CurrentValue, logbook.CurrentValue.BoatTimeZone);
}
