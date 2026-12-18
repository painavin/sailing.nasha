/*
 * Module Name
 *
 *      PublicPassagesBuilderFacts.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-privacy.md section 5
 *      docs/architecture/tracking/gps-fix-privacy.md section 6
 *      docs/architecture/tracking/timelapse.md section 1
 *
 * Abstract
 *
 *      What the public may see: the latest leg never, nothing newer than the
 *      delay, nothing ending near the newest GPS fix (the feed may be stale),
 *      privacy zones trimmed out with no join across them, a point cap, and no
 *      trace of any GPS fix outside the public legs. Made-up open-ocean
 *      positions only.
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
        double lon,
        bool valid = true
    ) =>
        new(
            Vessels.Nasha,
            "sample",
            GpsFixSourceKind.Import,
            $"f{++_id}",
            time,
            lat,
            lon,
            valid
        );

    // Five GPS fixes an hour apart, drifting north in 0.05 degree steps (about
    // 3 nm): a leg of about 12 nm.
    private static List<GpsFix> Leg(
        DateTimeOffset start,
        double lat,
        double lon,
        int count = 5
    ) =>
        [
            .. Enumerable
                .Range(0, count)
                .Select(stepIdx =>
                    MakeGpsFix(
                        start.AddHours(stepIdx),
                        lat + stepIdx * 0.05,
                        lon
                    )
                ),
        ];

    // Legs a day apart, each 2 degrees of longitude (about 120 nm) from the
    // last.
    private static List<GpsFix> Legs(int count) =>
        [
            .. Enumerable
                .Range(0, count)
                .SelectMany(legIdx =>
                    Leg(_t0.AddDays(legIdx), 0, -30 + legIdx * 2)
                ),
        ];

    private static PublicPassagesResult Build(
        IReadOnlyList<GpsFix> gpsFixes,
        DateTimeOffset? cutoff = null,
        double holdBackNm = 25,
        params PrivacyZoneArea[] zones
    ) =>
        PublicPassagesBuilder.Build(
            PublicPassagesInput.Request(
                gpsFixes,
                _since,
                cutoff ?? _farFuture,
                holdBackNm: holdBackNm,
                zones: zones
            )
        );

    [Fact]
    public void AnEmptyStoreOrNothingAfterTheStartGivesAnEmptyList()
    {
        Assert.Empty(Build([]).Passages);
        Assert.Empty(
            Build([
                MakeGpsFix(
                    new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero),
                    1,
                    1
                ),
                MakeGpsFix(
                    new DateTimeOffset(2020, 1, 1, 1, 0, 0, TimeSpan.Zero),
                    1.1,
                    1
                ),
            ]).Passages
        );
    }

    [Fact]
    public void OneLegOnlyIsTheLatestAndIsHidden()
    {
        PublicPassagesResult result = Build(Legs(1));

        Assert.Empty(result.Passages);
        Assert.Equal(1, result.WithheldLatest);
    }

    [Fact]
    public void TwoLegsShowTheFirstAndNeverTheLatest()
    {
        PublicPassagesResult result = Build(Legs(2));

        PublicPassage passage = Assert.Single(result.Passages);
        Assert.Equal(_t0, passage.StartedAt);
        Assert.Equal(_t0.AddHours(4), passage.EndedAt);
        Assert.Equal(1, result.WithheldLatest);
    }

    [Fact]
    public void ALegIsPublicOnlyIfItEndedAtOrBeforeTheCutoff()
    {
        List<GpsFix> gpsFixes = Legs(3);
        DateTimeOffset endOfSecond = _t0.AddDays(1).AddHours(4);

        PublicPassagesResult onTheCutoff = Build(gpsFixes, endOfSecond);
        PublicPassagesResult aMillisecondBefore = Build(
            gpsFixes,
            endOfSecond.AddMilliseconds(-1)
        );

        Assert.Equal(2, onTheCutoff.Passages.Count);
        Assert.Single(aMillisecondBefore.Passages);
        Assert.Equal(1, aMillisecondBefore.WithheldTooRecent);
    }

    [Fact]
    public void ANewerLegThanTheCutoffIsNeverPublishedEvenWhenItIsNotTheLatest()
    {
        PublicPassagesResult result = Build(
            Legs(4),
            _t0.AddDays(1).AddHours(4)
        );

        Assert.Equal(2, result.Passages.Count);
        Assert.Equal(1, result.WithheldTooRecent);
        Assert.Equal(1, result.WithheldLatest);
    }

    [Fact]
    public void ALegEndingWithinTheHoldBackOfTheNewestGpsFixIsHeldBackAndOneExactlyAtItIsToo()
    {
        List<GpsFix> near = Leg(_t0, 0, -30);
        List<GpsFix> latest = Leg(_t0.AddDays(1), 0.3, -30);
        // The nearest point of the latest leg to the end of the near leg: its
        // first GPS fix.
        double metres = TrackSimplifier.DistanceMetres(near[^1], latest[0]);
        List<GpsFix> gpsFixes = near.Concat(latest).ToList();

        PublicPassagesResult exactly = Build(
            gpsFixes,
            holdBackNm: metres / 1852 * (1 + 1e-12)
        );
        PublicPassagesResult justInside = Build(
            gpsFixes,
            holdBackNm: metres / 1852 * (1 - 1e-9)
        );

        Assert.Empty(exactly.Passages);
        Assert.Equal(1, exactly.WithheldNearLatestGpsFix);
        Assert.Single(justInside.Passages);
    }

    [Fact]
    public void AZeroHoldBackStillHidesALegEndingOnTheNewestGpsFixPosition()
    {
        List<GpsFix> first = Leg(_t0, 0, -30);
        List<GpsFix> second = Leg(_t0.AddDays(1), 0, -30);

        PublicPassagesResult result = Build(
            [.. first, .. second],
            holdBackNm: 0
        );

        Assert.Empty(result.Passages);
        Assert.Equal(1, result.WithheldNearLatestGpsFix);
    }

    [Fact]
    public void ThePreviousLegEndingWhereTheLastOneEndsIsHeldBackToo()
    {
        List<GpsFix> first = Leg(_t0, 0, -30);
        List<GpsFix> second = Leg(_t0.AddDays(1), 1, -31);
        second.Add(
            MakeGpsFix(
                first[^1].Time.AddDays(1).AddHours(1),
                first[^1].Latitude,
                first[^1].Longitude
            )
        );

        PublicPassagesResult result = Build([.. first, .. second]);

        Assert.Empty(result.Passages);
    }

    [Fact]
    public void AStaleFeedUsesTheNewestGpsFixAsTheReferenceNotTheClock()
    {
        // The clock is years past every GPS fix; the newest GPS fix is still
        // what the hold-back is measured from.
        PublicPassagesResult result = Build(Legs(3), _farFuture);

        Assert.Equal(2, result.Passages.Count);
        Assert.Equal(1, result.WithheldLatest);
        PublicPassagesResult near = Build(
            [.. Leg(_t0, 0, -30), .. Leg(_t0.AddDays(1), 0.1, -30)],
            _farFuture
        );
        Assert.Empty(near.Passages);
    }

    [Fact]
    public void ANewestGpsFixThatIsALonePingStillHoldsBackLegsNearIt()
    {
        List<GpsFix> gpsFixes = Legs(2)
            .Concat([MakeGpsFix(_t0.AddDays(5), 0.1, -30)])
            .ToList();

        PublicPassagesResult result = Build(gpsFixes);

        Assert.Equal(1, result.DroppedTooShort);
        // The first leg ends about 5 nm from the lone ping, inside the
        // hold-back.
        Assert.Empty(result.Passages);
    }

    [Fact]
    public void InvalidGpsFixesAndLegsOfOneGpsFixAreDropped()
    {
        List<GpsFix> gpsFixes = Legs(3);
        gpsFixes.Insert(
            2,
            MakeGpsFix(_t0.AddMinutes(90), 50, 50, valid: false)
        );
        gpsFixes.Add(MakeGpsFix(_t0.AddDays(10), 5, 5));

        PublicPassagesResult result = Build(gpsFixes);

        Assert.DoesNotContain(
            result.Passages.SelectMany(passage => passage.Points),
            point => point.Latitude is 50 or 5
        );
        Assert.Equal(1, result.DroppedTooShort);
    }

    [Fact]
    public void NothingAboutAnyOtherGpsFixIsInTheOutput()
    {
        // Distinctive withheld values: the latest leg, one newer than the
        // cutoff, one near the newest GPS fix.
        List<GpsFix> old = Leg(_t0, 0, -30);
        List<GpsFix> near = Leg(_t0.AddDays(1), 0.123456, -40);
        List<GpsFix> recent = Leg(_t0.AddDays(2), 7.7777, -50);
        List<GpsFix> latest = Leg(_t0.AddDays(3), 0.123457, -40.01);
        List<GpsFix> gpsFixes = old.Concat(near)
            .Concat(recent)
            .Concat(latest)
            .ToList();

        PublicPassagesResult result = Build(
            gpsFixes,
            _t0.AddDays(2).AddHours(1)
        );
        string json = JsonSerializer.Serialize(result.Passages);

        Assert.Single(result.Passages);
        Assert.DoesNotContain("0.12345", json, StringComparison.Ordinal);
        Assert.DoesNotContain("7.77", json, StringComparison.Ordinal);
        Assert.DoesNotContain(
            _t0.AddDays(2)
                .ToString(
                    "yyyy-MM-dd",
                    System.Globalization.CultureInfo.InvariantCulture
                ),
            json,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            _t0.AddDays(3)
                .ToString(
                    "yyyy-MM-dd",
                    System.Globalization.CultureInfo.InvariantCulture
                ),
            json,
            StringComparison.Ordinal
        );
        foreach (GpsFix withheld in near.Concat(recent).Concat(latest))
        {
            Assert.DoesNotContain(
                result.Passages.SelectMany(passage => passage.Points),
                point => point.Time == withheld.Time
            );
        }
    }

    // ---- Delay 0: the public privacy rules are off ----

    private static PublicPassagesResult BuildRulesOff(
        IReadOnlyList<GpsFix> gpsFixes,
        DateTimeOffset? now = null,
        bool openLast = false,
        params PrivacyZoneArea[] zones
    ) =>
        PublicPassagesBuilder.Build(
            PublicPassagesInput.Request(
                gpsFixes,
                _since,
                now ?? _t0.AddDays(30),
                now ?? _t0.AddDays(30),
                holdBackNm: 500,
                zones: zones,
                rulesOff: true,
                openLast: openLast
            )
        );

    [Fact]
    public void WithTheRulesOffEveryLegIsPublicIncludingTheLatestAndTheOpenOne()
    {
        List<GpsFix> gpsFixes = Legs(3);

        PublicPassagesResult closed = BuildRulesOff(gpsFixes);
        PublicPassagesResult open = BuildRulesOff(gpsFixes, openLast: true);

        Assert.Equal(3, closed.Passages.Count);
        Assert.Equal(3, open.Passages.Count);
        Assert.Equal(
            (0, 0, 0),
            (
                closed.WithheldLatest,
                closed.WithheldTooRecent,
                closed.WithheldNearLatestGpsFix
            )
        );
        Assert.Equal(gpsFixes[^1].Time, closed.Passages[^1].EndedAt);
    }

    [Fact]
    public void WithTheRulesOffZonesAndTheHoldBackAreIgnored()
    {
        PrivacyZoneArea zone = new(0.1, -30, 50);
        List<GpsFix> gpsFixes = Legs(2);

        PublicPassagesResult on = Build(gpsFixes, null, 500, zone);
        PublicPassagesResult off = BuildRulesOff(gpsFixes, zones: zone);

        Assert.Empty(on.Passages);
        Assert.Equal(2, off.Passages.Count);
        Assert.Equal(0, off.ZoneGpsFixesRemoved);
    }

    [Fact]
    public void WithTheRulesOffAGpsFixDatedPastTheClockToleranceIsLeftOutButTheRestStays()
    {
        DateTimeOffset now = _t0.AddHours(10);
        List<GpsFix> gpsFixes = Leg(_t0, 0, -30);
        gpsFixes.Add(MakeGpsFix(now.AddHours(1), 0.3, -30));

        PublicPassagesResult result = BuildRulesOff(gpsFixes, now);

        PublicPassage passage = Assert.Single(result.Passages);
        Assert.Equal(gpsFixes[4].Time, passage.EndedAt);
        Assert.DoesNotContain(passage.Points, point => point.Time > now);
    }

    [Fact]
    public void WithTheRulesOffThePositionsAreStillRoundedAndTheCapsStillHold()
    {
        List<GpsFix> zigzag = Enumerable
            .Range(0, 2000)
            .Select(stepIdx =>
                MakeGpsFix(
                    _t0.AddMinutes(stepIdx),
                    0.00004567
                        + (stepIdx % 2 == 0 ? 0 : 0.0004)
                        + stepIdx * 0.0005,
                    -30.00004567
                )
            )
            .ToList();

        PublicPassagesResult result = BuildRulesOff(zigzag);

        PublicPassage passage = Assert.Single(result.Passages);
        Assert.InRange(
            passage.Points.Count,
            2,
            PublicPassagesBuilder.MaxPointsPerPassage
        );
        Assert.All(passage.Points, point =>
            Assert.Equal(Math.Round(point.Latitude, 4), point.Latitude)
        );
        Assert.All(passage.Points, point =>
            Assert.Equal(0, point.Time.Millisecond)
        );
    }

    [Fact]
    public void WithTheRulesOnNothingChangesFromBefore()
    {
        PublicPassagesResult result = Build(Legs(3));

        Assert.Equal(2, result.Passages.Count);
        Assert.Equal(1, result.WithheldLatest);
    }

    [Fact]
    public void ThePublicTypesCarryExactlyTheAllowedFields()
    {
        Assert.Equal(
            ["DistanceM", "EndedAt", "Points", "StartedAt", "Title"],
            Names(typeof(PublicPassage))
        );
        Assert.Equal(
            ["Latitude", "Longitude", "Time"],
            Names(typeof(PublicPoint))
        );
        Assert.Equal(
            ["Passages", "RulesOff", "Stays"],
            Names(typeof(PublicPassageSet))
        );
        Assert.Equal(
            ["EndedAt", "Kind", "Latitude", "Longitude", "Place", "StartedAt"],
            Names(typeof(PublicStay))
        );
        Assert.Equal(
            ["Anchor", "LaidUp", "Marina", "Mooring"],
            Enum.GetNames<StayKind>().Order(StringComparer.Ordinal)
        );
    }

    private static IEnumerable<string> Names(Type type) =>
        type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(property => property.Name)
            .Where(name => name != "EqualityContract")
            .Order(StringComparer.Ordinal);

    [Fact]
    public void ALongLegIsSimplifiedToTheCapKeepingItsEndsAndTimes()
    {
        List<GpsFix> zigzag = Enumerable
            .Range(0, 2000)
            .Select(stepIdx =>
                MakeGpsFix(
                    _t0.AddMinutes(stepIdx),
                    0 + (stepIdx % 2 == 0 ? 0 : 0.0004) + stepIdx * 0.0005,
                    -30
                )
            )
            .ToList();
        List<GpsFix> later = Leg(_t0.AddDays(3), 0, -10);

        PublicPassagesResult result = Build([.. zigzag, .. later]);

        PublicPassage passage = Assert.Single(result.Passages);
        Assert.InRange(
            passage.Points.Count,
            2,
            PublicPassagesBuilder.MaxPointsPerPassage
        );
        Assert.Equal(zigzag[0].Time, passage.Points[0].Time);
        Assert.Equal(zigzag[^1].Time, passage.Points[^1].Time);
        Assert.Equal(
            passage.Points.Select(point => point.Time).Order(),
            passage.Points.Select(point => point.Time)
        );
    }

    [Fact]
    public void OnlyTheNewestPassagesAreKeptOverTheCap()
    {
        List<GpsFix> gpsFixes = Enumerable
            .Range(0, PublicPassagesBuilder.MaxPassages + 3)
            .SelectMany(legIdx =>
                Leg(_t0.AddDays(legIdx), 0, -100 + legIdx * 0.5)
            )
            .ToList();

        PublicPassagesResult result = Build(gpsFixes);

        Assert.Equal(PublicPassagesBuilder.MaxPassages, result.Passages.Count);
        Assert.Equal(2, result.DroppedOldest);
        Assert.Equal(_t0.AddDays(2), result.Passages[0].StartedAt);
    }

    // ---- gps-fix-privacy section 6 privacy zones ----

    private static readonly PrivacyZoneArea _zone = new(0, -30, 10);

    // GPS fixes 0.05 degrees (about 3 nm) apart from 0.5 south to 0.5 north of
    // the zone centre.
    private static List<GpsFix> CrossingLeg(DateTimeOffset start) =>
        [
            .. Enumerable
                .Range(0, 21)
                .Select(stepIdx =>
                    MakeGpsFix(
                        start.AddMinutes(stepIdx * 20),
                        -0.5 + stepIdx * 0.05,
                        -30
                    )
                ),
        ];

    private static List<GpsFix> Far() => Leg(_t0.AddDays(5), 0, 10);

    [Fact]
    public void WithNoZonesNothingChanges()
    {
        List<GpsFix> gpsFixes = CrossingLeg(_t0).Concat(Far()).ToList();

        PublicPassagesResult result = Build(gpsFixes);

        Assert.Equal(0, result.ZoneGpsFixesRemoved);
        Assert.Single(result.Passages);
        Assert.Equal(-0.5, result.Passages[0].Points[0].Latitude);
        Assert.Equal(0.5, result.Passages[0].Points[^1].Latitude);
    }

    [Fact]
    public void ACrossingLegBecomesTwoPiecesWithEveryGpsFixInsideTheZoneGoneAndNoJoin()
    {
        List<GpsFix> gpsFixes = CrossingLeg(_t0).Concat(Far()).ToList();

        PublicPassagesResult result = Build(gpsFixes, zones: _zone);

        Assert.Equal(2, result.Passages.Count);
        Assert.All(
            result.Passages.SelectMany(passage => passage.Points),
            point =>
                Assert.True(
                    TrackSimplifier.DistanceMetres(
                        point.Latitude,
                        point.Longitude,
                        0,
                        -30
                    )
                        > 10 * 1852
                )
        );
        Assert.True(result.Passages[0].EndedAt < result.Passages[1].StartedAt);
        Assert.True(result.ZoneGpsFixesRemoved > 0);
    }

    [Fact]
    public void AGpsFixExactlyOnTheEdgeOfTheRadiusPlusMarginIsInsideAndOneJustBeyondItIsKept()
    {
        // The edge is the radius plus ZoneSegmentMarginNm and counts as inside;
        // a real GPS fix is never invented there.
        GpsFix edge = MakeGpsFix(_t0, 0.1, -30);
        double metres = TrackSimplifier.DistanceMetres(
            edge.Latitude,
            edge.Longitude,
            0,
            -30
        );
        double radiusNm =
            metres / 1852 - PublicPassagesBuilder.ZoneSegmentMarginNm;
        GpsFix[] line = new[]
        {
            MakeGpsFix(_t0.AddHours(-3), 0.4, -30),
            MakeGpsFix(_t0.AddHours(-2), 0.3, -30),
            MakeGpsFix(_t0.AddHours(-1), 0.2, -30),
            edge,
            MakeGpsFix(_t0.AddHours(1), 0.05, -30),
        };
        List<GpsFix> gpsFixes = line.Concat(Far()).ToList();

        PublicPassagesResult onTheEdge = Build(
            gpsFixes,
            zones: new PrivacyZoneArea(0, -30, radiusNm)
        );
        PublicPassagesResult justOutside = Build(
            gpsFixes,
            zones: new PrivacyZoneArea(0, -30, radiusNm - 1.0 / 1852)
        );

        Assert.DoesNotContain(
            onTheEdge.Passages.SelectMany(passage => passage.Points),
            point => point.Time == edge.Time
        );
        Assert.Equal(2, onTheEdge.ZoneGpsFixesRemoved);
        Assert.Contains(
            justOutside.Passages.SelectMany(passage => passage.Points),
            point => point.Time == edge.Time
        );
        Assert.Equal(1, justOutside.ZoneGpsFixesRemoved);
    }

    [Fact]
    public void ALegWhollyInsideAZoneIsDroppedAndTheOtherPassagesStay()
    {
        List<GpsFix> inside = Leg(_t0, 0, -30);
        List<GpsFix> other = Leg(_t0.AddDays(1), 2, -20);
        List<GpsFix> gpsFixes = inside.Concat(other).Concat(Far()).ToList();

        PublicPassagesResult result = Build(
            gpsFixes,
            zones: new PrivacyZoneArea(0, -30, 15)
        );

        PublicPassage passage = Assert.Single(result.Passages);
        Assert.Equal(other[0].Time, passage.StartedAt);
        Assert.Equal(inside.Count, result.ZoneGpsFixesRemoved);
    }

    [Fact]
    public void ALegThatLeavesAZoneAndReEntersItIsTwoPieces()
    {
        List<DateTimeOffset> times = Enumerable
            .Range(0, 9)
            .Select(stepIdx => _t0.AddHours(stepIdx))
            .ToList();
        double[] lats = new[] { 0.5, 0.4, 0.3, 0.0, 0.3, 0.4, 0.5, 0.45, 0.4 };
        List<GpsFix> leg = lats.Select(
                (lat, stepIdx) => MakeGpsFix(times[stepIdx], lat, -30)
            )
            .ToList();
        // Zone centred on the middle, small enough that only the 0.0 GPS fix is
        // inside; the legs either side stay.
        PublicPassagesResult result = Build(
            [.. leg, .. Far()],
            zones: new PrivacyZoneArea(0, -30, 5)
        );

        Assert.Equal(2, result.Passages.Count);
        Assert.Equal(1, result.ZoneGpsFixesRemoved);
    }

    [Fact]
    public void TwoOverlappingZonesRemoveTheirUnion()
    {
        List<GpsFix> gpsFixes = CrossingLeg(_t0).Concat(Far()).ToList();
        PrivacyZoneArea first = new(0, -30, 6);
        PrivacyZoneArea second = new(0.1, -30, 6);

        PublicPassagesResult one = Build(gpsFixes, zones: first);
        PublicPassagesResult both = Build(gpsFixes, zones: [first, second]);

        Assert.True(both.ZoneGpsFixesRemoved > one.ZoneGpsFixesRemoved);
        Assert.All(both.Passages.SelectMany(passage => passage.Points), point =>
        {
            Assert.True(
                TrackSimplifier.DistanceMetres(
                    point.Latitude,
                    point.Longitude,
                    first.Latitude,
                    first.Longitude
                )
                    > 6 * 1852
            );
            Assert.True(
                TrackSimplifier.DistanceMetres(
                    point.Latitude,
                    point.Longitude,
                    second.Latitude,
                    second.Longitude
                )
                    > 6 * 1852
            );
        });
    }

    [Fact]
    public void ABitOfLineBetweenTwoZonesIsAPieceOfItsOwnMadeOfRealGpsFixesOnly()
    {
        // Zones of 4 nm (trimmed at 4.2 nm, 0.07 degrees) at 0.3 and 0: the 0.3
        // and 0.0 GPS fixes are inside, the 0.2 and 0.15 GPS fixes between.
        GpsFix[] leg = new[]
        {
            MakeGpsFix(_t0, 0.5, -30),
            MakeGpsFix(_t0.AddHours(1), 0.45, -30),
            MakeGpsFix(_t0.AddHours(2), 0.3, -30),
            MakeGpsFix(_t0.AddHours(3), 0.2, -30),
            MakeGpsFix(_t0.AddHours(4), 0.15, -30),
            MakeGpsFix(_t0.AddHours(5), 0.0, -30),
        };

        PublicPassagesResult result = Build(
            [.. leg, .. Far()],
            zones:
            [
                new PrivacyZoneArea(0.3, -30, 4),
                new PrivacyZoneArea(0, -30, 4),
            ]
        );

        Assert.Equal(2, result.Passages.Count);
        Assert.Equal(
            [_t0.AddHours(3), _t0.AddHours(4)],
            result.Passages[1].Points.Select(point => point.Time)
        );
        Assert.Equal(
            [0.2, 0.15],
            result.Passages[1].Points.Select(point => point.Latitude)
        );
        Assert.Equal(2, result.ZoneGpsFixesRemoved);
    }

    [Fact]
    public void NoPublishedPointWasInventedAtAZoneEdgeEveryOneIsARealGpsFix()
    {
        List<GpsFix> gpsFixes = CrossingLeg(_t0);

        PublicPassagesResult result = Build(
            [.. gpsFixes, .. Far()],
            zones: _zone
        );

        HashSet<(DateTimeOffset Time, double, double)> real = gpsFixes
            .Select(gpsFix =>
                (
                    gpsFix.Time,
                    Math.Round(gpsFix.Latitude, 4),
                    Math.Round(gpsFix.Longitude, 4)
                )
            )
            .ToHashSet();
        Assert.All(
            result.Passages.SelectMany(passage => passage.Points),
            point =>
                Assert.Contains(
                    (point.Time, point.Latitude, point.Longitude),
                    real
                )
        );
    }

    [Fact]
    public void AChordWhoseTwoEndsAreOutsideButCrossesTheZoneSplitsTheLeg()
    {
        // 5 nm zone (5.2 nm with the margin). The run from -30.2 to -29.8 at
        // 0.05 degrees north (3 nm) passes through it.
        PrivacyZoneArea zone = new(0, -30, 5);
        GpsFix[] leg = new[]
        {
            MakeGpsFix(_t0, 0.05, -30.3),
            MakeGpsFix(_t0.AddHours(1), 0.05, -30.2),
            MakeGpsFix(_t0.AddHours(2), 0.05, -29.8),
            MakeGpsFix(_t0.AddHours(3), 0.05, -29.7),
        };

        PublicPassagesResult result = Build([.. leg, .. Far()], zones: zone);

        Assert.Equal(2, result.Passages.Count);
        Assert.Equal(1, result.ZoneSegmentSplits);
        Assert.Equal(0, result.ZoneGpsFixesRemoved);
        Assert.Equal(
            [_t0, _t0.AddHours(1)],
            result.Passages[0].Points.Select(point => point.Time)
        );
        Assert.Equal(
            [_t0.AddHours(2), _t0.AddHours(3)],
            result.Passages[1].Points.Select(point => point.Time)
        );
    }

    [Fact]
    public void ALegThatStartsInsideAZoneStartsAtItsFirstGpsFixOutside()
    {
        GpsFix[] leg = new[]
        {
            MakeGpsFix(_t0, 0.0, -30),
            MakeGpsFix(_t0.AddHours(1), 0.01, -30),
            MakeGpsFix(_t0.AddHours(2), 0.3, -30),
            MakeGpsFix(_t0.AddHours(3), 0.4, -30),
        };

        PublicPassagesResult result = Build(
            [.. leg, .. Far()],
            zones: new PrivacyZoneArea(0, -30, 5)
        );

        PublicPassage passage = Assert.Single(result.Passages);
        Assert.Equal(_t0.AddHours(2), passage.StartedAt);
        Assert.Equal(2, result.ZoneGpsFixesRemoved);
    }

    [Fact]
    public void ALegThatEndsInsideAZoneEndsAtItsLastGpsFixOutside()
    {
        GpsFix[] leg = new[]
        {
            MakeGpsFix(_t0, 0.4, -30),
            MakeGpsFix(_t0.AddHours(1), 0.3, -30),
            MakeGpsFix(_t0.AddHours(2), 0.01, -30),
            MakeGpsFix(_t0.AddHours(3), 0.0, -30),
        };

        PublicPassagesResult result = Build(
            [.. leg, .. Far()],
            zones: new PrivacyZoneArea(0, -30, 5)
        );

        PublicPassage passage = Assert.Single(result.Passages);
        Assert.Equal(_t0.AddHours(1), passage.EndedAt);
    }

    [Fact]
    public void AZoneCentredOnAGpsFixRemovesThatGpsFixAndTheRunsAroundItAreNotJoined()
    {
        GpsFix[] leg = new[]
        {
            MakeGpsFix(_t0, 0.2, -30),
            MakeGpsFix(_t0.AddHours(1), 0.15, -30),
            MakeGpsFix(_t0.AddHours(2), 0.0, -30),
            MakeGpsFix(_t0.AddHours(3), -0.15, -30),
            MakeGpsFix(_t0.AddHours(4), -0.2, -30),
        };

        PublicPassagesResult result = Build(
            [.. leg, .. Far()],
            zones: new PrivacyZoneArea(0, -30, 5)
        );

        Assert.Equal(2, result.Passages.Count);
        Assert.Equal(1, result.ZoneGpsFixesRemoved);
        Assert.True(result.Passages[0].EndedAt < result.Passages[1].StartedAt);
    }

    [Fact]
    public void ThePublishedDistanceIsTheLengthOfThePublishedPieceNotOfTheWholeLeg()
    {
        List<GpsFix> leg = CrossingLeg(_t0);

        PublicPassagesResult result = Build([.. leg, .. Far()], zones: _zone);

        double whole = TrackSimplifier.LengthMetres(leg);
        Assert.Equal(2, result.Passages.Count);
        Assert.All(result.Passages, passage =>
            Assert.InRange(passage.DistanceM, 1, whole * 0.5)
        );
        List<GpsFix> published = result
            .Passages[0]
            .Points.Select(point =>
                MakeGpsFix(point.Time, point.Latitude, point.Longitude)
            )
            .ToList();
        Assert.InRange(
            Math.Abs(
                TrackSimplifier.LengthMetres(published)
                    - result.Passages[0].DistanceM
            ),
            0,
            25
        );
    }

    [Fact]
    public void TheHoldBackAppliesToAPieceThatNowEndsNearTheNewestGpsFix()
    {
        // The leg ends far from the newest GPS fix, but the zone cuts it so the
        // first piece ends near the newest GPS fix.
        List<GpsFix> leg = Enumerable
            .Range(0, 11)
            .Select(stepIdx =>
                MakeGpsFix(_t0.AddMinutes(stepIdx * 20), stepIdx * 0.05, -30)
            )
            .ToList();
        List<GpsFix> newestNear = Leg(_t0.AddDays(5), 0.18, -30.0);

        PublicPassagesResult result = Build(
            [.. leg, .. newestNear],
            zones: new PrivacyZoneArea(0.3, -30, 6)
        );

        Assert.Empty(result.Passages);
    }

    [Fact]
    public void ASimplifiedVertexIsNeverInsideAZone()
    {
        List<GpsFix> curved = Enumerable
            .Range(0, 400)
            .Select(stepIdx =>
                MakeGpsFix(
                    _t0.AddMinutes(stepIdx * 5),
                    Math.Sin(stepIdx / 20.0) * 0.4,
                    -30 + stepIdx * 0.0005
                )
            )
            .ToList();
        PrivacyZoneArea zone = new(0, -29.9, 8);

        PublicPassagesResult result = Build([.. curved, .. Far()], zones: zone);

        Assert.NotEmpty(result.Passages);
        Assert.All(
            result.Passages.SelectMany(passage => passage.Points),
            point =>
                Assert.True(
                    TrackSimplifier.DistanceMetres(
                        point.Latitude,
                        point.Longitude,
                        zone.Latitude,
                        zone.Longitude
                    )
                        > zone.RadiusNm * 1852
                )
        );
    }

    [Fact]
    public void TheOutputHasNoFieldThatRevealsAZone()
    {
        PublicPassagesResult result = Build(
            CrossingLeg(_t0).Concat(Far()).ToList(),
            zones: _zone
        );

        string json = JsonSerializer.Serialize(result.Passages);

        foreach (
            string forbidden in new[]
            {
                "zone",
                "trim",
                "gap",
                "removed",
                "Name",
                "radius",
            }
        )
        {
            Assert.DoesNotContain(
                forbidden,
                json,
                StringComparison.OrdinalIgnoreCase
            );
        }

        using JsonDocument document = JsonDocument.Parse(json);
        Assert.All(document.RootElement.EnumerateArray(), element =>
            Assert.Equal(
                ["DistanceM", "EndedAt", "Points", "StartedAt", "Title"],
                element
                    .EnumerateObject()
                    .Select(property => property.Name)
                    .Order(StringComparer.Ordinal)
            )
        );
    }
}
