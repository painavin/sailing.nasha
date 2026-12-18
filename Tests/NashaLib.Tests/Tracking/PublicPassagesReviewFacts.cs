/*
 * Module Name
 *
 *      PublicPassagesReviewFacts.cs
 *
 *      The review's findings as tests: a zone is never crossed by a drawn
 *      segment or a simplified chord, with no GPS fix inside it; the hold-back
 *      looks at every point of a leg, at the latest leg and at every GPS fix
 *      newer than the cutoff, and ignores GPS fixes dated in the future.
 *      Made-up open-ocean positions only.
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-privacy.md section 6
 *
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
    private static readonly DateTimeOffset _t0 = new(
        2026,
        1,
        1,
        0,
        0,
        0,
        TimeSpan.Zero
    );

    private static readonly DateTimeOffset _since = new(
        2025,
        1,
        1,
        0,
        0,
        0,
        TimeSpan.Zero
    );

    private static readonly DateTimeOffset _farFuture = new(
        2030,
        1,
        1,
        0,
        0,
        0,
        TimeSpan.Zero
    );

    private static int _id;

    private static GpsFix MakeGpsFix(
        DateTimeOffset time,
        double lat,
        double lon
    ) =>
        new(
            Vessels.Nasha,
            "sample",
            GpsFixSourceKind.Import,
            $"r{++_id}",
            time,
            lat,
            lon,
            true
        );

    // Hourly GPS fixes along a line of constant latitude.
    private static List<GpsFix> Row(
        DateTimeOffset start,
        double lat,
        params double[] lons
    ) =>
        [
            .. lons.Select(
                (lon, stepIdx) => MakeGpsFix(start.AddHours(stepIdx), lat, lon)
            ),
        ];

    // A leg far from everything else, to be the latest.
    private static List<GpsFix> Far(DateTimeOffset start) =>
        Row(start, 20, 100, 100.05, 100.1);

    private static PublicPassagesResult Build(
        IReadOnlyList<GpsFix> gpsFixes,
        DateTimeOffset? cutoff = null,
        DateTimeOffset? now = null,
        params PrivacyZoneArea[] zones
    ) =>
        PublicPassagesBuilder.Build(
            PublicPassagesInput.Request(
                gpsFixes,
                _since,
                cutoff ?? _farFuture,
                now,
                zones: zones
            )
        );

    private static void AssertNoSegmentTouches(
        PublicPassagesResult result,
        PrivacyZoneArea zone
    )
    {
        foreach (PublicPassage passage in result.Passages)
        {
            for (int pointIdx = 0; pointIdx < passage.Points.Count; pointIdx++)
            {
                PublicPoint point = passage.Points[pointIdx];
                Assert.True(
                    TrackSimplifier.DistanceMetres(
                        point.Latitude,
                        point.Longitude,
                        zone.Latitude,
                        zone.Longitude
                    )
                        > zone.RadiusNm * 1852
                );
                if (pointIdx > 0)
                {
                    PublicPoint previous = passage.Points[pointIdx - 1];
                    Assert.True(
                        ArcDistance.ToPointMetres(
                            previous.Latitude,
                            previous.Longitude,
                            point.Latitude,
                            point.Longitude,
                            zone.Latitude,
                            zone.Longitude
                        )
                            > zone.RadiusNm * 1852,
                        "a drawn segment touches the zone"
                    );
                }
            }
        }
    }

    // ---- Segments and chords ----

    [Fact]
    public void AZoneBetweenTwoGpsFixesWithNoneInsideIsNotDrawnThrough()
    {
        // 1 nm zone; GPS fixes 4 nm either side of its centre (0.0667 degrees
        // at the equator), 5 hours apart: under the 6 h gap.
        PrivacyZoneArea zone = new(0, -30, 1);
        List<GpsFix> west = Row(_t0, 0, -30.1333, -30.0667);
        List<GpsFix> east = Row(_t0.AddHours(6), 0, -29.9333, -29.8667);

        PublicPassagesResult result = Build(
            [.. west, .. east, .. Far(_t0.AddDays(5))],
            zones: zone
        );

        Assert.Equal(2, result.Passages.Count);
        Assert.True(result.ZoneSegmentSplits >= 1);
        Assert.Equal(0, result.ZoneGpsFixesRemoved);
        AssertNoSegmentTouches(result, zone);
    }

    [Fact]
    public void ASimplifiedChordThatWouldCrossAnEdgeHuggingTrackIsSplitAndNoPublishedRunTouchesTheZone()
    {
        // A 0.1 nm zone, trimmed at 0.3 nm. Points every 10 degrees on a circle
        // 0.303 nm from the centre: no original run reaches 0.3 nm, but
        // dropping points within 20 m of a chord draws chords through it, so
        // the simplified line is split again.
        PrivacyZoneArea zone = new(0, -30, 0.1);
        const double RadiusDeg = 0.303 / 60;
        List<GpsFix> arc = Enumerable
            .Range(0, 19)
            .Select(stepIdx =>
                MakeGpsFix(
                    _t0.AddMinutes(stepIdx * 10),
                    RadiusDeg * Math.Sin(stepIdx * 10 * Math.PI / 180),
                    -30 + RadiusDeg * Math.Cos(stepIdx * 10 * Math.PI / 180)
                )
            )
            .ToList();

        PublicPassagesResult result = Build(
            [.. arc, .. Far(_t0.AddDays(5))],
            zones: zone
        );

        Assert.True(result.ZoneSegmentSplits >= 1);
        AssertNoSegmentTouches(result, zone);
        foreach (PublicPassage passage in result.Passages)
        {
            for (int pointIdx = 1; pointIdx < passage.Points.Count; pointIdx++)
            {
                PublicPoint start = passage.Points[pointIdx - 1];
                PublicPoint end = passage.Points[pointIdx];
                Assert.True(
                    ArcDistance.ToPointMetres(
                        start.Latitude,
                        start.Longitude,
                        end.Latitude,
                        end.Longitude,
                        0,
                        -30
                    )
                        > (0.1 + PublicPassagesBuilder.ZoneSegmentMarginNm)
                            * 1852
                );
            }
        }
    }

    [Fact]
    public void ALegAcrossTheAntimeridianIsCutThereSoNoLineSpansTheMap()
    {
        List<GpsFix> crossing = new()
        {
            MakeGpsFix(_t0, 0, 179.9),
            MakeGpsFix(_t0.AddHours(1), 0, 179.95),
            MakeGpsFix(_t0.AddHours(2), 0, -179.95),
            MakeGpsFix(_t0.AddHours(3), 0, -179.9),
        };

        PublicPassagesResult result = Build([
            .. crossing,
            .. Far(_t0.AddDays(5)),
        ]);

        Assert.Equal(2, result.Passages.Count);
        Assert.Equal(1, result.ImplausibleSplits);
        Assert.All(result.Passages, passage =>
            Assert.True(
                Math.Abs(
                    passage.Points[^1].Longitude - passage.Points[0].Longitude
                ) < 1
            )
        );
    }

    [Fact]
    public void AnImpossibleSpeedBetweenTwoGpsFixesCutsTheLegAndDropsTheGlitch()
    {
        List<GpsFix> withGlitch = new()
        {
            MakeGpsFix(_t0, 0, -30),
            MakeGpsFix(_t0.AddMinutes(10), 0, -29.95),
            MakeGpsFix(_t0.AddMinutes(20), 40, 100),
        };

        PublicPassagesResult result = Build([
            .. withGlitch,
            .. Far(_t0.AddDays(5)),
        ]);

        Assert.Single(result.Passages);
        Assert.Equal(1, result.ImplausibleSplits);
        Assert.DoesNotContain(
            result.Passages.SelectMany(passage => passage.Points),
            point => point.Latitude == 40
        );
    }

    [Fact]
    public void ARunJustOutsideAZoneButInsideTheMarginSplitsTheLegAndOneBeyondItDoesNot()
    {
        // 5 nm zone, trimmed at 5.2 nm. A run 5.1 nm north of the centre is
        // outside the zone but inside the margin; 6 nm is beyond it.
        PrivacyZoneArea zone = new(0, -30, 5);
        List<GpsFix> near = Row(_t0, 0.085, -30.2, -30.1, -29.9, -29.8);
        List<GpsFix> far = Row(_t0, 0.1, -30.2, -30.1, -29.9, -29.8);

        PublicPassagesResult cut = Build(
            [.. near, .. Far(_t0.AddDays(5))],
            zones: zone
        );
        PublicPassagesResult kept = Build(
            [.. far, .. Far(_t0.AddDays(5))],
            zones: zone
        );

        Assert.Equal(2, cut.Passages.Count);
        Assert.Equal(1, cut.ZoneSegmentSplits);
        Assert.Equal(0, cut.ZoneGpsFixesRemoved);
        Assert.Single(kept.Passages);
        Assert.Equal(0, kept.ZoneSegmentSplits);
    }

    [Fact]
    public void ArcDistanceIsRightAcrossTheAntimeridianAndOverAPole()
    {
        Assert.InRange(
            ArcDistance.ToPointMetres(0, 179.9, 0, -179.9, 0, 180),
            0,
            1
        );
        Assert.InRange(
            ArcDistance.ToPointMetres(0, 179.9, 0, -179.9, 0.1, 180),
            6 * 1852 - 20,
            6 * 1852 + 20
        );
        // Over the pole: the arc from 89 north on one meridian to 89 north on
        // the opposite one passes through the pole.
        Assert.InRange(ArcDistance.ToPointMetres(89, 0, 89, 180, 90, 0), 0, 1);
        Assert.InRange(
            ArcDistance.ToPointMetres(89, 0, 89, 180, 89.9, 90),
            6 * 1852 - 20,
            6 * 1852 + 20
        );
        // Past the ends, the nearest end counts.
        Assert.InRange(
            ArcDistance.ToPointMetres(0, 0, 0, 1, 0, 3),
            120 * 1852 - 300,
            120 * 1852 + 300
        );
        // Two identical ends are a point.
        Assert.InRange(
            ArcDistance.ToPointMetres(0, 0, 0, 0, 1, 0),
            60 * 1852 - 150,
            60 * 1852 + 150
        );
    }

    [Fact]
    public void AZoneAtThePoleSplitsALegPassingOverItAndKeepsBothSides()
    {
        PrivacyZoneArea zone = new(90, 0, 10);
        List<GpsFix> legGpsFixes = new()
        {
            MakeGpsFix(_t0, 88, 0),
            MakeGpsFix(_t0.AddHours(2), 89, 0),
            MakeGpsFix(_t0.AddHours(7), 89, 180),
            MakeGpsFix(_t0.AddHours(9), 88, 180),
        };

        PublicPassagesResult result = Build(
            [.. legGpsFixes, .. Far(_t0.AddDays(5))],
            zones: zone
        );

        Assert.Equal(2, result.Passages.Count);
        Assert.Equal(1, result.ZoneSegmentSplits);
        AssertNoSegmentTouches(result, zone);
    }

    [Fact]
    public void AZoneAcrossTheAntimeridianTrimsGpsFixesOnBothSidesOfIt()
    {
        // Centre 0.05 degrees west of the antimeridian, 10 nm (trimmed at 10.2
        // nm): the GPS fix at -179.95 is 6 nm away, -179.8 is 15 nm.
        PrivacyZoneArea zone = new(0, 179.95, 10);
        List<GpsFix> line = Row(
            _t0,
            0,
            -179.4,
            -179.6,
            -179.8,
            -179.95,
            -179.8,
            -179.6,
            -179.4
        );

        PublicPassagesResult result = Build(
            [.. line, .. Far(_t0.AddDays(5))],
            zones: zone
        );

        Assert.Equal(2, result.Passages.Count);
        Assert.Equal(1, result.ZoneGpsFixesRemoved);
        AssertNoSegmentTouches(result, zone);
    }

    [Fact]
    public void TheSmallestAndLargestZonesWork()
    {
        PrivacyZoneArea tiny = new(0, -30, 0.1);
        List<GpsFix> onTheCentre = Row(
            _t0,
            0,
            -30.2,
            -30.1,
            -30.0,
            -29.9,
            -29.8
        );
        PublicPassagesResult small = Build(
            [.. onTheCentre, .. Far(_t0.AddDays(5))],
            zones: tiny
        );
        PrivacyZoneArea huge = new(0, -30, 500);
        // Five hours apart: -36 to -24 are inside 500.2 nm of the centre, -39.5
        // and -20.5 are not.
        double[] lons = new[]
        {
            -40,
            -39.5,
            -36,
            -33,
            -30,
            -27,
            -24,
            -20.5,
            -20,
        };
        List<GpsFix> wide = lons.Select(
                (lon, stepIdx) => MakeGpsFix(_t0.AddHours(stepIdx * 5), 0, lon)
            )
            .ToList();

        PublicPassagesResult big = Build(
            [.. wide, .. Far(_t0.AddDays(5))],
            zones: huge
        );

        // The GPS fix on the centre goes; the two GPS fixes either side stay as
        // two pieces of two real points.
        Assert.Equal(1, small.ZoneGpsFixesRemoved);
        Assert.Equal(2, small.Passages.Count);
        Assert.All(small.Passages, passage =>
            Assert.Equal(2, passage.Points.Count)
        );
        Assert.Equal(2, big.Passages.Count);
        Assert.Equal(5, big.ZoneGpsFixesRemoved);
        AssertNoSegmentTouches(big, huge);
    }

    // ---- The hold-back ----

    [Fact]
    public void AFarFutureDatedGpsFixIsIgnoredAsTimeAndCountedAndDoesNotHoldBackAFarLeg()
    {
        List<GpsFix> old = Row(_t0, 0, -30, -29.95, -29.9);
        List<GpsFix> latest = Far(_t0.AddDays(2));
        GpsFix future = MakeGpsFix(_t0.AddDays(3).AddHours(20), 45, -100);

        PublicPassagesResult result = Build(
            [.. old, .. latest, future],
            now: _t0.AddDays(3)
        );

        Assert.Single(result.Passages);
        Assert.Equal(1, result.IgnoredFutureGpsFixes);
    }

    [Fact]
    public void AFastTrackerClockCannotHideWhereTheBoatIsBecauseTheIgnoredGpsFixesKeepTheirPosition()
    {
        // Leg X ended at the spot 30 hours ago, then a later leg ended
        // elsewhere; the tracker clock is 2 hours fast, so every recent GPS fix
        // (at the spot) is dated ahead and ignored as time. Their position
        // still holds X back.
        DateTimeOffset now = _t0.AddDays(5);
        List<GpsFix> x = Row(now.AddHours(-62), 0, -30.1, -30.05, -30.0);
        List<GpsFix> later = Row(now.AddHours(-28), 20, 100, 100.05);
        List<GpsFix> recent = Row(now.AddHours(1), 0, -30.0, -30.0, -30.0);

        PublicPassagesResult ignoring = Build(
            [.. x, .. later, .. recent],
            cutoff: now.AddHours(-24),
            now: now
        );
        PublicPassagesResult trusting = Build(
            [.. x, .. later],
            cutoff: now.AddHours(-24),
            now: now
        );

        Assert.Empty(ignoring.Passages);
        Assert.Equal(3, ignoring.IgnoredFutureGpsFixes);
        Assert.Single(trusting.Passages);
    }

    [Fact]
    public void ALongRunPastTheBoatIsHeldBackEvenWhenBothEndsAreFarFromIt()
    {
        // 60 nm in 5 hours (12 kn); the boat sits at the midpoint, 30 nm from
        // each end and over the 25 nm hold-back.
        List<GpsFix> run = new()
        {
            MakeGpsFix(_t0, 0, -30),
            MakeGpsFix(_t0.AddHours(5), 0, -29),
        };
        List<GpsFix> atMidpoint = Row(_t0.AddDays(2), 0, -29.5, -29.49);
        List<GpsFix> offToTheSide = Row(_t0.AddDays(2), 0.5, -29.5, -29.49);

        PublicPassagesResult held = Build([.. run, .. atMidpoint]);
        PublicPassagesResult passed = Build([.. run, .. offToTheSide]);

        Assert.Empty(held.Passages);
        Assert.Equal(1, held.WithheldNearLatestGpsFix);
        Assert.Single(passed.Passages);
    }

    [Fact]
    public void AGpsFixSlightlyAheadOfTheClockIsStillTrusted()
    {
        List<GpsFix> old = Row(_t0, 0, -30, -29.95, -29.9);
        GpsFix near = MakeGpsFix(_t0.AddDays(3).AddMinutes(5), 0, -29.85);
        DateTimeOffset now = _t0.AddDays(3);

        PublicPassagesResult result = Build(
            [.. old, .. Far(_t0.AddDays(2)), near],
            now: now
        );

        Assert.Equal(0, result.IgnoredFutureGpsFixes);
        Assert.Empty(result.Passages);
    }

    [Fact]
    public void ALoneGlitchAsTheNewestGpsFixDoesNotMoveTheReferenceAwayFromTheLatestLeg()
    {
        // The newest GPS fix is a glitch half a world away; the real latest leg
        // is next to the old leg and still holds it back.
        List<GpsFix> old = Row(_t0, 0, -30, -29.95, -29.9);
        List<GpsFix> latest = Row(_t0.AddDays(2), 0.1, -29.85, -29.8);
        GpsFix glitch = MakeGpsFix(_t0.AddDays(3), 40, 120);

        PublicPassagesResult result = Build(
            [.. old, .. latest, glitch],
            now: _t0.AddDays(3).AddHours(1)
        );

        Assert.Empty(result.Passages);
    }

    [Fact]
    public void ALegWhoseStartIsNearTheLatestLegIsHeldBack()
    {
        // Leg A starts where the latest leg now is, and sails off; its end is
        // far from everything.
        List<GpsFix> a = Row(_t0, 0, -30, -29, -28, -27);
        List<GpsFix> latest = Row(_t0.AddDays(2), 0.02, -30.05, -30.02);

        PublicPassagesResult result = Build([.. a, .. latest]);

        Assert.Empty(result.Passages);
        Assert.Equal(1, result.WithheldNearLatestGpsFix);
    }

    [Fact]
    public void ALegWhoseMiddleNearlyTouchesTheLatestLegIsHeldBack()
    {
        // Start and end are far from the latest leg; one GPS fix in the middle
        // is within the hold-back.
        List<GpsFix> a = Row(_t0, 0, -33, -30.02, -27);
        List<GpsFix> latest = Row(_t0.AddDays(2), 0.02, -30.1, -30.0);

        PublicPassagesResult result = Build([.. a, .. latest]);

        Assert.Empty(result.Passages);
    }

    [Fact]
    public void ALegNearAnyGpsFixNewerThanTheCutoffIsHeldBackEvenInAnotherLeg()
    {
        List<GpsFix> a = Row(_t0, 0, -30, -29.95, -29.9);
        List<GpsFix> recent = Row(_t0.AddDays(1), 0.05, -29.85, -29.8);
        List<GpsFix> latest = Far(_t0.AddDays(3));

        PublicPassagesResult result = Build(
            [.. a, .. recent, .. latest],
            cutoff: _t0.AddDays(1).AddHours(-1)
        );

        Assert.Empty(result.Passages);
        Assert.Equal(1, result.WithheldTooRecent);
    }

    [Fact]
    public void ALegFarFromEveryReferenceStaysPublic()
    {
        List<GpsFix> a = Row(_t0, 0, -30, -29.95, -29.9);

        PublicPassagesResult result = Build(
            [.. a, .. Far(_t0.AddDays(3))],
            now: _t0.AddDays(4)
        );

        Assert.Single(result.Passages);
    }
}
