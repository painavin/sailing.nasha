/*
 * Module Name
 *
 *      PublicPassagesSegmentFacts.cs
 *
 * Abstract
 *
 *      The rules that came with reading the stored legs (S3, S4, S9): an open leg is never public and still says where the boat
 *      is, a leg's end is the segment's end even if its last GPS fix is earlier, a leg with an untrusted time is never the latest
 *      and still holds legs back, output is rounded and never moved, and the final zone check catches what the cut should have
 *      caught. Made-up open-ocean positions only.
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

public class PublicPassagesSegmentFacts
{
    private static readonly DateTimeOffset _t0 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset _since = new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static int _id;

    private static GpsFix MakeGpsFix(DateTimeOffset time, double lat, double lon) =>
        new(Vessels.Nasha, "sample", GpsFixSourceKind.Import, $"s{++_id}", time, lat, lon, true);

    private static PublicLeg Leg(DateTimeOffset start, double lat, double lon, bool open = false, DateTimeOffset? end = null)
    {
        var line = Enumerable.Range(0, 4).Select(stepIdx => MakeGpsFix(start.AddHours(stepIdx), lat + stepIdx * 0.05, lon)).ToList();
        return new PublicLeg(start, end ?? line[^1].Time, open, line);
    }

    private static PublicPassagesResult Build(IReadOnlyList<PublicLeg> legs, IReadOnlyList<GpsFix>? references = null, DateTimeOffset? now = null, DateTimeOffset? cutoff = null) =>
        PublicPassagesBuilder.Build(new PublicPassagesRequest(legs, references ?? [], _since, cutoff ?? _t0.AddDays(60)) { Now = now });

    [Fact]
    public void AnOpenLegIsNeverPublicEvenWhenItEndedLongAgoAndItsGpsFixesStillHoldBackOlderLegs()
    {
        var old = Leg(_t0, 0, -30);
        var open = Leg(_t0.AddDays(2), 0.1, -30, open: true);
        var later = Leg(_t0.AddDays(10), 20, 100);

        var result = Build([old, open, later]);

        // The open one and the latest one are withheld; the old one is near the open leg's GPS fixes, so it is held back too.
        Assert.Empty(result.Passages);
        Assert.Equal(2, result.WithheldLatest);
        Assert.Equal(1, result.WithheldNearLatestGpsFix);
    }

    [Fact]
    public void AnOpenLegFarFromEverythingStillIsNotPublishedAndTheOthersAre()
    {
        var old = Leg(_t0, 0, -30);
        var open = Leg(_t0.AddDays(2), 30, 100, open: true);

        var result = Build([old, open]);

        Assert.Single(result.Passages);
        Assert.Equal(1, result.WithheldLatest);
    }

    [Fact]
    public void ALegIsJudgedByTheEndOfItsSegmentNotJustItsLastGpsFix()
    {
        var onTime = Leg(_t0, 0, -30);
        var endsLater = Leg(_t0.AddDays(1), 10, -50, end: _t0.AddDays(30));
        var latest = Leg(_t0.AddDays(35), 40, 100);

        var result = Build([onTime, endsLater, latest], cutoff: _t0.AddDays(10));

        Assert.Single(result.Passages);
        Assert.Equal(1, result.WithheldTooRecent);
    }

    [Fact]
    public void ALegWithAnUntrustedTimeIsNeverTheLatestKeepsItsPositionAsAReferenceAndIsNeverPublic()
    {
        var now = _t0.AddDays(20);
        var real = Leg(_t0, 0, -30);
        var current = Leg(now.AddDays(-3), 20, 100);
        // A glitch: dated 3 days ahead, sitting where the real old leg is.
        var glitch = Leg(now.AddDays(3), 0.1, -30);

        var result = Build([real, current, glitch], now: now, cutoff: now.AddDays(-1));

        // The glitch is not the latest, so the real latest (the current leg) still is; the old leg is near the glitch's position.
        Assert.Empty(result.Passages);
        Assert.Equal(1, result.WithheldLatest);
        Assert.Equal(1, result.WithheldTooRecent);
        Assert.Equal(1, result.WithheldNearLatestGpsFix);
    }

    [Fact]
    public void ALegEndingOnTheCutoffIsPublicAndOneMillisecondLaterIsNot()
    {
        var on = Leg(_t0, 0, -30);
        var late = Leg(_t0.AddDays(1), 10, -50);
        var latest = Leg(_t0.AddDays(5), 40, 100);

        var result = Build([on, late, latest], cutoff: on.End);

        Assert.Single(result.Passages);
        Assert.Equal(1, result.WithheldTooRecent);
    }

    [Fact]
    public void ThePublicPointsAreRoundedToFourDecimalsAndWholeSecondsAndAreNeverMoved()
    {
        var start = _t0.AddMilliseconds(789);
        var line = new[] { MakeGpsFix(start, 1.234567, -30.987654), MakeGpsFix(start.AddHours(1).AddMilliseconds(999), 1.334567, -30.987654) };
        var leg = new PublicLeg(start, line[^1].Time, false, line);

        var result = Build([leg, Leg(_t0.AddDays(5), 40, 100)]);

        var passage = Assert.Single(result.Passages);
        Assert.Equal([1.2346, 1.3346], passage.Points.Select(point => point.Latitude));
        Assert.Equal([-30.9877, -30.9877], passage.Points.Select(point => point.Longitude));
        Assert.All(passage.Points, point => Assert.Equal(0, point.Time.Millisecond));
        Assert.Equal(_t0, passage.StartedAt);
    }

    [Fact]
    public void ARealGpsFixJustOutsideTheMarginStaysOutsideAfterRoundingAndRoundingMovesItUnder11Metres()
    {
        // The zone margin is the only guard after rounding to 4 decimals, so a kept GPS fix must still be beyond the zone when published.
        var zone = new PrivacyZoneArea(10, 20, 5);
        var edgeLat = 10 + (5 + PublicPassagesBuilder.ZoneSegmentMarginNm) / 60 + 0.00005;
        var line = new[] { MakeGpsFix(_t0, edgeLat, 20.000049), MakeGpsFix(_t0.AddHours(1), edgeLat + 0.1, 20.000049) };
        var leg = new PublicLeg(_t0, line[^1].Time, false, line);

        var result = PublicPassagesBuilder.Build(new PublicPassagesRequest([leg, Leg(_t0.AddDays(5), 40, 100)], [], _since, _t0.AddDays(60)) { Zones = [zone] });

        var points = Assert.Single(result.Passages).Points;
        Assert.Equal(2, points.Count);
        Assert.All(points, point => Assert.True(
            TrackSimplifier.DistanceMetres(point.Latitude, point.Longitude, 10, 20) > (5 + PublicPassagesBuilder.ZoneSegmentMarginNm) * 1852 - 11));
        Assert.All(points, point => Assert.True(TrackSimplifier.DistanceMetres(point.Latitude, point.Longitude, 10, 20) > 5 * 1852));
    }

    [Fact]
    public void APointExactlyOnTheHoldBackLimitIsWithheldAndOneJustBeyondItIsNot()
    {
        // The limit is the leg's own distance from the newest GPS fix as the builder measures it (the smaller of the point and the run
        // measure), so a `<` instead of `<=` would let the leg through.
        var leg = new PublicLeg(_t0, _t0.AddHours(1), false, [MakeGpsFix(_t0, 0.2, -30), MakeGpsFix(_t0.AddHours(1), 0.6, -30)]);
        var newest = MakeGpsFix(_t0.AddDays(5), 0.0, -30);
        var exactM = Math.Min(
            TrackSimplifier.DistanceMetres(leg.Line[0], newest),
            ArcDistance.ToPointMetres(leg.Line[0].Latitude, leg.Line[0].Longitude, leg.Line[1].Latitude, leg.Line[1].Longitude, newest.Latitude, newest.Longitude));
        var limitNm = exactM / LifetimeStatsCalculator.MetresPerNauticalMile;
        while (limitNm * LifetimeStatsCalculator.MetresPerNauticalMile < exactM)
        {
            limitNm = Math.BitIncrement(limitNm);
        }

        while (limitNm * LifetimeStatsCalculator.MetresPerNauticalMile > exactM)
        {
            limitNm = Math.BitDecrement(limitNm);
        }

        Assert.Equal(exactM, limitNm * LifetimeStatsCalculator.MetresPerNauticalMile);
        var later = Leg(_t0.AddDays(3), 40, 100);

        PublicPassagesResult Run(double holdBackNm) =>
            PublicPassagesBuilder.Build(new PublicPassagesRequest([leg, later], [newest], _since, _t0.AddDays(60)) { HoldBackNm = holdBackNm });

        Assert.Empty(Run(limitNm).Passages);
        Assert.Equal(1, Run(limitNm).WithheldNearLatestGpsFix);
        Assert.Single(Run(Math.BitDecrement(limitNm)).Passages);
    }

    // The two measures differ by rounding, so a sweep of reference positions finds cases where each is the strictly smaller one.
    // A `<` in either check lets the leg through at exactly the limit, and only the case where that check owns the limit sees it.
    [Fact]
    public void TheHoldBackLimitIsInclusiveForTheNearestPointAndForTheNearestRunBitForBit()
    {
        var leg = new PublicLeg(_t0, _t0.AddHours(1), false, [MakeGpsFix(_t0, 0.2, -30), MakeGpsFix(_t0.AddHours(1), 0.6, -30)]);
        var later = Leg(_t0.AddDays(3), 40, 100);
        int pointOwned = 0, runOwned = 0;
        for (var stepIdx = 0; stepIdx < 80; stepIdx++)
        {
            var newest = MakeGpsFix(_t0.AddDays(5), 0.19 - stepIdx * 0.0037, -30 + stepIdx * 0.0011);
            var pointM = leg.Line.Min(gpsFix => TrackSimplifier.DistanceMetres(gpsFix, newest));
            var runM = ArcDistance.ToPointMetres(leg.Line[0].Latitude, leg.Line[0].Longitude, leg.Line[1].Latitude, leg.Line[1].Longitude, newest.Latitude, newest.Longitude);
            pointOwned += pointM < runM ? 1 : 0;
            runOwned += runM < pointM ? 1 : 0;
            var limitNm = ExactNm(Math.Min(pointM, runM));

            PublicPassagesResult Run(double holdBackNm) =>
                PublicPassagesBuilder.Build(new PublicPassagesRequest([leg, later], [newest], _since, _t0.AddDays(60)) { HoldBackNm = holdBackNm });

            Assert.Equal(1, Run(limitNm).WithheldNearLatestGpsFix);
            Assert.Single(Run(Math.BitDecrement(limitNm)).Passages);
        }

        Assert.True(pointOwned > 0 && runOwned > 0, $"The sweep must include both cases (point {pointOwned}, run {runOwned}).");
    }

    // The smallest hold-back in nautical miles that the builder turns into exactly these metres.
    private static double ExactNm(double metres)
    {
        var nm = metres / LifetimeStatsCalculator.MetresPerNauticalMile;
        while (nm * LifetimeStatsCalculator.MetresPerNauticalMile < metres)
        {
            nm = Math.BitIncrement(nm);
        }

        while (Math.BitDecrement(nm) * LifetimeStatsCalculator.MetresPerNauticalMile >= metres)
        {
            nm = Math.BitDecrement(nm);
        }

        return nm;
    }

    [Fact]
    public void ALegWhoseLastGpsFixIsLaterThanItsSegmentEndIsJudgedByTheLastGpsFix()
    {
        // The segment says it ended an hour in, but its line runs three hours: with the cutoff at two hours it is too recent.
        var line = Enumerable.Range(0, 4).Select(stepIdx => MakeGpsFix(_t0.AddHours(stepIdx), stepIdx * 0.05, -30)).ToList();
        var leg = new PublicLeg(_t0, _t0.AddHours(1), false, line);

        var result = Build([leg, Leg(_t0.AddDays(5), 40, 100)], cutoff: _t0.AddHours(2));

        Assert.Empty(result.Passages);
        Assert.Equal(1, result.WithheldTooRecent);
    }

    [Fact]
    public void NoLegsGivesAnEmptyAnswerWhateverTheReferences()
    {
        var result = Build([], references: [MakeGpsFix(_t0, 0, 0)]);

        Assert.Empty(result.Passages);
        Assert.Equal(0, result.LegsFound);
    }
}
