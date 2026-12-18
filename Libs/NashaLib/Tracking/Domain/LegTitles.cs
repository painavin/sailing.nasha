/*
 * Module Name
 *
 *      LegTitles.cs
 *
 * Abstract
 *
 *      A Leg's title from the places of the Stays around it (open item #122):
 *      derived when read, never stored. The caller decides which Stays may be
 *      named; this only joins the two names. Pure.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;

namespace NashaLib.Tracking;

public static class LegTitles
{
    // "X to Y", "From X" (also an open Leg), "To Y", "Round trip from X" when
    // both names are the same; null when neither end is usable.
    public static string? Compose(string? origin, string? destination)
    {
        string? from = SegmentPlaces.OrNull(origin);
        string? to = SegmentPlaces.OrNull(destination);
        return (from, to) switch
        {
            (null, null) => null,
            (not null, null) => $"From {from}",
            (null, not null) => $"To {to}",
            _ => string.Equals(from, to, StringComparison.OrdinalIgnoreCase)
                ? $"Round trip from {from}"
                : $"{from} to {to}",
        };
    }
}
