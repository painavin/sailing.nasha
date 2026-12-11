/*
 * Module Name
 *
 *      ZoneClipperFacts.cs
 *
 * Abstract
 *
 *      The geometry that cuts privacy zones out of a line (S4): a chord with both ends outside that crosses a zone, one that
 *      starts inside, a piece that ends exactly on the edge, a zone centred on a vertex, overlapping zones, the antimeridian
 *      and a pole, the smallest and largest radius, the edge vertex on the circle within one metre, times interpolated
 *      linearly, clipping twice changing nothing, and a seeded random check that no output touches a zone. Made-up positions.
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

public class ZoneClipperFacts
{
    private static readonly DateTimeOffset _t0 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static int _id;

    private static PositionFix Fix(double hours, double lat, double lon) =>
        new(Vessels.Nasha, "sample", FixSourceKind.Import, $"z{++_id}", _t0.AddHours(hours), lat, lon, true);

    private static double ClipRadiusNm(PrivacyZoneArea zone) => zone.RadiusNm + PublicPassagesBuilder.ZoneSegmentMarginNm;

    private static double DistanceNm(PositionFix fix, PrivacyZoneArea zone) =>
        TrackSimplifier.DistanceMetres(fix.Latitude, fix.Longitude, zone.Latitude, zone.Longitude) / 1852;

    private static List<List<PositionFix>> Clip(IReadOnlyList<PositionFix> line, ZoneClipCounts? counts = null, params PrivacyZoneArea[] zones) =>
        ZoneClipper.Clip(line, zones, counts ?? new ZoneClipCounts());

    // The edge vertex is on the circle of radius + margin to within one metre.
    private static void AssertOnTheEdge(PositionFix fix, PrivacyZoneArea zone) =>
        Assert.InRange(DistanceNm(fix, zone) * 1852, ClipRadiusNm(zone) * 1852 - 1, ClipRadiusNm(zone) * 1852 + 1);

    [Fact]
    public void AChordWithBothEndsOutsideThatCrossesTheZoneIsCutAtTheEdgeOnBothSides()
    {
        var zone = new PrivacyZoneArea(0, -30, 5);
        var counts = new ZoneClipCounts();

        var pieces = Clip([Fix(0, 0, -30.5), Fix(10, 0, -29.5)], counts, zone);

        Assert.Equal(2, pieces.Count);
        AssertOnTheEdge(pieces[0][^1], zone);
        AssertOnTheEdge(pieces[1][0], zone);
        Assert.Equal((0, 2), (counts.Removed, counts.Cuts));
        // Linear in time: 30 nm each side of the centre of a 60 nm run in 10 h, the edge at 5.2 nm from it.
        Assert.InRange((pieces[0][^1].Time - _t0).TotalHours, 5 - 5.2 / 6 - 0.001, 5 - 5.2 / 6 + 0.001);
        Assert.InRange((pieces[1][0].Time - _t0).TotalHours, 5 + 5.2 / 6 - 0.001, 5 + 5.2 / 6 + 0.001);
    }

    [Fact]
    public void AChordThatStartsInsideStartsAtTheEdgeAndOneThatEndsInsideEndsThere()
    {
        var zone = new PrivacyZoneArea(0, -30, 5);

        var leaving = Clip([Fix(0, 0, -30), Fix(10, 0, -29)], null, zone);
        var entering = Clip([Fix(0, 0, -31), Fix(10, 0, -30)], null, zone);

        var out1 = Assert.Single(leaving);
        Assert.Equal(2, out1.Count);
        AssertOnTheEdge(out1[0], zone);
        Assert.Equal(-29, out1[1].Longitude);
        var out2 = Assert.Single(entering);
        AssertOnTheEdge(out2[^1], zone);
        Assert.Equal(-31, out2[0].Longitude);
    }

    [Fact]
    public void AVertexOnTheEdgeEndsAPieceAndNothingMoreIsInvented()
    {
        var zone = new PrivacyZoneArea(0, -30, 5);
        var onTheEdge = ClipRadiusNm(zone) * 1852 / (6_371_008.8 * Math.PI / 180);
        var counts = new ZoneClipCounts();

        var pieces = Clip([Fix(0, 0, -30 - 1), Fix(1, 0, -30 - onTheEdge), Fix(2, 0, -30 + 0.01)], counts, zone);

        // The vertex on the edge is kept as the last of a piece; the one inside is dropped and the line ends there.
        var piece = Assert.Single(pieces);
        Assert.Equal(2, piece.Count);
        Assert.Equal(1, counts.Removed);
        Assert.Equal(0, counts.Cuts);
    }

    [Fact]
    public void AZoneCentredOnAVertexRemovesItAndCutsEitherSide()
    {
        var zone = new PrivacyZoneArea(0, -30, 1);

        var pieces = Clip([Fix(0, 0, -30.1), Fix(1, 0, -30), Fix(2, 0, -29.9)], null, zone);

        Assert.Equal(2, pieces.Count);
        Assert.All(pieces.SelectMany(piece => piece), fix => Assert.True(DistanceNm(fix, zone) >= ClipRadiusNm(zone) - 0.001));
    }

    [Fact]
    public void OverlappingZonesAreClippedAsTheirUnionAndNeverJoinedAcross()
    {
        var first = new PrivacyZoneArea(0, -30, 5);
        var second = new PrivacyZoneArea(0, -29.9, 5);

        var pieces = Clip([Fix(0, 0, -30.5), Fix(10, 0, -29.4)], null, first, second);

        Assert.Equal(2, pieces.Count);
        Assert.All(pieces.SelectMany(piece => piece), fix =>
        {
            Assert.True(DistanceNm(fix, first) >= ClipRadiusNm(first) - 0.001);
            Assert.True(DistanceNm(fix, second) >= ClipRadiusNm(second) - 0.001);
        });
    }

    [Fact]
    public void AZoneAcrossTheAntimeridianCutsARunThatPassesOverIt()
    {
        var zone = new PrivacyZoneArea(0, 180, 10);

        var pieces = Clip([Fix(0, 0, 179.5), Fix(6, 0, 179.9), Fix(12, 0, -179.9), Fix(18, 0, -179.5)], null, zone);

        Assert.Equal(2, pieces.Count);
        Assert.All(pieces.SelectMany(piece => piece), fix => Assert.True(DistanceNm(fix, zone) >= ClipRadiusNm(zone) - 0.001));
        AssertOnTheEdge(pieces[0][^1], zone);
        AssertOnTheEdge(pieces[1][0], zone);
    }

    [Fact]
    public void AZoneOnThePoleCutsARunOverItAtTheEdge()
    {
        var zone = new PrivacyZoneArea(90, 0, 5);

        var pieces = Clip([Fix(0, 89, 0), Fix(5, 89, 180)], null, zone);

        Assert.Equal(2, pieces.Count);
        AssertOnTheEdge(pieces[0][^1], zone);
        AssertOnTheEdge(pieces[1][0], zone);
    }

    [Theory]
    [InlineData(0.1)]
    [InlineData(500)]
    public void TheSmallestAndLargestRadiusCutAtTheirEdge(double radiusNm)
    {
        var zone = new PrivacyZoneArea(10, -40, radiusNm);
        var reach = (radiusNm + 40) / 60;

        var pieces = Clip([Fix(0, 10, -40 - reach), Fix(100, 10, -40 + reach)], null, zone);

        Assert.Equal(2, pieces.Count);
        AssertOnTheEdge(pieces[0][^1], zone);
        AssertOnTheEdge(pieces[1][0], zone);
    }

    [Fact]
    public void ALineThatNeverComesNearTheZoneIsReturnedWhole()
    {
        var zone = new PrivacyZoneArea(0, -30, 5);
        var line = new[] { Fix(0, 20, 50), Fix(1, 20.1, 50.1), Fix(2, 20.2, 50.2) };

        var pieces = Clip(line, null, zone);

        Assert.Equal(line, Assert.Single(pieces));
    }

    [Fact]
    public void ClippingAnAlreadyClippedLineChangesNothing()
    {
        var zone = new PrivacyZoneArea(0, -30, 5);
        var once = Clip([Fix(0, 0, -30.5), Fix(10, 0, -29.5), Fix(11, 0.5, -29.4)], null, zone);
        var counts = new ZoneClipCounts();

        var twice = once.SelectMany(piece => Clip(piece, counts, zone)).ToList();

        Assert.False(counts.Touched);
        Assert.Equal(once.Count, twice.Count);
        Assert.Equal(once.SelectMany(piece => piece).Select(fix => fix.Latitude), twice.SelectMany(piece => piece).Select(fix => fix.Latitude));
    }

    [Fact]
    public void AnEdgeVertexCarriesOnlyATimeAndAPositionNoAltitudeSpeedCourseOrRawReference()
    {
        var zone = new PrivacyZoneArea(0, -30, 5);
        var start = Fix(0, 0, -30.5) with { AltitudeM = 12, SogMps = 3, CogDegTrue = 90, RawRef = "raw#1" };

        var edge = Clip([start, Fix(10, 0, -29.5)], null, zone)[0][^1];

        Assert.Null(edge.AltitudeM);
        Assert.Null(edge.SogMps);
        Assert.Null(edge.CogDegTrue);
        Assert.Null(edge.RawRef);
    }

    [Fact]
    public void SeededRandomLinesNeverLeaveAVertexOrARunWithinTheZonesAfterTheFullPublicPipeline()
    {
        var random = new Random(20261211);
        var zones = new[] { new PrivacyZoneArea(0, -30, 5), new PrivacyZoneArea(0.3, -29.8, 8), new PrivacyZoneArea(-0.2, -30.4, 0.1) };
        for (var caseIdx = 0; caseIdx < 300; caseIdx++)
        {
            var legs = new List<PositionFix>();
            var lat = (random.NextDouble() - 0.5) * 2;
            var lon = -30 + (random.NextDouble() - 0.5) * 2;
            for (var stepIdx = 0; stepIdx < 30; stepIdx++)
            {
                lat += (random.NextDouble() - 0.5) * 0.15;
                lon += (random.NextDouble() - 0.5) * 0.15;
                legs.Add(Fix(stepIdx * 0.5, lat, lon));
            }

            var request = new PublicPassagesRequest(
                [new PublicLeg(legs[0].Time, legs[^1].Time, false, legs), new PublicLeg(_t0.AddDays(5), _t0.AddDays(5).AddHours(1), false, [Fix(120, 40, 100), Fix(121, 40, 100.1)])],
                [],
                _t0.AddDays(-1),
                _t0.AddDays(10))
            {
                Zones = zones,
                HoldBackNm = 0,
            };

            var result = PublicPassagesBuilder.Build(request);

            foreach (var passage in result.Passages)
            {
                var points = passage.Points.Select(point => (point.Latitude, point.Longitude)).ToList();
                Assert.True(ZoneClipper.StaysClear(points, zones), $"case {caseIdx} touches a zone");
            }
        }
    }
}
