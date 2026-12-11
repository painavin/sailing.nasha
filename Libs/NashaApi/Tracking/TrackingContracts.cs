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
    public const string Tracks = "tracking/tracks";

    public const string Latest = "tracking/latest";
}

// The raw query strings, parsed by TrackingApi so both hosts answer a bad one the same way. Vessel defaults to "nasha".
public sealed record TracksQuery
{
    public string? Vessel { get; init; }

    public string? From { get; init; }

    public string? Until { get; init; }

    public string? MaxGapHours { get; init; }
}

// GeoJSON (RFC 7946) FeatureCollection of LineStrings; Bbox is [west, south, east, north], absent when there is no track.
public sealed record TrackCollectionResponse(string Type, IReadOnlyList<TrackFeatureResponse> Features, double[]? Bbox);

public sealed record TrackFeatureResponse(string Type, string Id, TrackGeometryResponse Geometry, TrackPropertiesResponse Properties);

// Coordinates are [longitude, latitude] pairs.
public sealed record TrackGeometryResponse(string Type, IReadOnlyList<double[]> Coordinates);

// Times holds one UTC time per coordinate, for playback later. DistanceM is the leg's length before simplifying.
public sealed record TrackPropertiesResponse(
    int LegIdx,
    DateTimeOffset StartedAt,
    DateTimeOffset EndedAt,
    IReadOnlyList<DateTimeOffset> Times,
    double DistanceM,
    int FixCount);

// The newest valid fix, for the Live card and the default window (S6, Crew and up). Time is UTC.
public sealed record LatestFixResponse(DateTimeOffset Time, double Latitude, double Longitude);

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

// Distances are nautical miles, speeds knots, times UTC. Centre and RadiusM (metres) are on a Stay only; Track on a Leg only.
// Open means its end still moves as fixes arrive. Private data: exact positions (S6).
public sealed record SegmentResponse(
    string Id,
    string Kind,
    DateTimeOffset Start,
    DateTimeOffset End,
    SegmentPointResponse StartPosition,
    SegmentPointResponse EndPosition,
    int FixCount,
    double DistanceNm,
    double StraightLineNm,
    double MovingSeconds,
    double StoppedSeconds,
    double? AvgSogKn,
    double MaxSogKn,
    double? AvgCourseDegTrue,
    int GapCount,
    double GapSeconds,
    bool Open,
    string SplitterVersion,
    SegmentPointResponse? Centre,
    double? RadiusM,
    SegmentTrackResponse? Track);

public sealed record SegmentListResponse(IReadOnlyList<SegmentResponse> Segments);
