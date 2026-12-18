/*
 * Module Name
 *
 *      StayKindContracts.cs
 *
 * Abstract
 *
 *      PUT /api/tracking/stays/{segmentId}/kind (open item #75): the Owner sets
 *      the kind of one Stay.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using NashaLib.Settings;
using NashaLib.Tracking;

namespace NashaApi.Apis;

public static class StayKindRoutes
{
    public const string SegmentIdParameter = "segmentId";

    public const string Kind = "tracking/stays/{segmentId}/kind";

    // One enum name: a request body above this is refused unread.
    [FixedLimit(
        FixedLimitArea.Requests,
        "Largest body the stay kind call accepts",
        "bytes"
    )]
    public const int MaxRequestBytes = 256;

    // Real ids are about 40 characters; anything longer is not one.
    [FixedLimit(
        FixedLimitArea.Requests,
        "Longest segment id the stay kind call accepts",
        "characters"
    )]
    public const int MaxSegmentIdLength = 128;
}

// Kind is nullable so a body without it is refused, never read as a default.
public sealed record StayKindRequest(StayKind? Kind);

// Source is Owner after a successful save.
public sealed record StayKindResponse(StayKind Kind, ValueSource Source);
