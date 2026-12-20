/*
 * Module Name
 *
 *      TestRules.cs
 *
 * Abstract
 *
 *      Tests: the test rules helper.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using NashaLib.Logbook;
using NashaLib.Tracking;

namespace NashaLib.Tests;

// The splitter's rules over fixed options: the zone is the one
// Nasha:Logbook:BoatTimeZone setting.
internal static class TestRules
{
    public static SplitRulesSource Source(
        SegmentOptions? segments = null,
        string zone = LogbookOptions.DefaultBoatTimeZone
    ) =>
        new(
            new TestOptionsMonitor<SegmentOptions>(
                segments ?? new SegmentOptions()
            ),
            new TestOptionsMonitor<LogbookOptions>(
                new LogbookOptions { BoatTimeZone = zone }
            )
        );
}
