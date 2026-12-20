/*
 * Module Name
 *
 *      SyntheticTrack.cs
 *
 * Abstract
 *
 *      Tests: the synthetic track helper.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// Builds synthetic position logs for the leg and stay splitter tests: made-up
// positions near 1N 30W, never a real place.
using System;
using System.Collections.Generic;
using System.Globalization;
using NashaLib.Common;
using NashaLib.Tracking;

namespace NashaLib.Tests;

internal sealed class SyntheticTrack
{
    private const double MetresPerDegree = 111_195;

    public static readonly DateTimeOffset Origin = new(
        2030,
        1,
        1,
        12,
        0,
        0,
        TimeSpan.Zero
    );

    private int _next;

    public SyntheticTrack(bool withSog = true, double longitude = -30.0)
    {
        WithSog = withSog;
        Longitude = longitude;
    }

    public bool WithSog { get; }

    public double Longitude { get; }

    public DateTimeOffset Now { get; private set; } = Origin;

    public double NorthM { get; private set; }

    public double EastM { get; private set; }

    public List<GpsFix> GpsFixes { get; } = [];

    // The first GPS fix, at the current place and time.
    public SyntheticTrack Start()
    {
        Add(0);
        return this;
    }

    // GPS fixes every stepMinutes for the given minutes, wobbling wobbleM east
    // and west of where the boat sat.
    public SyntheticTrack Stay(
        int minutes,
        int stepMinutes = 5,
        double wobbleM = 20,
        double? sogKn = 0
    )
    {
        double baseEast = EastM;
        for (
            int elapsed = stepMinutes;
            elapsed <= minutes;
            elapsed += stepMinutes
        )
        {
            Now += TimeSpan.FromMinutes(stepMinutes);
            EastM = baseEast + (elapsed / stepMinutes % 2 == 0 ? 0 : wobbleM);
            Add(sogKn);
        }

        EastM = baseEast;
        return this;
    }

    // Moves north (or east) at the given speed.
    public SyntheticTrack Sail(
        int minutes,
        double knots = 5,
        int stepMinutes = 5,
        bool east = false
    )
    {
        for (
            int elapsed = stepMinutes;
            elapsed <= minutes;
            elapsed += stepMinutes
        )
        {
            Now += TimeSpan.FromMinutes(stepMinutes);
            double metres = knots * 1852.0 / 3600 * stepMinutes * 60;
            if (east)
            {
                EastM += metres;
            }
            else
            {
                NorthM += metres;
            }

            Add(knots);
        }

        return this;
    }

    // Nothing recorded for this long (the device was off or out of range).
    public SyntheticTrack Silence(TimeSpan span, double moveNorthM = 0)
    {
        Now += span;
        NorthM += moveNorthM;
        return this;
    }

    // One GPS fix at the current place after a pause, with the speed given.
    public SyntheticTrack Ping(
        TimeSpan after,
        double? sogKn = 0,
        double offNorthM = 0,
        double offEastM = 0
    )
    {
        Now += after;
        GpsFixes.Add(Make(NorthM + offNorthM, EastM + offEastM, sogKn));
        return this;
    }

    public GpsFix Make(double northM, double eastM, double? sogKn) =>
        new(
            Vessels.Nasha,
            "inreach-1",
            GpsFixSourceKind.Import,
            (_next++).ToString(CultureInfo.InvariantCulture),
            Now,
            1.0 + northM / MetresPerDegree,
            WrapLongitude(
                Longitude
                    + eastM / (MetresPerDegree * Math.Cos(1.0 * Math.PI / 180))
            ),
            true
        )
        {
            SogMps = WithSog && sogKn is { } kn ? kn * 1852.0 / 3600 : null,
        };

    private static double WrapLongitude(double degrees) =>
        degrees > 180 ? degrees - 360
        : degrees < -180 ? degrees + 360
        : degrees;

    private void Add(double? sogKn) => GpsFixes.Add(Make(NorthM, EastM, sogKn));
}
