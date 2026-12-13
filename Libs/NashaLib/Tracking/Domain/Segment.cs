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
using System.Linq;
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

// INTERNAL cache of the running totals of an open Leg up to a settled GPS fix (Time, Latitude, Longitude), so a run reads only the GPS fixes after it. Never in an API response, a public
// type, a log or an audit entry. Rules is the splitter version it was built under: another one means the checkpoint is ignored and the Leg is split again from its start.
public sealed record SegmentCheckpoint(
    string Rules,
    DateTimeOffset Time,
    double Latitude,
    double Longitude,
    int GpsFixes,
    double DistanceM,
    double MovingSeconds,
    double StoppedSeconds,
    int GapCount,
    double GapSeconds,
    double MaxSogMps,
    double East,
    double North)
{
    // A stored one that is malformed (empty, not finite, negative) reads as absent.
    public bool IsUsable => !string.IsNullOrEmpty(Rules)
        && GpsFixes >= 1
        && GapCount >= 0
        && new[] { Latitude, Longitude, DistanceM, MovingSeconds, StoppedSeconds, GapSeconds, MaxSogMps, East, North }.All(double.IsFinite)
        && DistanceM >= 0
        && MovingSeconds >= 0
        && StoppedSeconds >= 0
        && GapSeconds >= 0
        && MaxSogMps >= 0;
}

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

    // D1, S3: the IANA zone where the segment starts and ends (a Stay: its centre, both the same). Set once by the splitter, kept by an ordinary run,
    // never in a public answer (a zone is coarse location). Absent on older documents; SegmentZones derives it from the stored position.
    public string? StartTimeZone { get; init; }

    public string? EndTimeZone { get; init; }

    // Reserved for the country (open item #88): ISO 3166-1 alpha-2, always null until a lookup fills it. Stored, kept by an ordinary run, internal like the zones.
    public string? StartCountry { get; init; }

    public string? EndCountry { get; init; }

    // Only on a Leg that ends at the end of the data (the open one, or the last of a chunk); a closed segment has none.
    public SegmentCheckpoint? Checkpoint { get; init; }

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
