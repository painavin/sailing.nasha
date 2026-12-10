/*
 * Module Name
 *
 *      TrackLegsFacts.cs
 *
 * Abstract
 *
 *      GapLegDetector and TrackSimplifier: where legs are cut, the threshold edge, clock jumps, and what simplifying keeps.
 *      Every coordinate is made-up sample data in the open ocean.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using NashaLib.Common;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public class TrackLegsFacts
{
    private static readonly DateTimeOffset _start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public static PositionFix Fix(int minutes, double lat = 1.0, double lon = -30.0, bool valid = true) =>
        new(Vessels.Nasha, "sample", FixSourceKind.Import, $"f{minutes}-{lat}-{lon}", _start.AddMinutes(minutes), lat, lon, valid);

    [Fact]
    public void NoFixesIsNoLegs() => Assert.Empty(GapLegDetector.Split([], TimeSpan.FromHours(6)));

    [Fact]
    public void AGapOverTheLimitCutsALegAndAGapExactlyAtItDoesNot()
    {
        var atLimit = GapLegDetector.Split([Fix(0), Fix(360), Fix(361)], TimeSpan.FromHours(6));
        var overLimit = GapLegDetector.Split([Fix(0), Fix(361), Fix(362)], TimeSpan.FromHours(6));

        Assert.Single(atLimit);
        Assert.Equal([1, 2], overLimit.Select(leg => leg.Count));
    }

    [Fact]
    public void InvalidFixesAreSkippedAndDoNotBridgeAGap()
    {
        var legs = GapLegDetector.Split([Fix(0), Fix(200, valid: false), Fix(400)], TimeSpan.FromHours(4));

        Assert.Equal(2, legs.Count);
    }

    [Fact]
    public void AFixOlderThanItsNeighbourStaysInTheLeg()
    {
        var legs = GapLegDetector.Split([Fix(100), Fix(50), Fix(120)], TimeSpan.FromHours(2));

        Assert.Single(legs);
        Assert.Equal(3, legs[0].Count);
    }

    [Fact]
    public void ANonPositiveGapIsABug()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => GapLegDetector.Split([Fix(0)], TimeSpan.Zero));
    }

    [Fact]
    public void ASimplifiedTrackKeepsItsEndsAndItsCorners()
    {
        // A straight run east, then a turn north: only the corner is worth keeping.
        var track = new List<PositionFix>();
        for (var step = 0; step <= 10; step++)
        {
            track.Add(Fix(step, 1.0, -30.0 + step * 0.01));
        }

        for (var step = 1; step <= 10; step++)
        {
            track.Add(Fix(10 + step, 1.0 + step * 0.01, -29.9));
        }

        var kept = TrackSimplifier.Simplify(track, 50);

        Assert.Equal([track[0], track[10], track[^1]], kept);
    }

    [Fact]
    public void ADropOffTheLineBeyondTheToleranceIsKeptAndWithinItIsNot()
    {
        // 0.001 degrees of latitude is about 111 m off the chord.
        var track = new[] { Fix(0, 1.0, -30.0), Fix(1, 1.001, -29.995), Fix(2, 1.0, -29.99) };

        Assert.Equal(3, TrackSimplifier.Simplify(track, 50).Count);
        Assert.Equal(2, TrackSimplifier.Simplify(track, 200).Count);
    }

    [Fact]
    public void ZeroToleranceKeepsEveryBend()
    {
        var track = new[] { Fix(0, 1.0, -30.0), Fix(1, 1.0001, -29.995), Fix(2, 1.0, -29.99) };

        Assert.Equal(3, TrackSimplifier.Simplify(track, 0).Count);
    }

    [Fact]
    public void ShortAndRepeatedPointsSurvive()
    {
        Assert.Empty(TrackSimplifier.Simplify([], 10));
        Assert.Single(TrackSimplifier.Simplify([Fix(0)], 10));
        Assert.Equal(2, TrackSimplifier.Simplify([Fix(0), Fix(1)], 10).Count);
        // A track that returns to its start has a zero-length chord.
        Assert.Equal(3, TrackSimplifier.Simplify([Fix(0, 1.0, -30.0), Fix(1, 1.01, -30.0), Fix(2, 1.0, -30.0)], 10).Count);
    }

    [Fact]
    public void ALongTrackDoesNotOverflowTheStack()
    {
        var track = Enumerable.Range(0, 50_000).Select(step => Fix(step, 1.0 + Math.Sin(step) * 0.0001, -30.0 + step * 0.00001)).ToList();

        Assert.True(TrackSimplifier.Simplify(track, 1).Count > 2);
    }

    [Fact]
    public void ATrackOverTheAntimeridianIsNotTreatedAsAroundTheWorld()
    {
        var track = new[] { Fix(0, 1.0, 179.99), Fix(1, 1.0, -180.0), Fix(2, 1.0, -179.99) };

        Assert.Equal(2, TrackSimplifier.Simplify(track, 10).Count);
    }

    [Fact]
    public void ADegreeOfLatitudeIsAbout111Km()
    {
        var metres = TrackSimplifier.DistanceMetres(Fix(0, 1.0, -30.0), Fix(1, 2.0, -30.0));

        Assert.InRange(metres, 110_500, 111_800);
        Assert.Equal(0, TrackSimplifier.LengthMetres([Fix(0)]));
    }

    [Fact]
    public void ANegativeToleranceIsABug()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => TrackSimplifier.Simplify([Fix(0)], -1));
    }
}
