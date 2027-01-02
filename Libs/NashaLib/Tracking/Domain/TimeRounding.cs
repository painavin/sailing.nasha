/*
 * Module Name
 *
 *      TimeRounding.cs
 *
 * Abstract
 *
 *      Rounds a time down to whole seconds in UTC, as the public passages
 *      are published. Pure.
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

namespace NashaLib.Tracking;

public static class TimeRounding
{
    public static DateTimeOffset ToSeconds(DateTimeOffset time)
    {
        DateTimeOffset utc = time.ToUniversalTime();
        return new DateTimeOffset(
            utc.Year,
            utc.Month,
            utc.Day,
            utc.Hour,
            utc.Minute,
            utc.Second,
            TimeSpan.Zero
        );
    }
}
