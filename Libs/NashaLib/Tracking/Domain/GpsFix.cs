/*
 * Module Name
 *
 *      GpsFix.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/position-data.md section 1
 *      docs/architecture/tracking/position-data.md section 9
 *      docs/architecture/tracking/position-data.md section 3
 *
 * Abstract
 *
 *      One position from one source: who sent it, when the device took it,
 *      where, and nothing else. No receipt time, device id or message text.
 *      Pure data and checks; no I/O.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Globalization;
using System.Linq;
using NashaLib.Common;
using NashaLib.Settings;

namespace NashaLib.Tracking;

public enum GpsFixSourceKind
{
    // The device or boat sent it to us.
    Push = 1,

    // We fetched it from a service.
    Pull = 2,

    // A one-off load of history (NashaApp tracking import-garmin).
    Import = 3,
}

public sealed record GpsFix(
    string VesselId,
    string Source,
    GpsFixSourceKind SourceKind,
    string SourceGpsFixId,
    DateTimeOffset Time,
    double Latitude,
    double Longitude,
    bool Valid
)
{
    // The stored time is epoch milliseconds, so nothing before the epoch is
    // representable.
    public static readonly DateTimeOffset Earliest = DateTimeOffset.UnixEpoch;

    // A device clock a little ahead is believable; a GPS fix a day ahead is
    // not.
    [FixedLimit(
        FixedLimitArea.Processing,
        "A GPS fix dated further ahead of the clock than this is rejected at ingest"
    )]
    public static readonly TimeSpan MaxFutureSkew = TimeSpan.FromDays(1);
    public const int MaxIdPartLength = 100;

    public double? AltitudeM { get; init; }

    // Metres per second, the SI unit Signal K uses; Garmin's km/h is converted
    // on the way in.
    public double? SogMps { get; init; }

    // Degrees true, 0 up to and including 360.
    public double? CogDegTrue { get; init; }

    // `{raw payload name}#{SourceGpsFixId}`, set by the ingest core on
    // GPS fixes it writes; null when no payload was kept.
    public string? RawRef { get; init; }

    // The stored document's id and the dedupe key: the same source and GPS fix
    // id is the same GPS fix.
    public string Id => $"{Source}:{SourceGpsFixId}";

    // The UTC date of the GPS fix itself, never of when we received it.
    public string Day => DayOf(Time);

    public static string DayOf(DateTimeOffset time) =>
        time.ToUniversalTime()
            .ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    // Checks the GPS fix alone, with no clock: ranges, finiteness, id
    // characters. The future check needs "now", so it is IsInFuture.
    public Error? Check()
    {
        if (!Vessels.IsKnown(VesselId))
        {
            return Error.Validation($"Unknown vessel '{VesselId}'.");
        }

        if (
            !IsValidIdPart(Source, allowColon: false)
            || !Source.All(character =>
                char.IsAsciiLetterLower(character)
                || char.IsAsciiDigit(character)
                || character is '-' or '_'
            )
        )
        {
            return Error.Validation(
                "A GPS fix source is lower-case letters, digits, '-' and '_' (for example inreach-1)."
            );
        }

        if (!IsValidIdPart(SourceGpsFixId, allowColon: true))
        {
            return Error.Validation(
                "A source GPS fix id must be 1 to 100 characters with no '/', '\\', '?', '#' or control characters."
            );
        }

        if (
            !double.IsFinite(Latitude)
            || Latitude is < -90 or > 90
            || !double.IsFinite(Longitude)
            || Longitude is < -180 or > 180
        )
        {
            return Error.Validation(
                "A GPS fix needs a finite latitude within 90 and longitude within 180."
            );
        }

        if (Time < Earliest)
        {
            return Error.Validation("A GPS fix can't be from before 1970.");
        }

        if (
            AltitudeM is { } altitude && !double.IsFinite(altitude)
            || SogMps is { } sog && (!double.IsFinite(sog) || sog < 0)
            || CogDegTrue is { } cog
                && (!double.IsFinite(cog) || cog is < 0 or > 360)
        )
        {
            return Error.Validation(
                "A GPS fix's altitude, speed or course is not a valid number."
            );
        }

        return null;
    }

    public bool IsInFuture(DateTimeOffset now) => Time > now + MaxFutureSkew;

    private static bool IsValidIdPart(string? text, bool allowColon) =>
        !string.IsNullOrEmpty(text)
        && text.Length <= MaxIdPartLength
        && text.All(character =>
            !char.IsControl(character)
            && character is not ('/' or '\\' or '?' or '#')
            && (allowColon || character != ':')
        );
}
