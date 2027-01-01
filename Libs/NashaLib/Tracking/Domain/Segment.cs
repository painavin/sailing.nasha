/*
 * Module Name
 *
 *      Segment.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-processing.md section 5
 *      docs/architecture/tracking/gps-fix-privacy.md section 9
 *      docs/architecture/tracking/gps-fix-processing.md section 5.3
 *      docs/architecture/tracking/gps-fix-privacy.md section 5
 *
 * Abstract
 *
 *      A stretch of the track that is either underway (Leg) or stopped (Stay),
 *      with its metrics. Private data: positions are exact. Times are UTC
 *      (epoch ms in storage), distances metres, speeds metres per second.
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

// What a Stay is. Marina until the Owner or the detector says
// otherwise; LaidUp is a long stay.
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum StayKind
{
    Anchor = 1,
    Mooring = 2,
    Marina = 3,
    LaidUp = 4,
}

// Who set a value (the Stay kind, the Stay place): the splitter default, a
// detector or lookup, or the Owner. An Owner choice always beats a guess.
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ValueSource
{
    Default = 1,
    Detected = 2,
    Owner = 3,
}

public sealed record GeoPoint(double Latitude, double Longitude);

// INTERNAL cache of the running totals of an open Leg up to a settled GPS fix
// (Time, Latitude, Longitude), so a run reads only the GPS fixes after it.
// Never in an API response, a public type, a log or an audit entry.
public sealed record SegmentCheckpoint(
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
    double North
) { }

// Centre and RadiusM are Stay-only; AvgCourseDegTrue is null on a Stay or when
// nothing moved; AvgSogMps and MaxSogMps are null on a Stay (noise there).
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
    bool Open
)
{
    // The `type` of the stored document in the logbook container.
    public const string DocumentType = "segment";

    public GeoPoint? Centre { get; init; }

    public double? RadiusM { get; init; }

    // Stay-only (null on a Leg). A stored Stay with neither field reads as
    // Marina, Default.
    public StayKind? StayKind { get; init; }

    public ValueSource? StayKindSource { get; init; }

    // Stay-only (a Leg has none): the GeoNames place name at the Stay's centre
    // and who set it, like the kind. Both null or both set; public exactly when
    // the Stay is.
    public string? Place { get; init; }

    public ValueSource? PlaceSource { get; init; }

    // The Owner's choice, stored on the Leg or the Stay (each has its own).
    // False keeps it out of every public record, rules off included.
    public bool PublicVisible { get; init; } = true;

    // The IANA zone where the segment starts and ends (a Stay: its centre, both
    // the same). Set once by the splitter, kept by an ordinary run, never in a
    // public answer (a zone is coarse location). Absent on older documents;
    // SegmentZones derives it from the stored position.
    public string? StartTimeZone { get; init; }

    public string? EndTimeZone { get; init; }

    // Stay-only (a Leg has none): ISO 3166-1 alpha-2 of the nearest GeoNames
    // place to the Stay's centre. Kept by an ordinary run, internal like the
    // zones, never in a public answer.
    public string? Country { get; init; }

    // Leg-only (a Stay never has it): the time of the Leg's last GPS fix when
    // the Owner ended it by hand. Input to the splitter, carried by every run
    // and Reprocess like the public flag.
    public DateTimeOffset? OwnerEndAt { get; init; }

    // Only on a Leg that ends at the end of the data (the open one, or the last
    // of a chunk); a closed segment has none.
    public SegmentCheckpoint? Checkpoint { get; init; }

    // Deterministic: the same start of the same kind is the same segment on
    // every rerun.
    public string Id => IdOf(VesselId, Kind, Start);

    // The kind a stored id names, or null when the id is not one of ours.
    public static SegmentKind? KindOfId(string id)
    {
        ArgumentNullException.ThrowIfNull(id);

        string[] parts = id.Split(':');
        return
            parts.Length == 4
            && parts[0] == DocumentType
            && Enum.TryParse(parts[2], true, out SegmentKind kind)
            && Enum.IsDefined(kind)
            ? kind
            : null;
    }

    // The start a stored id names (epoch ms), or null when it is not one of
    // ours.
    public static DateTimeOffset? StartOfId(string id)
    {
        ArgumentNullException.ThrowIfNull(id);

        string[] parts = id.Split(':');
        return
            KindOfId(id) is not null
            && long.TryParse(
                parts[3],
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out long milliseconds
            )
            && milliseconds <= 253_402_300_799_999
            ? DateTimeOffset.FromUnixTimeMilliseconds(milliseconds)
            : null;
    }

    public static string IdOf(
        string vesselId,
        SegmentKind kind,
        DateTimeOffset start
    ) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"{DocumentType}:{vesselId}:{kind.ToString().ToLowerInvariant()}:{start.ToUnixTimeMilliseconds()}"
        );
}
