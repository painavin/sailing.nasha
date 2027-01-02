/*
 * Module Name
 *
 *      TimeRoundingFacts.cs
 *
 *      ToSeconds drops the sub-second part, converts to UTC and leaves a
 *      whole second alone.
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-serving.md section 11
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public class TimeRoundingFacts
{
    [Fact]
    public void Sub_second_part_is_dropped()
    {
        DateTimeOffset time = new(2026, 7, 1, 10, 20, 30, 999, TimeSpan.Zero);

        Assert.Equal(
            new DateTimeOffset(2026, 7, 1, 10, 20, 30, TimeSpan.Zero),
            TimeRounding.ToSeconds(time)
        );
    }

    [Fact]
    public void A_non_UTC_offset_becomes_UTC()
    {
        DateTimeOffset time = new(
            2026,
            7,
            1,
            1,
            20,
            30,
            500,
            TimeSpan.FromHours(5.5)
        );

        DateTimeOffset result = TimeRounding.ToSeconds(time);

        Assert.Equal(TimeSpan.Zero, result.Offset);
        Assert.Equal(
            new DateTimeOffset(2026, 6, 30, 19, 50, 30, TimeSpan.Zero),
            result
        );
    }

    [Fact]
    public void A_whole_second_is_unchanged()
    {
        DateTimeOffset time = new(2026, 7, 1, 10, 20, 30, TimeSpan.Zero);

        Assert.Equal(time, TimeRounding.ToSeconds(time));
    }
}
