/*
 * Module Name
 *
 *      PublicPassages.cs
 *
 * Abstract
 *
 *      The derived public passages (S3, S9): the legs the public may see, nothing else. A public passage holds its own
 *      points and times and no GPS fix id, source or anything about a GPS fix outside it. Rules: docs/guides/public-passages.md.
 *      Pure data.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;

namespace NashaLib.Tracking;

public sealed record PublicPoint(DateTimeOffset Time, double Latitude, double Longitude);

// DistanceM is the length of this published piece. Points are oldest first, at least two.
public sealed record PublicPassage(DateTimeOffset StartedAt, DateTimeOffset EndedAt, double DistanceM, IReadOnlyList<PublicPoint> Points);

// ComputedThrough is the cutoff the passages end by (now minus the delay when computed); ComputedAt is when we ran.
public sealed record PublicPassagesRecord(
    IReadOnlyList<PublicPassage> Passages,
    DateTimeOffset Since,
    DateTimeOffset ComputedThrough,
    DateTimeOffset ComputedAt)
{
    // The settings it was built with; null on a record from before the stamp existed, which is never served.
    public PublicPassagesStamp? Stamp { get; init; }

    // The length of the oldest passages the cap left out of the list (all older than every passage in it). Never served.
    public double DroppedOldestDistanceM { get; init; }

    // The `type` of the stored document in the logbook container.
    public const string DocumentType = "public-passages";

    // The same passages whatever the times of the run: ComputedThrough moves with the clock.
    public bool SameResultAs(PublicPassagesRecord? other) =>
        other is not null
        && Since == other.Since
        && Stamp == other.Stamp
        && DroppedOldestDistanceM == other.DroppedOldestDistanceM
        && Passages.Count == other.Passages.Count
        && Passages.Zip(other.Passages).All(pair =>
            pair.First.StartedAt == pair.Second.StartedAt
            && pair.First.EndedAt == pair.Second.EndedAt
            && pair.First.DistanceM == pair.Second.DistanceM
            && pair.First.Points.SequenceEqual(pair.Second.Points));
}
