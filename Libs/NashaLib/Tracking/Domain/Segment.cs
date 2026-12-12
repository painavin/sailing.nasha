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

// Open item #75: what a Stay is. Marina until the Owner (or, later, a detector) says otherwise.
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum StayKind
{
    Anchor = 1,
    Mooring = 2,
    Marina = 3,
}

// Who set the kind: the splitter's default, a detector's guess, or the Owner. An Owner's choice always beats a guess.
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum StayKindSource
{
    Default = 1,
    Detected = 2,
    Owner = 3,
}

public sealed record GeoPoint(double Latitude, double Longitude);

// Centre and RadiusM are Stay-only; AvgCourseDegTrue is null on a Stay or when nothing moved; AvgSogMps and MaxSogMps are null on a Stay (noise there).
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
    double? MaxSogMps,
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

    // Stay-only (null on a Leg). A stored Stay with neither field reads as Marina, Default.
    public StayKind? StayKind { get; init; }

    public StayKindSource? StayKindSource { get; init; }

    // S5: the Owner's choice, stored on the Leg or the Stay (each has its own). False keeps it out of every public record, rules off included.
    public bool PublicVisible { get; init; } = true;

    // Deterministic: the same start of the same kind is the same segment on every rerun.
    public string Id => IdOf(VesselId, Kind, Start);

    // The kind a stored id names, or null when the id is not one of ours.
    public static SegmentKind? KindOfId(string id)
    {
        ArgumentNullException.ThrowIfNull(id);

        string[] parts = id.Split(':');
        return parts.Length == 4 && parts[0] == DocumentType && Enum.TryParse(parts[2], true, out SegmentKind kind) && Enum.IsDefined(kind) ? kind : null;
    }

    public static string IdOf(string vesselId, SegmentKind kind, DateTimeOffset start) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"{DocumentType}:{vesselId}:{kind.ToString().ToLowerInvariant()}:{start.ToUnixTimeMilliseconds()}");
}
