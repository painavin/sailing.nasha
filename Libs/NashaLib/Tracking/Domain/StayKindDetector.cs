/*
 * Module Name
 *
 *      StayKindDetector.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-privacy.md section 5
 *
 * Abstract
 *
 *      The one place a Stay's kind is guessed (open items #75 and #123). A Stay
 *      with LaidUpNights or more nights is Laid up (Detected); every other Stay
 *      is a Marina (Default). An Owner's choice is never guessed over. Pure:
 *      the caller gives the options and the Stay's zone.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;

namespace NashaLib.Tracking;

public static class StayKindDetector
{
    // Nights are local midnights inside the span, as the lifetime counters
    // count them; an open Stay is judged on its span so far.
    public static (StayKind Kind, ValueSource Source) Guess(
        Segment stay,
        SegmentOptions options,
        TimeZoneInfo zone
    )
    {
        ArgumentNullException.ThrowIfNull(stay);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(zone);

        return
            LegStaySplitter.LocalMidnightsBetween(stay.Start, stay.End, zone)
            >= options.LaidUpNights
            ? (StayKind.LaidUp, ValueSource.Detected)
            : (StayKind.Marina, ValueSource.Default);
    }

    // The detector hides what it marks Laid up: the public never sees it unless
    // the Owner shows it.
    public static bool HidesByDefault(StayKind? kind, ValueSource? source) =>
        kind == StayKind.LaidUp && source == ValueSource.Detected;
}
