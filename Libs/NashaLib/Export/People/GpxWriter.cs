/*
 * Module Name
 *
 *      GpxWriter.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 6
 *
 * Abstract
 *
 *      One GPX 1.1 track for a Leg: a point for each GPS fix, with its time
 *      and position. No extensions.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Xml;

namespace NashaLib.Export;

internal readonly record struct TrackPoint(
    long TimeMs,
    double Latitude,
    double Longitude
);

internal static class GpxWriter
{
    public const string Namespace = "http://www.topografix.com/GPX/1/1";

    public static byte[] Write(string name, IReadOnlyList<TrackPoint> points)
    {
        XmlWriterSettings settings = new()
        {
            Indent = true,
            IndentChars = "  ",
            NewLineChars = "\n",
            Encoding = new UTF8Encoding(false),
        };
        using System.IO.MemoryStream buffer = new();
        using (XmlWriter xml = XmlWriter.Create(buffer, settings))
        {
            xml.WriteStartDocument();
            xml.WriteStartElement("gpx", Namespace);
            xml.WriteAttributeString("version", "1.1");
            xml.WriteAttributeString("creator", "SV Nasha export");
            xml.WriteStartElement("trk");
            xml.WriteElementString("name", name);
            xml.WriteStartElement("trkseg");
            foreach (TrackPoint point in points)
            {
                xml.WriteStartElement("trkpt");
                xml.WriteAttributeString("lat", Number(point.Latitude));
                xml.WriteAttributeString("lon", Number(point.Longitude));
                xml.WriteElementString("time", PeopleFiles.IsoMs(point.TimeMs));
                xml.WriteEndElement();
            }

            xml.WriteEndElement();
            xml.WriteEndElement();
            xml.WriteEndElement();
            xml.WriteEndDocument();
        }

        return buffer.ToArray();
    }

    private static string Number(double value) =>
        value.ToString("0.#########", CultureInfo.InvariantCulture);
}
