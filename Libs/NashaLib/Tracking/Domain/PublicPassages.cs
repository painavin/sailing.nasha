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

namespace NashaLib.Tracking;

public sealed record PublicPoint(DateTimeOffset Time, double Latitude, double Longitude);

// DistanceM is the length of this published piece. Points are oldest first, at least two.
public sealed record PublicPassage(DateTimeOffset StartedAt, DateTimeOffset EndedAt, double DistanceM, IReadOnlyList<PublicPoint> Points);
