/*
 * Module Name
 *
 *      PublicPassagesReviewFacts.cs
 *
 *      The review's findings as tests (F3, F4): a zone is never crossed by a drawn segment or a simplified chord, with no fix
 *      inside it; the hold-back looks at every point of a leg, at the latest leg and at every fix newer than the cutoff,
 *      and ignores fixes dated in the future. Made-up open-ocean positions only.
 */
using System;
using System.Collections.Generic;
using System.Linq;
using NashaLib.Common;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public class PublicPassagesReviewFacts
{
    private static readonly DateTimeOffset _t0 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset _since = new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset _farFuture = new(2030, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static int _id;

    private static PositionFix Fix(DateTimeOffset time, double lat, double lon) =>
        new(Vessels.Nasha, "sample", FixSourceKind.Import, $"r{++_id}", time, lat, lon, true);

    // Hourly fixes along a line of constant latitude.
    private static List<PositionFix> Row(DateTimeOffset start, double lat, params double[] lons) =>
        [.. lons.Select((lon, stepIdx) => Fix(start.AddHours(stepIdx), lat, lon))];

    // A leg far from everything else, to be the latest.
    private static List<PositionFix> Far(DateTimeOffset start) => Row(start, 20, 100, 100.05, 100.1);

    private static PublicPassagesResult Build(IReadOnlyList<PositionFix> fixes, DateTimeOffset? cutoff = null, DateTimeOffset? now = null, params PrivacyZoneArea[] zones) =>
        PublicPassagesBuilder.Build(new PublicPassagesRequest(fixes, _since, cutoff ?? _farFuture) { Now = now, Zones = zones });

    private static void AssertNoSegmentTouches(PublicPassagesResult result, PrivacyZoneArea zone)
    {
        foreach (var passage in result.Passages)
        {
            for (var pointIdx = 0; pointIdx < passage.Points.Count; pointIdx++)
            {
                var point = passage.Points[pointIdx];
                Assert.True(TrackSimplifier.DistanceMetres(point.Latitude, point.Longitude, zone.Latitude, zone.Longitude) > zone.RadiusNm * 1852);
                if (pointIdx > 0)
                {
                    var previous = passage.Points[pointIdx - 1];
                    Assert.True(
                        ArcDistance.ToPointMetres(previous.Latitude, previous.Longitude, point.Latitude, point.Longitude, zone.Latitude, zone.Longitude) > zone.RadiusNm * 1852,
                        "a drawn segment touches the zone");
                }
            }
        }
    }

    // ---- F3: segments and chords ----

    [Fact]
    public void AZoneBetweenTwoFixesWithNoneInsideIsNotDrawnThrough()
    {
        // 1 nm zone; fixes 4 nm either side of its centre (0.0667 degrees at the equator), 5 hours apart: under the 6 h gap.
        var zone = new PrivacyZoneArea(0, -30, 1);
        var west = Row(_t0, 0, -30.1333, -30.0667);
        var east = Row(_t0.AddHours(6), 0, -29.9333, -29.8667);

        var result = Build([.. west, .. east, .. Far(_t0.AddDays(5))], zones: zone);

        Assert.Equal(2, result.Passages.Count);
        Assert.True(result.ZoneSegmentSplits >= 1);
        Assert.Equal(0, result.ZoneFixesRemoved);
        AssertNoSegmentTouches(result, zone);
    }

    [Fact]
    public void ASimplifiedChordThatWouldCrossAnEdgeHuggingTrackIsCut()
    {
        // Points every 20 degrees on a circle 0.105 nm from a 0.1 nm zone's centre: no original segment reaches the zone,
        // but dropping every other point (they are within 20 m of the chord) would draw chords through it.
        var zone = new PrivacyZoneArea(0, -30, 0.1);
        const double RadiusDeg = 0.105 / 60;
        var arc = Enumerable.Range(0, 10)
            .Select(stepIdx => Fix(_t0.AddMinutes(stepIdx * 10), RadiusDeg * Math.Sin(stepIdx * 20 * Math.PI / 180), -30 + RadiusDeg * Math.Cos(stepIdx * 20 * Math.PI / 180)))
            .ToList();

        var result = Build([.. arc, .. Far(_t0.AddDays(5))], zones: zone);

        Assert.NotEmpty(result.Passages);
        Assert.True(result.ZoneSegmentSplits >= 1, "the simplified chord was not cut");
        AssertNoSegmentTouches(result, zone);
    }

    [Fact]
    public void ASegmentAcrossTheAntimeridianThroughAZoneIsCut()
    {
        var zone = new PrivacyZoneArea(0, 179.99, 5);
        var legFixes = new List<PositionFix> { Fix(_t0, 0, 179.9), Fix(_t0.AddHours(1), 0, -179.9) };

        var result = Build([.. legFixes, .. Far(_t0.AddDays(5))], zones: zone);

        Assert.Empty(result.Passages);
        Assert.Equal(1, result.ZoneSegmentSplits);
    }

    [Fact]
    public void ArcDistanceIsRightAcrossTheAntimeridianAndOverAPole()
    {
        Assert.InRange(ArcDistance.ToPointMetres(0, 179.9, 0, -179.9, 0, 180), 0, 1);
        Assert.InRange(ArcDistance.ToPointMetres(0, 179.9, 0, -179.9, 0.1, 180), 6 * 1852 - 20, 6 * 1852 + 20);
        // Over the pole: the arc from 89 north on one meridian to 89 north on the opposite one passes through the pole.
        Assert.InRange(ArcDistance.ToPointMetres(89, 0, 89, 180, 90, 0), 0, 1);
        Assert.InRange(ArcDistance.ToPointMetres(89, 0, 89, 180, 89.9, 90), 6 * 1852 - 20, 6 * 1852 + 20);
        // Past the ends, the nearest end counts.
        Assert.InRange(ArcDistance.ToPointMetres(0, 0, 0, 1, 0, 3), 120 * 1852 - 300, 120 * 1852 + 300);
        // Two identical ends are a point.
        Assert.InRange(ArcDistance.ToPointMetres(0, 0, 0, 0, 1, 0), 60 * 1852 - 150, 60 * 1852 + 150);
    }

    [Fact]
    public void AZoneAtThePoleCutsAPieceCrossingIt()
    {
        var zone = new PrivacyZoneArea(90, 0, 10);
        var legFixes = new List<PositionFix> { Fix(_t0, 89, 0), Fix(_t0.AddHours(1), 89, 180) };

        var result = Build([.. legFixes, .. Far(_t0.AddDays(5))], zones: zone);

        Assert.Empty(result.Passages);
        Assert.Equal(1, result.ZoneSegmentSplits);
    }

    [Fact]
    public void TheSmallestAndLargestZonesWork()
    {
        var tiny = new PrivacyZoneArea(0, -30, 0.1);
        var onTheCentre = Row(_t0, 0, -30.1, -30.0, -29.9);
        var small = Build([.. onTheCentre, .. Far(_t0.AddDays(5))], zones: tiny);
        var huge = new PrivacyZoneArea(0, -30, 500);
        // Lons -40 to -20 are about 600 nm either side of the centre at the equator; -30.5 to -29.5 are within 30 nm.
        var wide = Row(_t0, 0, -40, -39.95, -30.5, -29.5, -20.05, -20);

        var big = Build([.. wide, .. Far(_t0.AddDays(5))], zones: huge);

        Assert.Equal(1, small.ZoneFixesRemoved);
        Assert.Equal(2, big.Passages.Count);
        Assert.Equal(2, big.ZoneFixesRemoved);
        AssertNoSegmentTouches(big, huge);
    }

    // ---- F4: the hold-back ----

    [Fact]
    public void ALoneFutureDatedFixIsIgnoredAndCannotHoldBackALeg()
    {
        var old = Row(_t0, 0, -30, -29.95, -29.9);
        var latest = Far(_t0.AddDays(2));
        var future = Fix(_t0.AddDays(3).AddHours(20), 0, -29.85);
        var now = _t0.AddDays(3);

        var ignored = Build([.. old, .. latest, future], now: now);
        var trusted = Build([.. old, .. latest, future]);

        Assert.Single(ignored.Passages);
        Assert.Equal(1, ignored.IgnoredFutureFixes);
        Assert.Empty(trusted.Passages);
    }

    [Fact]
    public void AFixSlightlyAheadOfTheClockIsStillTrusted()
    {
        var old = Row(_t0, 0, -30, -29.95, -29.9);
        var near = Fix(_t0.AddDays(3).AddMinutes(5), 0, -29.85);
        var now = _t0.AddDays(3);

        var result = Build([.. old, .. Far(_t0.AddDays(2)), near], now: now);

        Assert.Equal(0, result.IgnoredFutureFixes);
        Assert.Empty(result.Passages);
    }

    [Fact]
    public void ALoneGlitchAsTheNewestFixDoesNotMoveTheReferenceAwayFromTheLatestLeg()
    {
        // The newest fix is a glitch half a world away; the real latest leg is next to the old leg and still holds it back.
        var old = Row(_t0, 0, -30, -29.95, -29.9);
        var latest = Row(_t0.AddDays(2), 0.1, -29.85, -29.8);
        var glitch = Fix(_t0.AddDays(3), 40, 120);

        var result = Build([.. old, .. latest, glitch], now: _t0.AddDays(3).AddHours(1));

        Assert.Empty(result.Passages);
    }

    [Fact]
    public void ALegWhoseStartIsNearTheLatestLegIsHeldBack()
    {
        // Leg A starts where the latest leg now is, and sails off; its end is far from everything.
        var a = Row(_t0, 0, -30, -29, -28, -27);
        var latest = Row(_t0.AddDays(2), 0.02, -30.05, -30.02);

        var result = Build([.. a, .. latest]);

        Assert.Empty(result.Passages);
        Assert.Equal(1, result.WithheldNearLatestFix);
    }

    [Fact]
    public void ALegWhoseMiddleNearlyTouchesTheLatestLegIsHeldBack()
    {
        // Start and end are far from the latest leg; one fix in the middle is within the hold-back.
        var a = Row(_t0, 0, -33, -30.02, -27);
        var latest = Row(_t0.AddDays(2), 0.02, -30.1, -30.0);

        var result = Build([.. a, .. latest]);

        Assert.Empty(result.Passages);
    }

    [Fact]
    public void ALegNearAnyFixNewerThanTheCutoffIsHeldBackEvenInAnotherLeg()
    {
        var a = Row(_t0, 0, -30, -29.95, -29.9);
        var recent = Row(_t0.AddDays(1), 0.05, -29.85, -29.8);
        var latest = Far(_t0.AddDays(3));

        var result = Build([.. a, .. recent, .. latest], cutoff: _t0.AddDays(1).AddHours(-1));

        Assert.Empty(result.Passages);
        Assert.Equal(1, result.WithheldTooRecent);
    }

    [Fact]
    public void ALegFarFromEveryReferenceStaysPublic()
    {
        var a = Row(_t0, 0, -30, -29.95, -29.9);

        var result = Build([.. a, .. Far(_t0.AddDays(3))], now: _t0.AddDays(4));

        Assert.Single(result.Passages);
    }
}
