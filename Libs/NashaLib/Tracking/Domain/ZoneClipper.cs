/*
 * Module Name
 *
 *      ZoneClipper.cs
 *
 * Abstract
 *
 *      Trims privacy zones (S4) out of a line by geometry: a vertex inside a zone is dropped, and a straight run that
 *      crosses one is cut at the circle's edge by a great-circle intersection (a synthetic vertex on the edge, its time
 *      interpolated linearly). The circle is the zone's radius plus ZoneSegmentMarginNm. Never joins across a zone, never
 *      jitters. Pure, and works on unit vectors so the antimeridian and the poles need no special case.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;

namespace NashaLib.Tracking;

// What a clip did, as counts only.
internal sealed class ZoneClipCounts
{
    public int Removed { get; set; }

    public int Cuts { get; set; }

    public int Dropped { get; set; }

    public bool Touched => Removed > 0 || Cuts > 0 || Dropped > 0;
}

internal static class ZoneClipper
{
    // A vertex within this angle of the edge counts as outside, so a vertex the clipper put on the edge stays outside when the
    // line is clipped again (about 6 mm).
    private const double EdgeToleranceRad = 1e-9;

    // A run inside a zone for less than this angle (about 6 micrometres) is the edge touching, not a crossing.
    private const double SliverRad = 1e-12;

    private const double Tiny = 1e-12;

    // The check on the finished, rounded line is looser than the cut by this much, so the clipper's own edge points and the
    // rounding to about 11 m pass it and anything that really came inside does not.
    public const double VerifyMarginNm = 0.1;

    public static double ClipRadiusM(PrivacyZoneArea zone) =>
        (zone.RadiusNm + PublicPassagesBuilder.ZoneSegmentMarginNm) * LifetimeStatsCalculator.MetresPerNauticalMile;

    // Pieces of two or more points, in order. A piece of one point is dropped and counted.
    public static List<List<PositionFix>> Clip(IReadOnlyList<PositionFix> line, IReadOnlyList<PrivacyZoneArea> zones, ZoneClipCounts counts)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(zones);
        ArgumentNullException.ThrowIfNull(counts);

        var pieces = new List<List<PositionFix>> { new(line) };
        foreach (var zone in zones)
        {
            var next = new List<List<PositionFix>>();
            foreach (var piece in pieces)
            {
                next.AddRange(ClipOne(piece, zone, counts));
            }

            pieces = next;
        }

        return pieces;
    }

    // True when no point and no straight run of the line is within the zones' radius plus the verify margin.
    public static bool StaysClear(IReadOnlyList<(double Latitude, double Longitude)> points, IReadOnlyList<PrivacyZoneArea> zones)
    {
        ArgumentNullException.ThrowIfNull(points);
        ArgumentNullException.ThrowIfNull(zones);

        foreach (var zone in zones)
        {
            var limitM = (zone.RadiusNm + VerifyMarginNm) * LifetimeStatsCalculator.MetresPerNauticalMile;
            for (var pointIdx = 0; pointIdx < points.Count; pointIdx++)
            {
                var point = points[pointIdx];
                if (TrackSimplifier.DistanceMetres(point.Latitude, point.Longitude, zone.Latitude, zone.Longitude) <= limitM)
                {
                    return false;
                }

                if (pointIdx > 0)
                {
                    var origin = points[pointIdx - 1];
                    if (ArcDistance.ToPointMetres(origin.Latitude, origin.Longitude, point.Latitude, point.Longitude, zone.Latitude, zone.Longitude) <= limitM)
                    {
                        return false;
                    }
                }
            }
        }

        return true;
    }

    private static List<List<PositionFix>> ClipOne(IReadOnlyList<PositionFix> line, PrivacyZoneArea zone, ZoneClipCounts counts)
    {
        var centre = ArcDistance.Unit(zone.Latitude, zone.Longitude);
        var rho = ClipRadiusM(zone) / ArcDistance.EarthRadiusM;
        var pieces = new List<List<PositionFix>>();
        var current = new List<PositionFix>();
        void Close()
        {
            if (current.Count >= 2)
            {
                pieces.Add(current);
            }
            else if (current.Count == 1)
            {
                counts.Dropped++;
            }

            current = [];
        }

        PositionFix? previous = null;
        var previousVec = (X: 0.0, Y: 0.0, Z: 0.0);
        var previousInside = false;
        foreach (var fix in line)
        {
            var vec = ArcDistance.Unit(fix.Latitude, fix.Longitude);
            var inside = ArcDistance.Angle(centre, vec) <= rho - EdgeToleranceRad;
            if (inside)
            {
                counts.Removed++;
            }

            if (previous is null)
            {
                if (!inside)
                {
                    current.Add(fix);
                }
            }
            else
            {
                var run = Cross(previousVec, vec, centre, rho);
                if (!previousInside)
                {
                    if (run is { } entering)
                    {
                        if (entering.Lo > EdgeToleranceRad)
                        {
                            current.Add(entering.At(previous, fix, entering.Lo));
                            counts.Cuts++;
                        }

                        Close();
                    }
                    else if (inside)
                    {
                        // The end is inside but no crossing was found (a rounding case): cut at the last point outside.
                        Close();
                    }
                }

                if (!inside)
                {
                    if ((previousInside || run is not null) && run is { } leaving && leaving.Hi < leaving.Theta - EdgeToleranceRad)
                    {
                        current.Add(leaving.At(previous, fix, leaving.Hi));
                        counts.Cuts++;
                    }

                    current.Add(fix);
                }
            }

            previous = fix;
            previousVec = vec;
            previousInside = inside;
        }

        Close();
        return pieces;
    }

    // The stretch of the arc a to b strictly inside the circle of angular radius rho about c, or null when there is none.
    private static ArcCrossing? Cross((double X, double Y, double Z) a, (double X, double Y, double Z) b, (double X, double Y, double Z) c, double rho)
    {
        var normal = ArcDistance.Cross(a, b);
        var length = ArcDistance.Length(normal);
        if (length < Tiny)
        {
            return null;
        }

        var theta = Math.Atan2(length, ArcDistance.Dot(a, b));
        var towardB = ArcDistance.Cross(ArcDistance.Scale(normal, 1 / length), a);
        var alongA = ArcDistance.Dot(c, a);
        var alongB = ArcDistance.Dot(c, towardB);
        var reach = Math.Sqrt(alongA * alongA + alongB * alongB);
        var cosRho = Math.Cos(rho);
        if (reach <= cosRho)
        {
            return null;
        }

        // On the arc's great circle the points within rho of c are those whose angle is within `half` of `centreAngle`.
        var centreAngle = Math.Atan2(alongB, alongA);
        var half = Math.Acos(Math.Min(1, cosRho / reach));
        foreach (var turn in new[] { -2 * Math.PI, 0, 2 * Math.PI })
        {
            var lo = Math.Max(0, centreAngle - half + turn);
            var hi = Math.Min(theta, centreAngle + half + turn);
            if (hi - lo > SliverRad)
            {
                return new ArcCrossing(lo, hi, theta, a, towardB);
            }
        }

        return null;
    }

    private readonly record struct ArcCrossing(double Lo, double Hi, double Theta, (double X, double Y, double Z) A, (double X, double Y, double Z) TowardB)
    {
        // The vertex on the arc `angle` radians from the start, carrying the position and a time and nothing else of the fixes.
        public PositionFix At(PositionFix start, PositionFix end, double angle)
        {
            var point = ArcDistance.ToLatLon(
                (A.X * Math.Cos(angle) + TowardB.X * Math.Sin(angle),
                 A.Y * Math.Cos(angle) + TowardB.Y * Math.Sin(angle),
                 A.Z * Math.Cos(angle) + TowardB.Z * Math.Sin(angle)));
            var elapsed = TimeSpan.FromTicks((long)Math.Round((end.Time - start.Time).Ticks * (angle / Theta)));
            return start with
            {
                SourceFixId = "zone-edge",
                Time = start.Time + elapsed,
                Latitude = point.Latitude,
                Longitude = point.Longitude,
                AltitudeM = null,
                SogMps = null,
                CogDegTrue = null,
                RawRef = null,
            };
        }
    }
}
