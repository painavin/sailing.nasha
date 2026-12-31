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
 *      The one place a Stay's kind is guessed. A Stay with LaidUpNights or
 *      more nights is Laid up (Detected); else a marina or harbour at its
 *      centre makes it a Marina and an anchorage an Anchor (Detected); every
 *      other Stay is a Marina (Default). Mooring is never guessed. An Owner's
 *      choice is never guessed over. Pure: the caller gives the options, the
 *      Stay's zone and the kind of the place found at its centre.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using NashaLib.Mapping.GeoNames;

namespace NashaLib.Tracking;

public static class StayKindDetector
{
    // Nights are local midnights inside the span, as the lifetime counters
    // count them; an open Stay is judged on its span so far.
    public static (StayKind Kind, ValueSource Source) Guess(
        Segment stay,
        SegmentOptions options,
        TimeZoneInfo zone,
        PlaceKind? placeKind = null
    )
    {
        ArgumentNullException.ThrowIfNull(stay);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(zone);

        return
            LegStaySplitter.LocalMidnightsBetween(stay.Start, stay.End, zone)
            >= options.LaidUpNights
            ? (StayKind.LaidUp, ValueSource.Detected)
            : FromPlace(placeKind) ?? (StayKind.Marina, ValueSource.Default);
    }

    // The place refines only a guess: an Owner's kind and a Laid up by nights
    // are kept; a bay, island, town or no place leaves the guess as it is.
    public static Segment WithPlace(Segment stay, PlaceKind? placeKind)
    {
        ArgumentNullException.ThrowIfNull(stay);
        if ((stay.StayKindSource ?? ValueSource.Default) != ValueSource.Default)
        {
            return stay;
        }

        (StayKind, ValueSource)? found = FromPlace(placeKind);
        return found is { } guess
            ? stay with
            {
                StayKind = guess.Item1,
                StayKindSource = guess.Item2,
            }
            : stay;
    }

    private static (StayKind, ValueSource)? FromPlace(PlaceKind? placeKind) =>
        placeKind switch
        {
            PlaceKind.Marina or PlaceKind.Harbour => (
                StayKind.Marina,
                ValueSource.Detected
            ),
            PlaceKind.Anchorage => (StayKind.Anchor, ValueSource.Detected),
            _ => null,
        };

    // The detector hides what it marks Laid up: the public never sees it unless
    // the Owner shows it.
    public static bool HidesByDefault(StayKind? kind, ValueSource? source) =>
        kind == StayKind.LaidUp && source == ValueSource.Detected;
}
