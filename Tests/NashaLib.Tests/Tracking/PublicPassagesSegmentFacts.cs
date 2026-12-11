/*
 * Module Name
 *
 *      PublicPassagesSegmentFacts.cs
 *
 * Abstract
 *
 *      The rules that came with reading the stored legs (S3, S4, S9): an open leg is never public and still says where the boat
 *      is, a leg's end is the segment's end even if its last fix is earlier, a leg with an untrusted time is never the latest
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

    private static PositionFix Fix(DateTimeOffset time, double lat, double lon) =>
        new(Vessels.Nasha, "sample", FixSourceKind.Import, $"s{++_id}", time, lat, lon, true);

    private static PublicLeg Leg(DateTimeOffset start, double lat, double lon, bool open = false, DateTimeOffset? end = null)
    {
        var line = Enumerable.Range(0, 4).Select(stepIdx => Fix(start.AddHours(stepIdx), lat + stepIdx * 0.05, lon)).ToList();
        return new PublicLeg(start, end ?? line[^1].Time, open, line);
    }

    private static PublicPassagesResult Build(IReadOnlyList<PublicLeg> legs, IReadOnlyList<PositionFix>? references = null, DateTimeOffset? now = null, DateTimeOffset? cutoff = null) =>
        PublicPassagesBuilder.Build(new PublicPassagesRequest(legs, references ?? [], _since, cutoff ?? _t0.AddDays(60)) { Now = now });

    [Fact]
    public void AnOpenLegIsNeverPublicEvenWhenItEndedLongAgoAndItsFixesStillHoldBackOlderLegs()
    {
        var old = Leg(_t0, 0, -30);
        var open = Leg(_t0.AddDays(2), 0.1, -30, open: true);
        var later = Leg(_t0.AddDays(10), 20, 100);

        var result = Build([old, open, later]);

        // The open one and the latest one are withheld; the old one is near the open leg's fixes, so it is held back too.
        Assert.Empty(result.Passages);
        Assert.Equal(2, result.WithheldLatest);
        Assert.Equal(1, result.WithheldNearLatestFix);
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
    public void ALegIsJudgedByTheEndOfItsSegmentNotJustItsLastFix()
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
        Assert.Equal(1, result.WithheldNearLatestFix);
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
        var line = new[] { Fix(start, 1.234567, -30.987654), Fix(start.AddHours(1).AddMilliseconds(999), 1.334567, -30.987654) };
        var leg = new PublicLeg(start, line[^1].Time, false, line);

        var result = Build([leg, Leg(_t0.AddDays(5), 40, 100)]);

        var passage = Assert.Single(result.Passages);
        Assert.Equal([1.2346, 1.3346], passage.Points.Select(point => point.Latitude));
        Assert.Equal([-30.9877, -30.9877], passage.Points.Select(point => point.Longitude));
        Assert.All(passage.Points, point => Assert.Equal(0, point.Time.Millisecond));
        Assert.Equal(_t0, passage.StartedAt);
    }

    [Fact]
    public void TheFinalZoneCheckFailsAPointWithinTheRadiusPlusTheVerifyMarginAndPassesOneBeyondIt()
    {
        var zone = new PrivacyZoneArea(0, -30, 5);
        var inside = 5.0 + ZoneClipper.VerifyMarginNm - 0.01;
        var outside = 5.0 + ZoneClipper.VerifyMarginNm + 0.01;

        Assert.False(ZoneClipper.StaysClear([(inside / 60, -30), (30, 30)], [zone]));
        Assert.True(ZoneClipper.StaysClear([(outside / 60 * 1.0007, -30), (30, 30)], [zone]));
        // A run whose ends are far away but which passes through.
        Assert.False(ZoneClipper.StaysClear([(0, -31), (0, -29)], [zone]));
    }

    [Fact]
    public void NoLegsGivesAnEmptyAnswerWhateverTheReferences()
    {
        var result = Build([], references: [Fix(_t0, 0, 0)]);

        Assert.Empty(result.Passages);
        Assert.Equal(0, result.LegsFound);
    }
}
