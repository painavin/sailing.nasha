/*
 * Module Name
 *
 *      PublicPassages.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-privacy.md section 5
 *      docs/architecture/tracking/timelapse.md section 1
 *
 * Abstract
 *
 *      The derived public passages: the legs the public may see, nothing else.
 *      A public passage holds its own points and times and no GPS fix id,
 *      source or anything about a GPS fix outside it. Rules: gps-fix-privacy.
 *      Pure data.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;

namespace NashaLib.Tracking;

public sealed record PublicPoint(
    DateTimeOffset Time,
    double Latitude,
    double Longitude
);

// DistanceM is the length of this published piece. Points are oldest first, at
// least two. A Stay the public may see (open item #75): times to whole seconds,
// one rounded position, the kind and the place name of the same centre. Nothing
// else leaves.
public sealed record PublicStay(
    DateTimeOffset StartedAt,
    DateTimeOffset EndedAt,
    double Latitude,
    double Longitude,
    StayKind Kind
)
{
    // The GeoNames place at the Stay's centre: public exactly when the Stay is
    // (the same record, so the same delay, zones, hold-back and hidden flag).
    public string? Place { get; init; }
}

public sealed record PublicPassage(
    DateTimeOffset StartedAt,
    DateTimeOffset EndedAt,
    double DistanceM,
    IReadOnlyList<PublicPoint> Points
)
{
    // Open item #122: the Leg's journey from the places of the public Stays
    // around it (LegTitles); null when neither end may be named. Never from a
    // Stay the public cannot see.
    public string? Title { get; init; }
}
