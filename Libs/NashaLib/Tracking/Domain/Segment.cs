/*
 * Module Name
 *
 *      Segment.cs
 *
 * Abstract
 *
 *      A stretch of the track that is either underway (Leg) or stopped (Stay), with its metrics (D0, gps-tracking §3.3).
 *      Private data: positions are exact. Times are UTC (epoch ms in storage), distances metres, speeds metres per second.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Globalization;
using System.Text.Json.Serialization;

namespace NashaLib.Tracking;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SegmentKind
{
    Leg = 1,
    Stay = 2,
}

public sealed record GeoPoint(double Latitude, double Longitude);

// Centre and RadiusM are Stay-only; AvgCourseDegTrue is null on a Stay or when nothing moved.
public sealed record Segment(
    string VesselId,
    SegmentKind Kind,
    DateTimeOffset Start,
    DateTimeOffset End,
    GeoPoint StartPosition,
    GeoPoint EndPosition,
    int GpsFixes,
    double DistanceM,
    double StraightLineM,
    double MovingSeconds,
    double StoppedSeconds,
    double? AvgSogMps,
    double MaxSogMps,
    double? AvgCourseDegTrue,
    int GapCount,
    double GapSeconds,
    bool Open,
    string SplitterVersion)
{
    // The `type` of the stored document in the logbook container.
    public const string DocumentType = "segment";

    public GeoPoint? Centre { get; init; }

    public double? RadiusM { get; init; }

    // S5: the Owner's choice, stored on the Leg. False keeps it out of every public record, rules off included; a Stay is never public.
    public bool PublicVisible { get; init; } = true;

    // Deterministic: the same start of the same kind is the same segment on every rerun.
    public string Id => IdOf(VesselId, Kind, Start);

    public static string IdOf(string vesselId, SegmentKind kind, DateTimeOffset start) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"{DocumentType}:{vesselId}:{kind.ToString().ToLowerInvariant()}:{start.ToUnixTimeMilliseconds()}");
}
