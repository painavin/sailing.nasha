/*
 * Module Name
 *
 *      TrackingContracts.cs
 *
 * Abstract
 *
 *      The tracks route and the GeoJSON it returns, shared by NashaWeb and NashaFn. Crew-only: exact positions (S6).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;

namespace NashaApi.Apis;

public static class TrackingRoutes
{
    public const string Latest = "tracking/latest";
}

// Coordinates are [longitude, latitude] pairs.
public sealed record TrackGeometryResponse(string Type, IReadOnlyList<double[]> Coordinates);

// The newest valid GPS fix, for the Live card and the default window (S6, Crew and up). Time is UTC.
public sealed record LatestGpsFixResponse(DateTimeOffset Time, double Latitude, double Longitude);

public static class SegmentRoutes
{
    public const string Segments = "tracking/segments";
}

// Raw query strings, parsed by SegmentsApi so both hosts answer a bad one the same way. Vessel defaults to "nasha".
public sealed record SegmentsQuery
{
    public string? Vessel { get; init; }

    public string? From { get; init; }

    public string? Until { get; init; }
}

public sealed record SegmentPointResponse(double Latitude, double Longitude);

// A Leg's simplified track as a GeoJSON Feature of a LineString, with one UTC time per coordinate. Stays carry none.
public sealed record SegmentTrackResponse(string Type, TrackGeometryResponse Geometry, IReadOnlyList<DateTimeOffset> Times);

// Distances are nautical miles, speeds knots, times UTC. Centre and RadiusM (metres) are on a Stay only; Track and the speeds on a Leg only.
// Open means its end still moves as GPS fixes arrive. Private data: exact positions (S6). PublicVisible is the Owner's S5 choice stored on
// the Leg or Stay, sent to the Owner only (the Stay's is added by open item #75). StayKind, StayKindSource, Place and PlaceSource are on a Stay only (the place and its source go to the Owner and Editor with the rest of this answer; the public sees the place only on a public Stay). For a Leg: false means the Owner hid it from the public; true does not mean the public can see it (the delay, hold-back and zones still apply).
public sealed record SegmentResponse(
    string Id,
    string Kind,
    DateTimeOffset Start,
    DateTimeOffset End,
    SegmentPointResponse StartPosition,
    SegmentPointResponse EndPosition,
    int GpsFixCount,
    double DistanceNm,
    double StraightLineNm,
    double MovingSeconds,
    double StoppedSeconds,
    double? AvgSogKn,
    double? MaxSogKn,
    double? AvgCourseDegTrue,
    int GapCount,
    double GapSeconds,
    bool Open,
    SegmentPointResponse? Centre,
    double? RadiusM,
    SegmentTrackResponse? Track,
    bool? PublicVisible = null,
    string? StayKind = null,
    string? StayKindSource = null,
    string? Place = null,
    string? PlaceSource = null);

public sealed record SegmentListResponse(IReadOnlyList<SegmentResponse> Segments);
