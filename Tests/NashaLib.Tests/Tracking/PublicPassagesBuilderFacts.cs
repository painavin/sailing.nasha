/*
 * Module Name
 *
 *      PublicPassagesBuilderFacts.cs
 *
 * Abstract
 *
 *      What the public may see (S3, S4, S9): the latest leg never, nothing newer than the delay, nothing ending near the
 *      newest fix (the feed may be stale), privacy zones trimmed out with no join across them, a point cap, and no trace
 *      of any fix outside the public legs. Made-up open-ocean positions only.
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

    private static PositionFix Fix(DateTimeOffset time, double lat, double lon, bool valid = true) =>
        new(Vessels.Nasha, "sample", FixSourceKind.Import, $"f{++_id}", time, lat, lon, valid);

    // Five fixes an hour apart, drifting north in 0.05 degree steps (about 3 nm): a leg of about 12 nm.
    private static List<PositionFix> Leg(DateTimeOffset start, double lat, double lon, int count = 5) =>
        [.. Enumerable.Range(0, count).Select(stepIdx => Fix(start.AddHours(stepIdx), lat + stepIdx * 0.05, lon))];

    // Legs a day apart, each 2 degrees of longitude (about 120 nm) from the last.
    private static List<PositionFix> Legs(int count) =>
        [.. Enumerable.Range(0, count).SelectMany(legIdx => Leg(_t0.AddDays(legIdx), 0, -30 + legIdx * 2))];

    private static PublicPassagesResult Build(IReadOnlyList<PositionFix> fixes, DateTimeOffset? cutoff = null, double holdBackNm = 25, params PrivacyZoneArea[] zones) =>
        PublicPassagesBuilder.Build(PublicPassagesInput.Request(fixes, _since, cutoff ?? _farFuture, holdBackNm: holdBackNm, zones: zones));

    [Fact]
    public void AnEmptyStoreOrNothingAfterTheStartGivesAnEmptyList()
    {
        Assert.Empty(Build([]).Passages);
        Assert.Empty(Build([Fix(new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero), 1, 1), Fix(new DateTimeOffset(2020, 1, 1, 1, 0, 0, TimeSpan.Zero), 1.1, 1)]).Passages);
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
        var fixes = Legs(3);
        var endOfSecond = _t0.AddDays(1).AddHours(4);

        var onTheCutoff = Build(fixes, endOfSecond);
        var aMillisecondBefore = Build(fixes, endOfSecond.AddMilliseconds(-1));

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
    public void ALegEndingWithinTheHoldBackOfTheNewestFixIsHeldBackAndOneExactlyAtItIsToo()
    {
        var near = Leg(_t0, 0, -30);
        var latest = Leg(_t0.AddDays(1), 0.3, -30);
        // The nearest point of the latest leg to the end of the near leg: its first fix.
        var metres = TrackSimplifier.DistanceMetres(near[^1], latest[0]);
        var fixes = near.Concat(latest).ToList();

        var exactly = Build(fixes, holdBackNm: metres / 1852 * (1 + 1e-12));
        var justInside = Build(fixes, holdBackNm: metres / 1852 * (1 - 1e-9));

        Assert.Empty(exactly.Passages);
        Assert.Equal(1, exactly.WithheldNearLatestFix);
        Assert.Single(justInside.Passages);
    }

    [Fact]
    public void AZeroHoldBackStillHidesALegEndingOnTheNewestFixPosition()
    {
        var first = Leg(_t0, 0, -30);
        var second = Leg(_t0.AddDays(1), 0, -30);

        var result = Build([.. first, .. second], holdBackNm: 0);

        Assert.Empty(result.Passages);
        Assert.Equal(1, result.WithheldNearLatestFix);
    }

    [Fact]
    public void ThePreviousLegEndingWhereTheLastOneEndsIsHeldBackToo()
    {
        var first = Leg(_t0, 0, -30);
        var second = Leg(_t0.AddDays(1), 1, -31);
        second.Add(Fix(first[^1].Time.AddDays(1).AddHours(1), first[^1].Latitude, first[^1].Longitude));

        var result = Build([.. first, .. second]);

        Assert.Empty(result.Passages);
    }

    [Fact]
    public void AStaleFeedUsesTheNewestFixAsTheReferenceNotTheClock()
    {
        // The clock is years past every fix; the newest fix is still what the hold-back is measured from.
        var result = Build(Legs(3), _farFuture);

        Assert.Equal(2, result.Passages.Count);
        Assert.Equal(1, result.WithheldLatest);
        var near = Build([.. Leg(_t0, 0, -30), .. Leg(_t0.AddDays(1), 0.1, -30)], _farFuture);
        Assert.Empty(near.Passages);
    }

    [Fact]
    public void ANewestFixThatIsALonePingStillHoldsBackLegsNearIt()
    {
        var fixes = Legs(2).Concat([Fix(_t0.AddDays(5), 0.1, -30)]).ToList();

        var result = Build(fixes);

        Assert.Equal(1, result.DroppedTooShort);
        // The first leg ends about 5 nm from the lone ping, inside the hold-back.
        Assert.Empty(result.Passages);
    }

    [Fact]
    public void InvalidFixesAndLegsOfOneFixAreDropped()
    {
        var fixes = Legs(3);
        fixes.Insert(2, Fix(_t0.AddMinutes(90), 50, 50, valid: false));
        fixes.Add(Fix(_t0.AddDays(10), 5, 5));

        var result = Build(fixes);

        Assert.DoesNotContain(result.Passages.SelectMany(passage => passage.Points), point => point.Latitude is 50 or 5);
        Assert.Equal(1, result.DroppedTooShort);
    }

    [Fact]
    public void NothingAboutAnyOtherFixIsInTheOutput()
    {
        // Distinctive withheld values: the latest leg, one newer than the cutoff, one near the newest fix.
        var old = Leg(_t0, 0, -30);
        var near = Leg(_t0.AddDays(1), 0.123456, -40);
        var recent = Leg(_t0.AddDays(2), 7.7777, -50);
        var latest = Leg(_t0.AddDays(3), 0.123457, -40.01);
        var fixes = old.Concat(near).Concat(recent).Concat(latest).ToList();

        var result = Build(fixes, _t0.AddDays(2).AddHours(1));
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

    private static PublicPassagesResult BuildRulesOff(IReadOnlyList<PositionFix> fixes, DateTimeOffset? now = null, bool openLast = false, params PrivacyZoneArea[] zones) =>
        PublicPassagesBuilder.Build(PublicPassagesInput.Request(fixes, _since, now ?? _t0.AddDays(30), now ?? _t0.AddDays(30), holdBackNm: 500, zones: zones, rulesOff: true, openLast: openLast));

    [Fact]
    public void WithTheRulesOffEveryLegIsPublicIncludingTheLatestAndTheOpenOne()
    {
        var fixes = Legs(3);

        var closed = BuildRulesOff(fixes);
        var open = BuildRulesOff(fixes, openLast: true);

        Assert.Equal(3, closed.Passages.Count);
        Assert.Equal(3, open.Passages.Count);
        Assert.Equal((0, 0, 0), (closed.WithheldLatest, closed.WithheldTooRecent, closed.WithheldNearLatestFix));
        Assert.Equal(fixes[^1].Time, closed.Passages[^1].EndedAt);
    }

    [Fact]
    public void WithTheRulesOffZonesAndTheHoldBackAreIgnored()
    {
        var zone = new PrivacyZoneArea(0.1, -30, 50);
        var fixes = Legs(2);

        var on = Build(fixes, null, 500, zone);
        var off = BuildRulesOff(fixes, zones: zone);

        Assert.Empty(on.Passages);
        Assert.Equal(2, off.Passages.Count);
        Assert.Equal(0, off.ZoneFixesRemoved);
    }

    [Fact]
    public void WithTheRulesOffAFixDatedPastTheClockToleranceIsLeftOutButTheRestStays()
    {
        var now = _t0.AddHours(10);
        var fixes = Leg(_t0, 0, -30);
        fixes.Add(Fix(now.AddHours(1), 0.3, -30));

        var result = BuildRulesOff(fixes, now);

        var passage = Assert.Single(result.Passages);
        Assert.Equal(fixes[4].Time, passage.EndedAt);
        Assert.DoesNotContain(passage.Points, point => point.Time > now);
    }

    [Fact]
    public void WithTheRulesOffThePositionsAreStillRoundedAndTheCapsStillHold()
    {
        var zigzag = Enumerable.Range(0, 2000)
            .Select(stepIdx => Fix(_t0.AddMinutes(stepIdx), 0.00004567 + (stepIdx % 2 == 0 ? 0 : 0.0004) + stepIdx * 0.0005, -30.00004567))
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
            .Select(stepIdx => Fix(_t0.AddMinutes(stepIdx), 0 + (stepIdx % 2 == 0 ? 0 : 0.0004) + stepIdx * 0.0005, -30))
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
        var fixes = Enumerable.Range(0, PublicPassagesBuilder.MaxPassages + 3).SelectMany(legIdx => Leg(_t0.AddDays(legIdx), 0, -100 + legIdx * 0.5)).ToList();

        var result = Build(fixes);

        Assert.Equal(PublicPassagesBuilder.MaxPassages, result.Passages.Count);
        Assert.Equal(2, result.DroppedOldest);
        Assert.Equal(_t0.AddDays(2), result.Passages[0].StartedAt);
    }

    // ---- S4 privacy zones ----

    private static readonly PrivacyZoneArea _zone = new(0, -30, 10);

    // Fixes 0.05 degrees (about 3 nm) apart from 0.5 south to 0.5 north of the zone centre.
    private static List<PositionFix> CrossingLeg(DateTimeOffset start) =>
        [.. Enumerable.Range(0, 21).Select(stepIdx => Fix(start.AddMinutes(stepIdx * 20), -0.5 + stepIdx * 0.05, -30))];

    private static List<PositionFix> Far() => Leg(_t0.AddDays(5), 0, 10);

    [Fact]
    public void WithNoZonesNothingChanges()
    {
        var fixes = CrossingLeg(_t0).Concat(Far()).ToList();

        var result = Build(fixes);

        Assert.Equal(0, result.ZoneFixesRemoved);
        Assert.Single(result.Passages);
        Assert.Equal(-0.5, result.Passages[0].Points[0].Latitude);
        Assert.Equal(0.5, result.Passages[0].Points[^1].Latitude);
    }

    [Fact]
    public void ACrossingLegBecomesTwoPiecesWithEveryFixInsideTheZoneGoneAndNoJoin()
    {
        var fixes = CrossingLeg(_t0).Concat(Far()).ToList();

        var result = Build(fixes, zones: _zone);

        Assert.Equal(2, result.Passages.Count);
        Assert.All(result.Passages.SelectMany(passage => passage.Points), point =>
            Assert.True(TrackSimplifier.DistanceMetres(point.Latitude, point.Longitude, 0, -30) > 10 * 1852));
        Assert.True(result.Passages[0].EndedAt < result.Passages[1].StartedAt);
        Assert.True(result.ZoneFixesRemoved > 0);
    }

    [Fact]
    public void AFixExactlyOnTheEdgeOfTheRadiusPlusMarginIsInsideAndOneJustBeyondItIsKept()
    {
        // The edge is the radius plus ZoneSegmentMarginNm and counts as inside; a real fix is never invented there.
        var edge = Fix(_t0, 0.1, -30);
        var metres = TrackSimplifier.DistanceMetres(edge.Latitude, edge.Longitude, 0, -30);
        var radiusNm = metres / 1852 - PublicPassagesBuilder.ZoneSegmentMarginNm;
        var line = new[] { Fix(_t0.AddHours(-3), 0.4, -30), Fix(_t0.AddHours(-2), 0.3, -30), Fix(_t0.AddHours(-1), 0.2, -30), edge, Fix(_t0.AddHours(1), 0.05, -30) };
        var fixes = line.Concat(Far()).ToList();

        var onTheEdge = Build(fixes, zones: new PrivacyZoneArea(0, -30, radiusNm));
        var justOutside = Build(fixes, zones: new PrivacyZoneArea(0, -30, radiusNm - 1.0 / 1852));

        Assert.DoesNotContain(onTheEdge.Passages.SelectMany(passage => passage.Points), point => point.Time == edge.Time);
        Assert.Equal(2, onTheEdge.ZoneFixesRemoved);
        Assert.Contains(justOutside.Passages.SelectMany(passage => passage.Points), point => point.Time == edge.Time);
        Assert.Equal(1, justOutside.ZoneFixesRemoved);
    }

    [Fact]
    public void ALegWhollyInsideAZoneIsDroppedAndTheOtherPassagesStay()
    {
        var inside = Leg(_t0, 0, -30);
        var other = Leg(_t0.AddDays(1), 2, -20);
        var fixes = inside.Concat(other).Concat(Far()).ToList();

        var result = Build(fixes, zones: new PrivacyZoneArea(0, -30, 15));

        var passage = Assert.Single(result.Passages);
        Assert.Equal(other[0].Time, passage.StartedAt);
        Assert.Equal(inside.Count, result.ZoneFixesRemoved);
    }

    [Fact]
    public void ALegThatLeavesAZoneAndReEntersItIsTwoPieces()
    {
        var times = Enumerable.Range(0, 9).Select(stepIdx => _t0.AddHours(stepIdx)).ToList();
        var lats = new[] { 0.5, 0.4, 0.3, 0.0, 0.3, 0.4, 0.5, 0.45, 0.4 };
        var leg = lats.Select((lat, stepIdx) => Fix(times[stepIdx], lat, -30)).ToList();
        // Zone centred on the middle, small enough that only the 0.0 fix is inside; the legs either side stay.
        var result = Build([.. leg, .. Far()], zones: new PrivacyZoneArea(0, -30, 5));

        Assert.Equal(2, result.Passages.Count);
        Assert.Equal(1, result.ZoneFixesRemoved);
    }

    [Fact]
    public void TwoOverlappingZonesRemoveTheirUnion()
    {
        var fixes = CrossingLeg(_t0).Concat(Far()).ToList();
        var first = new PrivacyZoneArea(0, -30, 6);
        var second = new PrivacyZoneArea(0.1, -30, 6);

        var one = Build(fixes, zones: first);
        var both = Build(fixes, zones: [first, second]);

        Assert.True(both.ZoneFixesRemoved > one.ZoneFixesRemoved);
        Assert.All(both.Passages.SelectMany(passage => passage.Points), point =>
        {
            Assert.True(TrackSimplifier.DistanceMetres(point.Latitude, point.Longitude, first.Latitude, first.Longitude) > 6 * 1852);
            Assert.True(TrackSimplifier.DistanceMetres(point.Latitude, point.Longitude, second.Latitude, second.Longitude) > 6 * 1852);
        });
    }

    [Fact]
    public void ABitOfLineBetweenTwoZonesIsAPieceOfItsOwnMadeOfRealFixesOnly()
    {
        // Zones of 4 nm (trimmed at 4.2 nm, 0.07 degrees) at 0.3 and 0: the 0.3 and 0.0 fixes are inside, the 0.2 and 0.15 fixes between.
        var leg = new[]
        {
            Fix(_t0, 0.5, -30), Fix(_t0.AddHours(1), 0.45, -30), Fix(_t0.AddHours(2), 0.3, -30), Fix(_t0.AddHours(3), 0.2, -30),
            Fix(_t0.AddHours(4), 0.15, -30), Fix(_t0.AddHours(5), 0.0, -30),
        };

        var result = Build([.. leg, .. Far()], zones: [new PrivacyZoneArea(0.3, -30, 4), new PrivacyZoneArea(0, -30, 4)]);

        Assert.Equal(2, result.Passages.Count);
        Assert.Equal([_t0.AddHours(3), _t0.AddHours(4)], result.Passages[1].Points.Select(point => point.Time));
        Assert.Equal([0.2, 0.15], result.Passages[1].Points.Select(point => point.Latitude));
        Assert.Equal(2, result.ZoneFixesRemoved);
    }

    [Fact]
    public void NoPublishedPointWasInventedAtAZoneEdgeEveryOneIsARealFix()
    {
        var fixes = CrossingLeg(_t0);

        var result = Build([.. fixes, .. Far()], zones: _zone);

        var real = fixes.Select(fix => (fix.Time, Math.Round(fix.Latitude, 4), Math.Round(fix.Longitude, 4))).ToHashSet();
        Assert.All(result.Passages.SelectMany(passage => passage.Points), point => Assert.Contains((point.Time, point.Latitude, point.Longitude), real));
    }

    [Fact]
    public void AChordWhoseTwoEndsAreOutsideButCrossesTheZoneSplitsTheLeg()
    {
        // 5 nm zone (5.2 nm with the margin). The run from -30.2 to -29.8 at 0.05 degrees north (3 nm) passes through it.
        var zone = new PrivacyZoneArea(0, -30, 5);
        var leg = new[] { Fix(_t0, 0.05, -30.3), Fix(_t0.AddHours(1), 0.05, -30.2), Fix(_t0.AddHours(2), 0.05, -29.8), Fix(_t0.AddHours(3), 0.05, -29.7) };

        var result = Build([.. leg, .. Far()], zones: zone);

        Assert.Equal(2, result.Passages.Count);
        Assert.Equal(1, result.ZoneSegmentSplits);
        Assert.Equal(0, result.ZoneFixesRemoved);
        Assert.Equal([_t0, _t0.AddHours(1)], result.Passages[0].Points.Select(point => point.Time));
        Assert.Equal([_t0.AddHours(2), _t0.AddHours(3)], result.Passages[1].Points.Select(point => point.Time));
    }

    [Fact]
    public void ALegThatStartsInsideAZoneStartsAtItsFirstFixOutside()
    {
        var leg = new[] { Fix(_t0, 0.0, -30), Fix(_t0.AddHours(1), 0.01, -30), Fix(_t0.AddHours(2), 0.3, -30), Fix(_t0.AddHours(3), 0.4, -30) };

        var result = Build([.. leg, .. Far()], zones: new PrivacyZoneArea(0, -30, 5));

        var passage = Assert.Single(result.Passages);
        Assert.Equal(_t0.AddHours(2), passage.StartedAt);
        Assert.Equal(2, result.ZoneFixesRemoved);
    }

    [Fact]
    public void ALegThatEndsInsideAZoneEndsAtItsLastFixOutside()
    {
        var leg = new[] { Fix(_t0, 0.4, -30), Fix(_t0.AddHours(1), 0.3, -30), Fix(_t0.AddHours(2), 0.01, -30), Fix(_t0.AddHours(3), 0.0, -30) };

        var result = Build([.. leg, .. Far()], zones: new PrivacyZoneArea(0, -30, 5));

        var passage = Assert.Single(result.Passages);
        Assert.Equal(_t0.AddHours(1), passage.EndedAt);
    }

    [Fact]
    public void AZoneCentredOnAFixRemovesThatFixAndTheRunsAroundItAreNotJoined()
    {
        var leg = new[] { Fix(_t0, 0.2, -30), Fix(_t0.AddHours(1), 0.15, -30), Fix(_t0.AddHours(2), 0.0, -30), Fix(_t0.AddHours(3), -0.15, -30), Fix(_t0.AddHours(4), -0.2, -30) };

        var result = Build([.. leg, .. Far()], zones: new PrivacyZoneArea(0, -30, 5));

        Assert.Equal(2, result.Passages.Count);
        Assert.Equal(1, result.ZoneFixesRemoved);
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
        var published = result.Passages[0].Points.Select(point => Fix(point.Time, point.Latitude, point.Longitude)).ToList();
        Assert.InRange(Math.Abs(TrackSimplifier.LengthMetres(published) - result.Passages[0].DistanceM), 0, 25);
    }

    [Fact]
    public void TheHoldBackAppliesToAPieceThatNowEndsNearTheNewestFix()
    {
        // The leg ends far from the newest fix, but the zone cuts it so the first piece ends near the newest fix.
        var leg = Enumerable.Range(0, 11).Select(stepIdx => Fix(_t0.AddMinutes(stepIdx * 20), stepIdx * 0.05, -30)).ToList();
        var newestNear = Leg(_t0.AddDays(5), 0.18, -30.0);

        var result = Build([.. leg, .. newestNear], zones: new PrivacyZoneArea(0.3, -30, 6));

        Assert.Empty(result.Passages);
    }

    [Fact]
    public void ASimplifiedVertexIsNeverInsideAZone()
    {
        var curved = Enumerable.Range(0, 400)
            .Select(stepIdx => Fix(_t0.AddMinutes(stepIdx * 5), Math.Sin(stepIdx / 20.0) * 0.4, -30 + stepIdx * 0.0005))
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
