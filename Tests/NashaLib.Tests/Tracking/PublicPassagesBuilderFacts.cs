/*
 * Module Name
 *
 *      PublicPassagesBuilderFacts.cs
 *
 * Abstract
 *
 *      What the public may see (S3, S4, S9): the latest leg never, nothing newer than the delay, nothing ending near the
 *      newest GPS fix (the feed may be stale), privacy zones trimmed out with no join across them, a point cap, and no trace
 *      of any GPS fix outside the public legs. Made-up open-ocean positions only.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using NashaLib.Common;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public class PublicPassagesBuilderFacts
{
    private static readonly DateTimeOffset _t0 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset _since = new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset _farFuture = new(2030, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static int _id;

    private static GpsFix MakeGpsFix(DateTimeOffset time, double lat, double lon, bool valid = true) =>
        new(Vessels.Nasha, "sample", GpsFixSourceKind.Import, $"f{++_id}", time, lat, lon, valid);

    // Five GPS fixes an hour apart, drifting north in 0.05 degree steps (about 3 nm): a leg of about 12 nm.
    private static List<GpsFix> Leg(DateTimeOffset start, double lat, double lon, int count = 5) =>
        [.. Enumerable.Range(0, count).Select(stepIdx => MakeGpsFix(start.AddHours(stepIdx), lat + stepIdx * 0.05, lon))];

    // Legs a day apart, each 2 degrees of longitude (about 120 nm) from the last.
    private static List<GpsFix> Legs(int count) =>
        [.. Enumerable.Range(0, count).SelectMany(legIdx => Leg(_t0.AddDays(legIdx), 0, -30 + legIdx * 2))];

    private static PublicPassagesResult Build(IReadOnlyList<GpsFix> gpsFixes, DateTimeOffset? cutoff = null, double holdBackNm = 25, params PrivacyZoneArea[] zones) =>
        PublicPassagesBuilder.Build(PublicPassagesInput.Request(gpsFixes, _since, cutoff ?? _farFuture, holdBackNm: holdBackNm, zones: zones));

    [Fact]
    public void AnEmptyStoreOrNothingAfterTheStartGivesAnEmptyList()
    {
        Assert.Empty(Build([]).Passages);
        Assert.Empty(Build([MakeGpsFix(new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero), 1, 1), MakeGpsFix(new DateTimeOffset(2020, 1, 1, 1, 0, 0, TimeSpan.Zero), 1.1, 1)]).Passages);
    }

    [Fact]
    public void OneLegOnlyIsTheLatestAndIsHidden()
    {
        var result = Build(Legs(1));

        Assert.Empty(result.Passages);
        Assert.Equal(1, result.WithheldLatest);
    }

    [Fact]
    public void TwoLegsShowTheFirstAndNeverTheLatest()
    {
        var result = Build(Legs(2));

        var passage = Assert.Single(result.Passages);
        Assert.Equal(_t0, passage.StartedAt);
        Assert.Equal(_t0.AddHours(4), passage.EndedAt);
        Assert.Equal(1, result.WithheldLatest);
    }

    [Fact]
    public void ALegIsPublicOnlyIfItEndedAtOrBeforeTheCutoff()
    {
        var gpsFixes = Legs(3);
        var endOfSecond = _t0.AddDays(1).AddHours(4);

        var onTheCutoff = Build(gpsFixes, endOfSecond);
        var aMillisecondBefore = Build(gpsFixes, endOfSecond.AddMilliseconds(-1));

        Assert.Equal(2, onTheCutoff.Passages.Count);
        Assert.Single(aMillisecondBefore.Passages);
        Assert.Equal(1, aMillisecondBefore.WithheldTooRecent);
    }

    [Fact]
    public void ANewerLegThanTheCutoffIsNeverPublishedEvenWhenItIsNotTheLatest()
    {
        var result = Build(Legs(4), _t0.AddDays(1).AddHours(4));

        Assert.Equal(2, result.Passages.Count);
        Assert.Equal(1, result.WithheldTooRecent);
        Assert.Equal(1, result.WithheldLatest);
    }

    [Fact]
    public void ALegEndingWithinTheHoldBackOfTheNewestGpsFixIsHeldBackAndOneExactlyAtItIsToo()
    {
        var near = Leg(_t0, 0, -30);
        var latest = Leg(_t0.AddDays(1), 0.3, -30);
        // The nearest point of the latest leg to the end of the near leg: its first GPS fix.
        var metres = TrackSimplifier.DistanceMetres(near[^1], latest[0]);
        var gpsFixes = near.Concat(latest).ToList();

        var exactly = Build(gpsFixes, holdBackNm: metres / 1852 * (1 + 1e-12));
        var justInside = Build(gpsFixes, holdBackNm: metres / 1852 * (1 - 1e-9));

        Assert.Empty(exactly.Passages);
        Assert.Equal(1, exactly.WithheldNearLatestGpsFix);
        Assert.Single(justInside.Passages);
    }

    [Fact]
    public void AZeroHoldBackStillHidesALegEndingOnTheNewestGpsFixPosition()
    {
        var first = Leg(_t0, 0, -30);
        var second = Leg(_t0.AddDays(1), 0, -30);

        var result = Build([.. first, .. second], holdBackNm: 0);

        Assert.Empty(result.Passages);
        Assert.Equal(1, result.WithheldNearLatestGpsFix);
    }

    [Fact]
    public void ThePreviousLegEndingWhereTheLastOneEndsIsHeldBackToo()
    {
        var first = Leg(_t0, 0, -30);
        var second = Leg(_t0.AddDays(1), 1, -31);
        second.Add(MakeGpsFix(first[^1].Time.AddDays(1).AddHours(1), first[^1].Latitude, first[^1].Longitude));

        var result = Build([.. first, .. second]);

        Assert.Empty(result.Passages);
    }

    [Fact]
    public void AStaleFeedUsesTheNewestGpsFixAsTheReferenceNotTheClock()
    {
        // The clock is years past every GPS fix; the newest GPS fix is still what the hold-back is measured from.
        var result = Build(Legs(3), _farFuture);

        Assert.Equal(2, result.Passages.Count);
        Assert.Equal(1, result.WithheldLatest);
        var near = Build([.. Leg(_t0, 0, -30), .. Leg(_t0.AddDays(1), 0.1, -30)], _farFuture);
        Assert.Empty(near.Passages);
    }

    [Fact]
    public void ANewestGpsFixThatIsALonePingStillHoldsBackLegsNearIt()
    {
        var gpsFixes = Legs(2).Concat([MakeGpsFix(_t0.AddDays(5), 0.1, -30)]).ToList();

        var result = Build(gpsFixes);

        Assert.Equal(1, result.DroppedTooShort);
        // The first leg ends about 5 nm from the lone ping, inside the hold-back.
        Assert.Empty(result.Passages);
    }

    [Fact]
    public void InvalidGpsFixesAndLegsOfOneGpsFixAreDropped()
    {
        var gpsFixes = Legs(3);
        gpsFixes.Insert(2, MakeGpsFix(_t0.AddMinutes(90), 50, 50, valid: false));
        gpsFixes.Add(MakeGpsFix(_t0.AddDays(10), 5, 5));

        var result = Build(gpsFixes);

        Assert.DoesNotContain(result.Passages.SelectMany(passage => passage.Points), point => point.Latitude is 50 or 5);
        Assert.Equal(1, result.DroppedTooShort);
    }

    [Fact]
    public void NothingAboutAnyOtherGpsFixIsInTheOutput()
    {
        // Distinctive withheld values: the latest leg, one newer than the cutoff, one near the newest GPS fix.
        var old = Leg(_t0, 0, -30);
        var near = Leg(_t0.AddDays(1), 0.123456, -40);
        var recent = Leg(_t0.AddDays(2), 7.7777, -50);
        var latest = Leg(_t0.AddDays(3), 0.123457, -40.01);
        var gpsFixes = old.Concat(near).Concat(recent).Concat(latest).ToList();

        var result = Build(gpsFixes, _t0.AddDays(2).AddHours(1));
        var json = JsonSerializer.Serialize(result.Passages);

        Assert.Single(result.Passages);
        Assert.DoesNotContain("0.12345", json, StringComparison.Ordinal);
        Assert.DoesNotContain("7.77", json, StringComparison.Ordinal);
        Assert.DoesNotContain(_t0.AddDays(2).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), json, StringComparison.Ordinal);
        Assert.DoesNotContain(_t0.AddDays(3).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), json, StringComparison.Ordinal);
        foreach (var withheld in near.Concat(recent).Concat(latest))
        {
            Assert.DoesNotContain(result.Passages.SelectMany(passage => passage.Points), point => point.Time == withheld.Time);
        }
    }

    // ---- Delay 0: the public privacy rules are off ----

    private static PublicPassagesResult BuildRulesOff(IReadOnlyList<GpsFix> gpsFixes, DateTimeOffset? now = null, bool openLast = false, params PrivacyZoneArea[] zones) =>
        PublicPassagesBuilder.Build(PublicPassagesInput.Request(gpsFixes, _since, now ?? _t0.AddDays(30), now ?? _t0.AddDays(30), holdBackNm: 500, zones: zones, rulesOff: true, openLast: openLast));

    [Fact]
    public void WithTheRulesOffEveryLegIsPublicIncludingTheLatestAndTheOpenOne()
    {
        var gpsFixes = Legs(3);

        var closed = BuildRulesOff(gpsFixes);
        var open = BuildRulesOff(gpsFixes, openLast: true);

        Assert.Equal(3, closed.Passages.Count);
        Assert.Equal(3, open.Passages.Count);
        Assert.Equal((0, 0, 0), (closed.WithheldLatest, closed.WithheldTooRecent, closed.WithheldNearLatestGpsFix));
        Assert.Equal(gpsFixes[^1].Time, closed.Passages[^1].EndedAt);
    }

    [Fact]
    public void WithTheRulesOffZonesAndTheHoldBackAreIgnored()
    {
        var zone = new PrivacyZoneArea(0.1, -30, 50);
        var gpsFixes = Legs(2);

        var on = Build(gpsFixes, null, 500, zone);
        var off = BuildRulesOff(gpsFixes, zones: zone);

        Assert.Empty(on.Passages);
        Assert.Equal(2, off.Passages.Count);
        Assert.Equal(0, off.ZoneGpsFixesRemoved);
    }

    [Fact]
    public void WithTheRulesOffAGpsFixDatedPastTheClockToleranceIsLeftOutButTheRestStays()
    {
        var now = _t0.AddHours(10);
        var gpsFixes = Leg(_t0, 0, -30);
        gpsFixes.Add(MakeGpsFix(now.AddHours(1), 0.3, -30));

        var result = BuildRulesOff(gpsFixes, now);

        var passage = Assert.Single(result.Passages);
        Assert.Equal(gpsFixes[4].Time, passage.EndedAt);
        Assert.DoesNotContain(passage.Points, point => point.Time > now);
    }

    [Fact]
    public void WithTheRulesOffThePositionsAreStillRoundedAndTheCapsStillHold()
    {
        var zigzag = Enumerable.Range(0, 2000)
            .Select(stepIdx => MakeGpsFix(_t0.AddMinutes(stepIdx), 0.00004567 + (stepIdx % 2 == 0 ? 0 : 0.0004) + stepIdx * 0.0005, -30.00004567))
            .ToList();

        var result = BuildRulesOff(zigzag);

        var passage = Assert.Single(result.Passages);
        Assert.InRange(passage.Points.Count, 2, PublicPassagesBuilder.MaxPointsPerPassage);
        Assert.All(passage.Points, point => Assert.Equal(Math.Round(point.Latitude, 4), point.Latitude));
        Assert.All(passage.Points, point => Assert.Equal(0, point.Time.Millisecond));
    }

    [Fact]
    public void WithTheRulesOnNothingChangesFromBefore()
    {
        var result = Build(Legs(3));

        Assert.Equal(2, result.Passages.Count);
        Assert.Equal(1, result.WithheldLatest);
    }

    [Fact]
    public void ThePublicTypesCarryExactlyTheAllowedFields()
    {
        Assert.Equal(["DistanceM", "EndedAt", "Points", "StartedAt"], Names(typeof(PublicPassage)));
        Assert.Equal(["Latitude", "Longitude", "Time"], Names(typeof(PublicPoint)));
        Assert.Equal(["ComputedAt", "ComputedThrough", "DroppedOldestDistanceM", "Passages", "Since", "Stamp"], Names(typeof(PublicPassagesRecord)).Where(name => name != "DocumentType"));
    }

    private static IEnumerable<string> Names(Type type) =>
        type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(property => property.Name).Where(name => name != "EqualityContract").Order(StringComparer.Ordinal);

    [Fact]
    public void ALongLegIsSimplifiedToTheCapKeepingItsEndsAndTimes()
    {
        var zigzag = Enumerable.Range(0, 2000)
            .Select(stepIdx => MakeGpsFix(_t0.AddMinutes(stepIdx), 0 + (stepIdx % 2 == 0 ? 0 : 0.0004) + stepIdx * 0.0005, -30))
            .ToList();
        var later = Leg(_t0.AddDays(3), 0, -10);

        var result = Build([.. zigzag, .. later]);

        var passage = Assert.Single(result.Passages);
        Assert.InRange(passage.Points.Count, 2, PublicPassagesBuilder.MaxPointsPerPassage);
        Assert.Equal(zigzag[0].Time, passage.Points[0].Time);
        Assert.Equal(zigzag[^1].Time, passage.Points[^1].Time);
        Assert.Equal(passage.Points.Select(point => point.Time).Order(), passage.Points.Select(point => point.Time));
    }

    [Fact]
    public void OnlyTheNewestPassagesAreKeptOverTheCap()
    {
        var gpsFixes = Enumerable.Range(0, PublicPassagesBuilder.MaxPassages + 3).SelectMany(legIdx => Leg(_t0.AddDays(legIdx), 0, -100 + legIdx * 0.5)).ToList();

        var result = Build(gpsFixes);

        Assert.Equal(PublicPassagesBuilder.MaxPassages, result.Passages.Count);
        Assert.Equal(2, result.DroppedOldest);
        Assert.Equal(_t0.AddDays(2), result.Passages[0].StartedAt);
    }

    // ---- S4 privacy zones ----

    private static readonly PrivacyZoneArea _zone = new(0, -30, 10);

    // GPS fixes 0.05 degrees (about 3 nm) apart from 0.5 south to 0.5 north of the zone centre.
    private static List<GpsFix> CrossingLeg(DateTimeOffset start) =>
        [.. Enumerable.Range(0, 21).Select(stepIdx => MakeGpsFix(start.AddMinutes(stepIdx * 20), -0.5 + stepIdx * 0.05, -30))];

    private static List<GpsFix> Far() => Leg(_t0.AddDays(5), 0, 10);

    [Fact]
    public void WithNoZonesNothingChanges()
    {
        var gpsFixes = CrossingLeg(_t0).Concat(Far()).ToList();

        var result = Build(gpsFixes);

        Assert.Equal(0, result.ZoneGpsFixesRemoved);
        Assert.Single(result.Passages);
        Assert.Equal(-0.5, result.Passages[0].Points[0].Latitude);
        Assert.Equal(0.5, result.Passages[0].Points[^1].Latitude);
    }

    [Fact]
    public void ACrossingLegBecomesTwoPiecesWithEveryGpsFixInsideTheZoneGoneAndNoJoin()
    {
        var gpsFixes = CrossingLeg(_t0).Concat(Far()).ToList();

        var result = Build(gpsFixes, zones: _zone);

        Assert.Equal(2, result.Passages.Count);
        Assert.All(result.Passages.SelectMany(passage => passage.Points), point =>
            Assert.True(TrackSimplifier.DistanceMetres(point.Latitude, point.Longitude, 0, -30) > 10 * 1852));
        Assert.True(result.Passages[0].EndedAt < result.Passages[1].StartedAt);
        Assert.True(result.ZoneGpsFixesRemoved > 0);
    }

    [Fact]
    public void AGpsFixExactlyOnTheEdgeOfTheRadiusPlusMarginIsInsideAndOneJustBeyondItIsKept()
    {
        // The edge is the radius plus ZoneSegmentMarginNm and counts as inside; a real GPS fix is never invented there.
        var edge = MakeGpsFix(_t0, 0.1, -30);
        var metres = TrackSimplifier.DistanceMetres(edge.Latitude, edge.Longitude, 0, -30);
        var radiusNm = metres / 1852 - PublicPassagesBuilder.ZoneSegmentMarginNm;
        var line = new[] { MakeGpsFix(_t0.AddHours(-3), 0.4, -30), MakeGpsFix(_t0.AddHours(-2), 0.3, -30), MakeGpsFix(_t0.AddHours(-1), 0.2, -30), edge, MakeGpsFix(_t0.AddHours(1), 0.05, -30) };
        var gpsFixes = line.Concat(Far()).ToList();

        var onTheEdge = Build(gpsFixes, zones: new PrivacyZoneArea(0, -30, radiusNm));
        var justOutside = Build(gpsFixes, zones: new PrivacyZoneArea(0, -30, radiusNm - 1.0 / 1852));

        Assert.DoesNotContain(onTheEdge.Passages.SelectMany(passage => passage.Points), point => point.Time == edge.Time);
        Assert.Equal(2, onTheEdge.ZoneGpsFixesRemoved);
        Assert.Contains(justOutside.Passages.SelectMany(passage => passage.Points), point => point.Time == edge.Time);
        Assert.Equal(1, justOutside.ZoneGpsFixesRemoved);
    }

    [Fact]
    public void ALegWhollyInsideAZoneIsDroppedAndTheOtherPassagesStay()
    {
        var inside = Leg(_t0, 0, -30);
        var other = Leg(_t0.AddDays(1), 2, -20);
        var gpsFixes = inside.Concat(other).Concat(Far()).ToList();

        var result = Build(gpsFixes, zones: new PrivacyZoneArea(0, -30, 15));

        var passage = Assert.Single(result.Passages);
        Assert.Equal(other[0].Time, passage.StartedAt);
        Assert.Equal(inside.Count, result.ZoneGpsFixesRemoved);
    }

    [Fact]
    public void ALegThatLeavesAZoneAndReEntersItIsTwoPieces()
    {
        var times = Enumerable.Range(0, 9).Select(stepIdx => _t0.AddHours(stepIdx)).ToList();
        var lats = new[] { 0.5, 0.4, 0.3, 0.0, 0.3, 0.4, 0.5, 0.45, 0.4 };
        var leg = lats.Select((lat, stepIdx) => MakeGpsFix(times[stepIdx], lat, -30)).ToList();
        // Zone centred on the middle, small enough that only the 0.0 GPS fix is inside; the legs either side stay.
        var result = Build([.. leg, .. Far()], zones: new PrivacyZoneArea(0, -30, 5));

        Assert.Equal(2, result.Passages.Count);
        Assert.Equal(1, result.ZoneGpsFixesRemoved);
    }

    [Fact]
    public void TwoOverlappingZonesRemoveTheirUnion()
    {
        var gpsFixes = CrossingLeg(_t0).Concat(Far()).ToList();
        var first = new PrivacyZoneArea(0, -30, 6);
        var second = new PrivacyZoneArea(0.1, -30, 6);

        var one = Build(gpsFixes, zones: first);
        var both = Build(gpsFixes, zones: [first, second]);

        Assert.True(both.ZoneGpsFixesRemoved > one.ZoneGpsFixesRemoved);
        Assert.All(both.Passages.SelectMany(passage => passage.Points), point =>
        {
            Assert.True(TrackSimplifier.DistanceMetres(point.Latitude, point.Longitude, first.Latitude, first.Longitude) > 6 * 1852);
            Assert.True(TrackSimplifier.DistanceMetres(point.Latitude, point.Longitude, second.Latitude, second.Longitude) > 6 * 1852);
        });
    }

    [Fact]
    public void ABitOfLineBetweenTwoZonesIsAPieceOfItsOwnMadeOfRealGpsFixesOnly()
    {
        // Zones of 4 nm (trimmed at 4.2 nm, 0.07 degrees) at 0.3 and 0: the 0.3 and 0.0 GPS fixes are inside, the 0.2 and 0.15 GPS fixes between.
        var leg = new[]
        {
            MakeGpsFix(_t0, 0.5, -30), MakeGpsFix(_t0.AddHours(1), 0.45, -30), MakeGpsFix(_t0.AddHours(2), 0.3, -30), MakeGpsFix(_t0.AddHours(3), 0.2, -30),
            MakeGpsFix(_t0.AddHours(4), 0.15, -30), MakeGpsFix(_t0.AddHours(5), 0.0, -30),
        };

        var result = Build([.. leg, .. Far()], zones: [new PrivacyZoneArea(0.3, -30, 4), new PrivacyZoneArea(0, -30, 4)]);

        Assert.Equal(2, result.Passages.Count);
        Assert.Equal([_t0.AddHours(3), _t0.AddHours(4)], result.Passages[1].Points.Select(point => point.Time));
        Assert.Equal([0.2, 0.15], result.Passages[1].Points.Select(point => point.Latitude));
        Assert.Equal(2, result.ZoneGpsFixesRemoved);
    }

    [Fact]
    public void NoPublishedPointWasInventedAtAZoneEdgeEveryOneIsARealGpsFix()
    {
        var gpsFixes = CrossingLeg(_t0);

        var result = Build([.. gpsFixes, .. Far()], zones: _zone);

        var real = gpsFixes.Select(gpsFix => (gpsFix.Time, Math.Round(gpsFix.Latitude, 4), Math.Round(gpsFix.Longitude, 4))).ToHashSet();
        Assert.All(result.Passages.SelectMany(passage => passage.Points), point => Assert.Contains((point.Time, point.Latitude, point.Longitude), real));
    }

    [Fact]
    public void AChordWhoseTwoEndsAreOutsideButCrossesTheZoneSplitsTheLeg()
    {
        // 5 nm zone (5.2 nm with the margin). The run from -30.2 to -29.8 at 0.05 degrees north (3 nm) passes through it.
        var zone = new PrivacyZoneArea(0, -30, 5);
        var leg = new[] { MakeGpsFix(_t0, 0.05, -30.3), MakeGpsFix(_t0.AddHours(1), 0.05, -30.2), MakeGpsFix(_t0.AddHours(2), 0.05, -29.8), MakeGpsFix(_t0.AddHours(3), 0.05, -29.7) };

        var result = Build([.. leg, .. Far()], zones: zone);

        Assert.Equal(2, result.Passages.Count);
        Assert.Equal(1, result.ZoneSegmentSplits);
        Assert.Equal(0, result.ZoneGpsFixesRemoved);
        Assert.Equal([_t0, _t0.AddHours(1)], result.Passages[0].Points.Select(point => point.Time));
        Assert.Equal([_t0.AddHours(2), _t0.AddHours(3)], result.Passages[1].Points.Select(point => point.Time));
    }

    [Fact]
    public void ALegThatStartsInsideAZoneStartsAtItsFirstGpsFixOutside()
    {
        var leg = new[] { MakeGpsFix(_t0, 0.0, -30), MakeGpsFix(_t0.AddHours(1), 0.01, -30), MakeGpsFix(_t0.AddHours(2), 0.3, -30), MakeGpsFix(_t0.AddHours(3), 0.4, -30) };

        var result = Build([.. leg, .. Far()], zones: new PrivacyZoneArea(0, -30, 5));

        var passage = Assert.Single(result.Passages);
        Assert.Equal(_t0.AddHours(2), passage.StartedAt);
        Assert.Equal(2, result.ZoneGpsFixesRemoved);
    }

    [Fact]
    public void ALegThatEndsInsideAZoneEndsAtItsLastGpsFixOutside()
    {
        var leg = new[] { MakeGpsFix(_t0, 0.4, -30), MakeGpsFix(_t0.AddHours(1), 0.3, -30), MakeGpsFix(_t0.AddHours(2), 0.01, -30), MakeGpsFix(_t0.AddHours(3), 0.0, -30) };

        var result = Build([.. leg, .. Far()], zones: new PrivacyZoneArea(0, -30, 5));

        var passage = Assert.Single(result.Passages);
        Assert.Equal(_t0.AddHours(1), passage.EndedAt);
    }

    [Fact]
    public void AZoneCentredOnAGpsFixRemovesThatGpsFixAndTheRunsAroundItAreNotJoined()
    {
        var leg = new[] { MakeGpsFix(_t0, 0.2, -30), MakeGpsFix(_t0.AddHours(1), 0.15, -30), MakeGpsFix(_t0.AddHours(2), 0.0, -30), MakeGpsFix(_t0.AddHours(3), -0.15, -30), MakeGpsFix(_t0.AddHours(4), -0.2, -30) };

        var result = Build([.. leg, .. Far()], zones: new PrivacyZoneArea(0, -30, 5));

        Assert.Equal(2, result.Passages.Count);
        Assert.Equal(1, result.ZoneGpsFixesRemoved);
        Assert.True(result.Passages[0].EndedAt < result.Passages[1].StartedAt);
    }

    [Fact]
    public void ThePublishedDistanceIsTheLengthOfThePublishedPieceNotOfTheWholeLeg()
    {
        var leg = CrossingLeg(_t0);

        var result = Build([.. leg, .. Far()], zones: _zone);

        var whole = TrackSimplifier.LengthMetres(leg);
        Assert.Equal(2, result.Passages.Count);
        Assert.All(result.Passages, passage => Assert.InRange(passage.DistanceM, 1, whole * 0.5));
        var published = result.Passages[0].Points.Select(point => MakeGpsFix(point.Time, point.Latitude, point.Longitude)).ToList();
        Assert.InRange(Math.Abs(TrackSimplifier.LengthMetres(published) - result.Passages[0].DistanceM), 0, 25);
    }

    [Fact]
    public void TheHoldBackAppliesToAPieceThatNowEndsNearTheNewestGpsFix()
    {
        // The leg ends far from the newest GPS fix, but the zone cuts it so the first piece ends near the newest GPS fix.
        var leg = Enumerable.Range(0, 11).Select(stepIdx => MakeGpsFix(_t0.AddMinutes(stepIdx * 20), stepIdx * 0.05, -30)).ToList();
        var newestNear = Leg(_t0.AddDays(5), 0.18, -30.0);

        var result = Build([.. leg, .. newestNear], zones: new PrivacyZoneArea(0.3, -30, 6));

        Assert.Empty(result.Passages);
    }

    [Fact]
    public void ASimplifiedVertexIsNeverInsideAZone()
    {
        var curved = Enumerable.Range(0, 400)
            .Select(stepIdx => MakeGpsFix(_t0.AddMinutes(stepIdx * 5), Math.Sin(stepIdx / 20.0) * 0.4, -30 + stepIdx * 0.0005))
            .ToList();
        var zone = new PrivacyZoneArea(0, -29.9, 8);

        var result = Build([.. curved, .. Far()], zones: zone);

        Assert.NotEmpty(result.Passages);
        Assert.All(result.Passages.SelectMany(passage => passage.Points), point =>
            Assert.True(TrackSimplifier.DistanceMetres(point.Latitude, point.Longitude, zone.Latitude, zone.Longitude) > zone.RadiusNm * 1852));
    }

    [Fact]
    public void TheOutputHasNoFieldThatRevealsAZone()
    {
        var result = Build(CrossingLeg(_t0).Concat(Far()).ToList(), zones: _zone);

        var json = JsonSerializer.Serialize(result.Passages);

        foreach (var forbidden in new[] { "zone", "trim", "gap", "removed", "Name", "radius" })
        {
            Assert.DoesNotContain(forbidden, json, StringComparison.OrdinalIgnoreCase);
        }

        using var document = JsonDocument.Parse(json);
        Assert.All(document.RootElement.EnumerateArray(), element =>
            Assert.Equal(["DistanceM", "EndedAt", "Points", "StartedAt"], element.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal)));
    }
}
