/*
 * Module Name
 *
 *      GarminKmlFixtures.cs
 *
 * Abstract
 *
 *      Small synthetic Garmin MapShare KML for the tracking tests: the real
 *      structure with invented positions in the open South Indian Ocean and an
 *      invented device id and message text. No real data is ever copied here.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Collections.Generic;
using System.Text;

namespace NashaLib.Tests;

internal static class GarminKmlFixtures
{
    // The invented device id and message text, which the tests assert never
    // reach an output.
    public const string FakeImei = "355999000111222";

    public const string FakeText = "Synthetic message text nobody wrote";

    public const string FakeLatitudeText = "-41.234567";

    public const string FakeLongitudeText = "83.765432";

    public sealed class Mark
    {
        public string? Id { get; init; } = "1001";

        public string? When { get; init; } = "2025-06-15T22:08:45Z";

        public string Coordinates { get; init; } =
            $"{FakeLongitudeText},{FakeLatitudeText},0";

        public string? ValidGpsFix { get; init; } = "True";

        public string? Velocity { get; init; } = "0.0 km/h";

        public string? Course { get; init; } = "0.00 ° True";

        public string? Elevation { get; init; } = "51.08 m from MSL";

        public string? Event { get; init; } = "Tracking message received.";

        // A decoy that disagrees with `when`, to show the 12-hour text is never
        // used.
        public string TimeUtcText { get; init; } = "1/2/2000 1:02:03 AM";
    }

    public static string Placemark(Mark mark)
    {
        StringBuilder builder = new("<Placemark><visibility>1</visibility>");
        if (mark.When is not null)
        {
            builder.Append($"<TimeStamp><when>{mark.When}</when></TimeStamp>");
        }

        builder.Append("<ExtendedData>");
        void Data(string name, string? value)
        {
            if (value is not null)
            {
                builder.Append(
                    $"<Data name=\"{name}\"><value>{value}</value></Data>"
                );
            }
        }

        Data("Id", mark.Id);
        Data("Time UTC", mark.TimeUtcText);
        Data("Name", "Synthetic Name");
        Data("IMEI", FakeImei);
        Data("Velocity", mark.Velocity);
        Data("Course", mark.Course);
        Data("Elevation", mark.Elevation);
        Data("Valid GPS Fix", mark.ValidGpsFix);
        Data("Text", FakeText);
        Data("Event", mark.Event);
        builder.Append(
            $"</ExtendedData><Point><coordinates>{mark.Coordinates}</coordinates></Point></Placemark>"
        );
        return builder.ToString();
    }

    // The final placemark Garmin adds: the whole track as a LineString, with no
    // timestamp.
    public const string TrackLine =
        "<Placemark><name>Track</name><LineString><coordinates>83.7,-41.2,0 83.8,-41.3,0</coordinates></LineString></Placemark>";

    public static string Kml(
        IEnumerable<string> placemarks,
        bool namespaced = true
    ) =>
        $"<?xml version=\"1.0\" encoding=\"UTF-8\"?><kml{(namespaced ? " xmlns=\"http://www.opengis.net/kml/2.2\"" : string.Empty)}><Document><name>Synthetic</name>"
        + string.Concat(placemarks)
        + "</Document></kml>";
}
