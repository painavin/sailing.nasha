/*
 * Module Name
 *
 *      GarminKmlParser.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/position-data.md
 *
 * Abstract
 *
 *      Garmin MapShare KML to GPS fixes (position-data §5). Streams the file,
 *      keeps only a valid GPS fix with a finite in-range position, converts to
 *      SI units, and counts every placemark it leaves out with a reason. The
 *      device id and message text are never read into the result.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;
using NashaLib.Common;

namespace NashaLib.Tracking.Sources.Garmin;

public enum GarminSkipReason
{
    // The final LineString placemark that draws the whole track; it is not a
    // GPS fix.
    TrackLine = 1,

    NoTimestamp = 2,

    BadTimestamp = 3,

    // Valid GPS Fix is False, missing or not True.
    InvalidGpsFix = 4,

    MissingId = 5,

    BadCoordinates = 6,

    CoordinatesOutOfRange = 7,

    // Speed, course or elevation present but not a number with its expected
    // unit.
    BadNumber = 8,

    // The same Id again in one file.
    DuplicateInFile = 9,
}

public enum GarminEventKind
{
    TrackingMessage = 1,

    TrackingInterval = 2,

    TrackingTurnedOn = 3,

    TrackingTurnedOff = 4,

    LocationReceived = 5,

    QuickText = 6,

    Other = 7,
}

// Kind and time only: events are counted, never stored, and never keep their
// text.
public sealed record GarminSourceEvent(
    GarminEventKind Kind,
    DateTimeOffset Time
);

public sealed class GarminKmlOptions(string vesselId, string source)
{
    public string VesselId { get; } =
        vesselId ?? throw new ArgumentNullException(nameof(vesselId));

    public string Source { get; } =
        source ?? throw new ArgumentNullException(nameof(source));

    public GpsFixSourceKind SourceKind { get; init; } = GpsFixSourceKind.Import;
}

public sealed class GarminKmlResult
{
    public int PlacemarksRead { get; init; }

    public required IReadOnlyList<GpsFix> GpsFixes { get; init; }

    public required IReadOnlyDictionary<
        GarminSkipReason,
        int
    > Skipped { get; init; }

    public required IReadOnlyList<GarminSourceEvent> Events { get; init; }

    public int SkippedTotal => Skipped.Values.Sum();
}

public static partial class GarminKmlParser
{
    private const double KilometresPerHourToMetresPerSecond = 1.0 / 3.6;

    private static readonly string[] _timeFormats =
    [
        "yyyy-MM-dd'T'HH:mm:ss'Z'",
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'",
    ];

    private static readonly HashSet<string> _wantedData = new(
        StringComparer.Ordinal
    )
    {
        "Id",
        "Valid GPS Fix",
        "Velocity",
        "Course",
        "Elevation",
        "Event",
    };

    // A file that isn't well-formed KML is a Validation failure; the message
    // never quotes the file.
    public static async Task<Result<GarminKmlResult>> ParseAsync(
        Stream stream,
        GarminKmlOptions options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(options);

        XmlReaderSettings settings = new()
        {
            Async = true,
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreWhitespace = true,
            IgnoreComments = true,
        };
        List<GpsFix> gpsFixes = new();
        List<GarminSourceEvent> events = new();
        Dictionary<GarminSkipReason, int> skipped = new();
        HashSet<string> seenIds = new(StringComparer.Ordinal);
        int placemarks = 0;
        try
        {
            using XmlReader reader = XmlReader.Create(stream, settings);
            bool sawKml = false;
            while (!reader.EOF)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (
                    reader.NodeType == XmlNodeType.Element
                    && reader.LocalName == "Placemark"
                )
                {
                    XElement placemark =
                        await XNode.ReadFromAsync(reader, cancellationToken)
                            as XElement
                        ?? throw new InvalidDataException(
                            "A placemark was not an element."
                        );
                    placemarks++;
                    ReadPlacemark(
                        placemark,
                        options,
                        seenIds,
                        gpsFixes,
                        events,
                        skipped
                    );
                    continue;
                }

                sawKml |=
                    reader.NodeType == XmlNodeType.Element
                    && reader.LocalName == "kml";
                if (reader.NodeType == XmlNodeType.Element && !sawKml)
                {
                    return Error.Validation("The file is not a KML file.");
                }

                await reader.ReadAsync();
            }

            if (!sawKml)
            {
                return Error.Validation("The file is not a KML file.");
            }
        }
        catch (XmlException exception)
        {
            return Error.Validation(
                $"The file is not well-formed XML (line {exception.LineNumber}, position {exception.LinePosition})."
            );
        }

        return new GarminKmlResult
        {
            PlacemarksRead = placemarks,
            GpsFixes = gpsFixes,
            Skipped = skipped,
            Events = events,
        };
    }

    private static void ReadPlacemark(
        XElement placemark,
        GarminKmlOptions options,
        HashSet<string> seenIds,
        List<GpsFix> gpsFixes,
        List<GarminSourceEvent> events,
        Dictionary<GarminSkipReason, int> skipped
    )
    {
        string? when = Child(Child(placemark, "TimeStamp"), "when")
            ?.Value.Trim();
        if (when is null)
        {
            Skip(
                skipped,
                placemark
                    .Descendants()
                    .Any(element => element.Name.LocalName == "LineString")
                    ? GarminSkipReason.TrackLine
                    : GarminSkipReason.NoTimestamp
            );
            return;
        }

        // The ISO `when` is the time; the 12-hour "Time UTC" text is never
        // read.
        if (
            !DateTimeOffset.TryParseExact(
                when,
                _timeFormats,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal
                    | DateTimeStyles.AdjustToUniversal,
                out DateTimeOffset time
            )
        )
        {
            Skip(skipped, GarminSkipReason.BadTimestamp);
            return;
        }

        Dictionary<string, string> data = DataOf(placemark);
        events.Add(
            new GarminSourceEvent(KindOf(data.GetValueOrDefault("Event")), time)
        );

        if (
            !string.Equals(
                data.GetValueOrDefault("Valid GPS Fix")?.Trim(),
                "True",
                StringComparison.OrdinalIgnoreCase
            )
        )
        {
            Skip(skipped, GarminSkipReason.InvalidGpsFix);
            return;
        }

        string? id = data.GetValueOrDefault("Id")?.Trim();
        if (string.IsNullOrEmpty(id))
        {
            Skip(skipped, GarminSkipReason.MissingId);
            return;
        }

        string? coordinates = Child(
            Child(placemark, "Point"),
            "coordinates"
        )?.Value;
        if (
            !TryParseCoordinates(
                coordinates,
                out double latitude,
                out double longitude
            )
        )
        {
            Skip(skipped, GarminSkipReason.BadCoordinates);
            return;
        }

        if (latitude is < -90 or > 90 || longitude is < -180 or > 180)
        {
            Skip(skipped, GarminSkipReason.CoordinatesOutOfRange);
            return;
        }

        Quantity altitude = ParseQuantity(
            data.GetValueOrDefault("Elevation"),
            ElevationPattern()
        );
        Quantity speed = ParseQuantity(
            data.GetValueOrDefault("Velocity"),
            VelocityPattern()
        );
        Quantity course = ParseQuantity(
            data.GetValueOrDefault("Course"),
            CoursePattern()
        );
        if (
            altitude.IsBad
            || speed.IsBad
            || course.IsBad
            || speed.Value is < 0
            || course.Value is < 0 or > 360
        )
        {
            Skip(skipped, GarminSkipReason.BadNumber);
            return;
        }

        if (!seenIds.Add(id))
        {
            Skip(skipped, GarminSkipReason.DuplicateInFile);
            return;
        }

        gpsFixes.Add(
            new GpsFix(
                options.VesselId,
                options.Source,
                options.SourceKind,
                id,
                time,
                latitude,
                longitude,
                Valid: true
            )
            {
                AltitudeM = altitude.Value,
                SogMps = speed.Value * KilometresPerHourToMetresPerSecond,
                CogDegTrue = course.Value,
            }
        );
    }

    // Only the few fields we use are copied out, so the device id and message
    // text never leave the XML.
    private static Dictionary<string, string> DataOf(XElement placemark)
    {
        Dictionary<string, string> data = new(StringComparer.Ordinal);
        foreach (
            XElement? item in placemark
                .Descendants()
                .Where(element => element.Name.LocalName == "Data")
        )
        {
            string? name = (string?)item.Attribute("name");
            if (
                name is not null
                && _wantedData.Contains(name)
                && Child(item, "value") is { } value
            )
            {
                data.TryAdd(name, value.Value);
            }
        }

        return data;
    }

    private static XElement? Child(XElement? parent, string localName) =>
        parent
            ?.Elements()
            .FirstOrDefault(element => element.Name.LocalName == localName);

    private static void Skip(
        Dictionary<GarminSkipReason, int> skipped,
        GarminSkipReason reason
    ) => skipped[reason] = skipped.GetValueOrDefault(reason) + 1;

    // KML order is lon,lat[,alt].
    private static bool TryParseCoordinates(
        string? text,
        out double latitude,
        out double longitude
    )
    {
        latitude = longitude = 0;
        string[]? parts = text?.Trim().Split(',');
        return parts is { Length: >= 2 }
            && double.TryParse(
                parts[0],
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out longitude
            )
            && double.TryParse(
                parts[1],
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out latitude
            )
            && double.IsFinite(longitude)
            && double.IsFinite(latitude);
    }

    private readonly record struct Quantity(double? Value, bool IsBad);

    // Absent or empty is fine (null); anything else must be a finite number
    // with exactly the expected unit.
    private static Quantity ParseQuantity(string? text, Regex pattern)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return new Quantity(null, IsBad: false);
        }

        Match match = pattern.Match(text.Trim());
        return
            match.Success
            && double.TryParse(
                match.Groups["n"].Value,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out double number
            )
            && double.IsFinite(number)
            ? new Quantity(number, IsBad: false)
            : new Quantity(null, IsBad: true);
    }

    private static GarminEventKind KindOf(string? text)
    {
        string name = text?.Trim() ?? string.Empty;
        return name switch
        {
            _ when name.StartsWith(
                    "Tracking message",
                    StringComparison.OrdinalIgnoreCase
                ) => GarminEventKind.TrackingMessage,
            _ when name.StartsWith(
                    "Tracking interval",
                    StringComparison.OrdinalIgnoreCase
                ) => GarminEventKind.TrackingInterval,
            _ when name.StartsWith(
                    "Tracking turned on",
                    StringComparison.OrdinalIgnoreCase
                ) => GarminEventKind.TrackingTurnedOn,
            _ when name.StartsWith(
                    "Tracking turned off",
                    StringComparison.OrdinalIgnoreCase
                ) => GarminEventKind.TrackingTurnedOff,
            _ when name.StartsWith(
                    "Location received",
                    StringComparison.OrdinalIgnoreCase
                ) => GarminEventKind.LocationReceived,
            _ when name.StartsWith(
                    "Quick Text",
                    StringComparison.OrdinalIgnoreCase
                ) => GarminEventKind.QuickText,
            _ => GarminEventKind.Other,
        };
    }

    [GeneratedRegex(
        @"^(?<n>-?\d+(?:\.\d+)?)\s*m(?:\s+from\s+MSL)?$",
        RegexOptions.CultureInvariant
    )]
    private static partial Regex ElevationPattern();

    [GeneratedRegex(
        @"^(?<n>-?\d+(?:\.\d+)?)\s*km/h$",
        RegexOptions.CultureInvariant
    )]
    private static partial Regex VelocityPattern();

    [GeneratedRegex(
        @"^(?<n>-?\d+(?:\.\d+)?)\s*°\s*True$",
        RegexOptions.CultureInvariant
    )]
    private static partial Regex CoursePattern();
}
