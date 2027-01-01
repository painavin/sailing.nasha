/*
 * Module Name
 *
 *      PublicStaysFacts.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-privacy.md section 5
 *      docs/architecture/tracking/gps-fix-privacy.md section 6
 *      docs/architecture/tracking/gps-fix-privacy.md section 9
 *
 * Abstract
 *
 *      A Stay goes through the same rules as a Leg, in the same
 *      order: the cutoff, the newest and open exclusions, the hold-back from
 *      the Stay's centre, the Owner's own flag, privacy zones and their margin
 *      plus the Stay's radius, the delay-0 mode and untrusted times. Nothing
 *      but the kind, two times and one rounded position leaves. Made-up
 *      open-ocean positions only.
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

public class PublicStaysFacts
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

    private static readonly DateTimeOffset _far = new(
        2030,
        1,
        1,
        0,
        0,
        0,
        TimeSpan.Zero
    );

    // Far from every other position in these tests, so only the rule under test
    // can withhold a Stay.
    private const double FarLat = 40,
        FarLon = 50;

    private static PublicStaySegment Stay(
        DateTimeOffset start,
        double hours = 10,
        double lat = FarLat,
        double lon = FarLon,
        double radiusM = 50,
        bool open = false,
        bool visible = true,
        StayKind kind = StayKind.Anchor
    ) =>
        new(
            start,
            start.AddHours(hours),
            open,
            lat,
            lon,
            radiusM,
            kind,
            visible
        );

    // An older Stay first and a newer one last: the newer is the one the boat
    // is at, which is always withheld.
    private static PublicStaySegment Newest =>
        Stay(_t0.AddDays(100), lat: -40, lon: -50);

    private static PublicPassagesRequest Request(
        IReadOnlyList<PublicStaySegment> stays,
        DateTimeOffset? cutoff = null,
        DateTimeOffset? now = null,
        bool rulesOff = false,
        IReadOnlyList<GpsFix>? references = null,
        IReadOnlyList<PrivacyZoneArea>? zones = null,
        double holdBackNm = 25
    ) =>
        new([], references ?? [], _since, cutoff ?? _far)
        {
            Now = now,
            RulesOff = rulesOff,
            Zones = zones ?? [],
            HoldBackNm = holdBackNm,
            Stays = stays,
        };

    private static List<PublicStay> Build(PublicPassagesRequest request) =>
        [.. PublicPassagesBuilder.Build(request).Stays];

    private static GpsFix ReferenceAt(
        double lat,
        double lon,
        DateTimeOffset time
    ) =>
        new(
            Vessels.Nasha,
            "sample",
            GpsFixSourceKind.Import,
            "r",
            time,
            lat,
            lon,
            true
        );

    [Fact]
    public void AStayThatPassesEveryRuleLeavesWithOnlyWholeSecondsOneRoundedPositionAndItsKind()
    {
        PublicStaySegment stay = Stay(
            _t0.AddMilliseconds(789),
            10.5,
            12.123456789,
            -33.987654321,
            kind: StayKind.Mooring
        ) with
        {
            End = _t0.AddHours(10).AddMilliseconds(999),
        };

        PublicStay published = Assert.Single(Build(Request([stay, Newest])));

        Assert.Equal(
            new PublicStay(
                _t0,
                _t0.AddHours(10),
                12.1235,
                -33.9877,
                StayKind.Mooring
            ),
            published
        );
    }

    [Fact]
    public void TheNewestStayAndAnOpenStayAreWithheldWithTheRulesOnAndPublishedWithThemOff()
    {
        PublicStaySegment old = Stay(_t0);
        PublicStaySegment open = old with { Open = true };
        PublicStaySegment later = Newest with
        {
            Start = _t0.AddDays(1),
            End = _t0.AddDays(2),
        };

        Assert.Empty(Build(Request([old])));
        Assert.Equal(
            old.Start,
            Assert.Single(Build(Request([old], rulesOff: true))).StartedAt
        );
        Assert.Equal(
            old.Start,
            Assert.Single(Build(Request([old, Newest]))).StartedAt
        );
        Assert.Empty(Build(Request([open, later])));
        Assert.Equal(
            [open.Start, later.Start],
            Build(Request([open, later], rulesOff: true))
                .Select(stay => stay.StartedAt)
        );
    }

    [Fact]
    public void AnOpenStayEndsAtItsStoredEndSoAnOldOneIsStillWithheldWithTheRulesOnAndPublishedOff()
    {
        // The end is far before the cutoff, so only the open rule withholds it
        // (the delay test alone would let it through); at the boat's own
        // position the hold-back withholds it too.
        PublicStaySegment openAtBoat = Stay(_t0, open: true);
        GpsFix boat = ReferenceAt(FarLat, FarLon, _t0.AddDays(300));

        Assert.Empty(Build(Request([openAtBoat], references: [boat])));
        Assert.Empty(
            Build(
                Request(
                    [openAtBoat with { Open = false }, Newest],
                    references: [boat]
                )
            )
        );
        Assert.Equal(
            openAtBoat.Start,
            Assert
                .Single(
                    Build(
                        Request(
                            [openAtBoat],
                            references: [boat],
                            rulesOff: true
                        )
                    )
                )
                .StartedAt
        );
    }

    [Fact]
    public void AStayAndALegAreWithheldAndPublishedTogetherInEachModeAtTheBoatsOwnPosition()
    {
        DateTimeOffset end = _t0.AddHours(10);
        PublicLeg openLeg = new(
            _t0,
            end,
            true,
            [
                new GpsFix(
                    Vessels.Nasha,
                    "sample",
                    GpsFixSourceKind.Import,
                    "a",
                    _t0,
                    FarLat,
                    FarLon,
                    true
                ),
                new GpsFix(
                    Vessels.Nasha,
                    "sample",
                    GpsFixSourceKind.Import,
                    "b",
                    end,
                    FarLat,
                    FarLon + 0.01,
                    true
                ),
            ],
            true
        );
        PublicStaySegment openStay = Stay(_t0, open: true);

        foreach (bool rulesOff in new[] { false, true })
        {
            PublicPassagesRequest request = new([openLeg], [], _since, _far)
            {
                RulesOff = rulesOff,
                HoldBackNm = 25,
                Stays = [openStay],
            };

            PublicPassagesResult result = PublicPassagesBuilder.Build(request);

            Assert.Equal(rulesOff, result.Passages.Count == 1);
            Assert.Equal(rulesOff, result.Stays.Count == 1);
        }
    }

    [Fact]
    public void AStayIsPublicOnlyIfItEndedAtOrBeforeTheCutoff()
    {
        PublicStaySegment stay = Stay(_t0);

        Assert.Single(Build(Request([stay, Newest], cutoff: stay.End)));
        Assert.Empty(
            Build(Request([stay, Newest], cutoff: stay.End.AddMilliseconds(-1)))
        );
    }

    [Fact]
    public void AStayStartingBeforeTheStartDateIsWithheldWhole()
    {
        PublicStaySegment straddling = Stay(_since.AddHours(-1));
        PublicStaySegment onTheDate = Stay(_since, lon: 60);

        PublicStay only = Assert.Single(
            Build(Request([straddling, onTheDate, Newest]))
        );

        Assert.Equal(_since, only.StartedAt);
    }

    [Fact]
    public void AStayWithinTheHoldBackOfWhereTheBoatMayBeIsWithheldMeasuredFromItsCentreAndExactlyAtItIsToo()
    {
        PublicStaySegment stay = Stay(_t0, lat: 10, lon: 20);
        GpsFix boat = ReferenceAt(10.3, 20, _t0.AddDays(200));
        double metres = TrackSimplifier.DistanceMetres(10, 20, 10.3, 20);

        Assert.Empty(
            Build(
                Request(
                    [stay, Newest],
                    references: [boat],
                    holdBackNm: metres / 1852 * (1 + 1e-12)
                )
            )
        );
        Assert.Single(
            Build(
                Request(
                    [stay, Newest],
                    references: [boat],
                    holdBackNm: metres / 1852 * (1 - 1e-9)
                )
            )
        );
        Assert.Single(Build(Request([stay, Newest], references: [])));
    }

    [Fact]
    public void TheOwnersFlagWithholdsOnlyThatStayAndAHiddenLegNeverHidesTheStaysAtItsEnds()
    {
        PublicStaySegment hidden = Stay(_t0, visible: false);
        PublicStaySegment shown = Stay(_t0.AddDays(1), lon: 60);

        PublicStay only = Assert.Single(
            Build(Request([hidden, shown, Newest]))
        );

        Assert.Equal(shown.Start, only.StartedAt);

        // A Leg hidden by the Owner: the Stays either side of it are still
        // published, and the Leg stays out.
        List<GpsFix> track =
        [
            .. Enumerable
                .Range(0, 5)
                .Select(stepIdx =>
                    ReferenceAt(
                        stepIdx * 0.05,
                        -30,
                        _t0.AddDays(10).AddHours(stepIdx)
                    )
                ),
        ];
        PublicLeg hiddenLeg = new(
            track[0].Time,
            track[^1].Time,
            false,
            track,
            PublicVisible: false
        );
        PublicLeg latestLeg = new(
            _t0.AddDays(50),
            _t0.AddDays(50).AddHours(4),
            false,
            [
                .. track.Select(gpsFix =>
                    gpsFix with
                    {
                        Time = gpsFix.Time.AddDays(40),
                        Longitude = 10,
                    }
                ),
            ],
            PublicVisible: true
        );
        PublicPassagesResult result = PublicPassagesBuilder.Build(
            new PublicPassagesRequest([hiddenLeg, latestLeg], [], _since, _far)
            {
                Stays =
                [
                    Stay(_t0.AddDays(9)),
                    Stay(_t0.AddDays(11), lon: 60),
                    Newest,
                ],
            }
        );

        Assert.Empty(result.Passages);
        Assert.Equal(1, result.HiddenByOwner);
        Assert.Equal(2, result.Stays.Count);
    }

    [Fact]
    public void AStayWhoseCircleTouchesAZoneAndItsMarginIsDroppedAndOneJustOutsideIsKept()
    {
        PrivacyZoneArea zone = new(10, 20, 1);
        double limitM =
            (zone.RadiusNm + PublicPassagesBuilder.ZoneSegmentMarginNm) * 1852;
        double radiusM = 300;
        double metresPerDegree = 111_194.93;
        double edge = (limitM + radiusM) / metresPerDegree;

        // The centre is outside the zone and its margin, but the circle of the
        // Stay reaches into it.
        PublicStaySegment touching = Stay(
            _t0,
            lat: 10 + edge - 5 / metresPerDegree,
            lon: 20,
            radiusM: radiusM
        );
        PublicStaySegment outside = Stay(
            _t0,
            lat: 10 + edge + 5 / metresPerDegree,
            lon: 20,
            radiusM: radiusM
        );
        PublicStaySegment inside = Stay(_t0, lat: 10, lon: 20);

        Assert.Empty(Build(Request([touching, Newest], zones: [zone])));
        Assert.Empty(Build(Request([inside, Newest], zones: [zone])));
        Assert.Single(Build(Request([outside, Newest], zones: [zone])));
        Assert.Single(Build(Request([touching, Newest], zones: [])));
    }

    [Fact]
    public void WithTheRulesOffTheCutoffHoldBackAndZonesDoNotApplyButTheFlagStillDoesAndTheNewestAndOpenOnesAreNowPublished()
    {
        PrivacyZoneArea zone = new(10, 20, 5);
        PublicStaySegment inZone = Stay(_t0, lat: 10, lon: 20);
        PublicStaySegment recent = Stay(_t0.AddDays(2), lon: 60);
        PublicStaySegment hidden = Stay(
            _t0.AddDays(4),
            lon: 70,
            visible: false
        );
        PublicStaySegment open = Stay(_t0.AddDays(6), lon: 80, open: true);
        GpsFix boat = ReferenceAt(10.01, 20, _t0.AddDays(200));

        List<PublicStay> on = Build(
            Request(
                [inZone, recent, hidden, open, Newest],
                cutoff: _t0,
                zones: [zone],
                references: [boat]
            )
        );
        List<PublicStay> off = Build(
            Request(
                [inZone, recent, hidden, open, Newest],
                cutoff: _t0,
                zones: [zone],
                references: [boat],
                rulesOff: true
            )
        );

        Assert.Empty(on);
        Assert.Equal(
            [inZone.Start, recent.Start, open.Start, Newest.Start],
            off.Select(stay => stay.StartedAt)
        );
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AStayDatedFurtherAheadOfTheClockThanTheToleranceHasNoTrustedTimeAndIsWithheldInEveryMode(
        bool rulesOff
    )
    {
        DateTimeOffset now = _t0.AddDays(5);
        PublicStaySegment older = Stay(_t0, lon: 60);
        PublicStaySegment latest = Stay(_t0.AddDays(2), lon: 70);
        PublicStaySegment ahead = Stay(
            now.Add(PublicPassagesBuilder.FutureTolerance),
            lon: 80
        ) with
        {
            End = now.Add(PublicPassagesBuilder.FutureTolerance)
                .AddMilliseconds(1),
        };

        List<PublicStay> published = Build(
            Request([older, latest, ahead], now: now, rulesOff: rulesOff)
        );

        // The one dated ahead is not "the newest" (its time is not trusted).
        // With the rules on the real newest is withheld; off, it is published
        // as a Leg's is, and the one dated ahead is never published.
        Assert.Equal(
            rulesOff ? [older.Start, latest.Start] : [older.Start],
            published.Select(stay => stay.StartedAt)
        );
    }

    [Fact]
    public void AStayThatCannotBePlacedIsWithheldWholeAndTheOthersStayPublic()
    {
        PublicStaySegment good = Stay(_t0);
        PublicStaySegment[] bad =
        [
            Stay(_t0.AddDays(1), lat: double.NaN),
            Stay(_t0.AddDays(2), lon: double.PositiveInfinity),
            Stay(_t0.AddDays(3), lat: 91),
            Stay(_t0.AddDays(4), lon: 181),
            Stay(_t0.AddDays(5), radiusM: double.NaN),
            Stay(_t0.AddDays(6), radiusM: -1),
            Stay(_t0.AddDays(7)) with
            {
                End = _t0.AddDays(6),
            },
        ];

        PublicStay only = Assert.Single(Build(Request([good, .. bad, Newest])));

        Assert.Equal(good.Start, only.StartedAt);
    }

    [Fact]
    public void OnlyTheNewestStaysAreKeptOverTheCapAndTheyComeOldestFirst()
    {
        List<PublicStaySegment> stays =
        [
            .. Enumerable
                .Range(0, PublicPassagesBuilder.MaxPassages + 5)
                .Select(stayIdx =>
                    Stay(_t0.AddDays(stayIdx), lon: -100 + stayIdx)
                ),
        ];

        List<PublicStay> published = Build(Request([.. stays, Newest]));

        Assert.Equal(PublicPassagesBuilder.MaxPassages, published.Count);
        Assert.Equal(
            stays[^PublicPassagesBuilder.MaxPassages].Start,
            published[0].StartedAt
        );
        Assert.Equal(
            published.Select(stay => stay.StartedAt).Order(),
            published.Select(stay => stay.StartedAt)
        );
    }

    [Fact]
    public void ABadReferencePublishesNoStayEitherAndNoStaysIsTheEmptyListNotAnError()
    {
        PublicPassagesRequest bad = Request(
            [Stay(_t0), Newest],
            references: [ReferenceAt(double.NaN, 20, _t0.AddDays(200))]
        );

        Assert.Empty(Build(bad));
        Assert.Empty(Build(Request([])));
    }

    // ---- The Leg output is byte for byte what it was, whatever Stays are
    // present

    private static PublicPassagesRequest WithStays(
        PublicPassagesRequest request,
        IReadOnlyList<PublicStaySegment> stays
    ) =>
        new(
            request.Legs,
            request.ReferenceGpsFixes,
            request.Since,
            request.Cutoff
        )
        {
            NewestSegmentEnd = request.NewestSegmentEnd,
            Now = request.Now,
            HoldBackNm = request.HoldBackNm,
            RulesOff = request.RulesOff,
            Zones = request.Zones,
            Stays = stays,
        };

    public static TheoryData<string> Scenarios =>
        PublicPassagesNoChangeFacts.Scenarios;

    [Theory]
    [MemberData(nameof(Scenarios))]
    public void TheLegOutputHasTheSameFingerprintWithEveryKindOfStayPresent(
        string name
    )
    {
        // Stays everywhere: old, recent, open, hidden, inside a zone, ahead of
        // the clock, on top of a leg.
        List<PublicStaySegment> stays =
        [
            Stay(_t0.AddDays(-5)),
            Stay(_t0.AddHours(5), lat: 0.1, lon: -30),
            Stay(
                _t0.AddDays(1).AddHours(5),
                lat: 0.1,
                lon: -28,
                visible: false
            ),
            Stay(_t0.AddDays(2).AddHours(5), lat: 0.1, lon: -26, open: true),
            Stay(_t0.AddDays(3).AddHours(5), lat: 0.1, lon: -24),
            Stay(_t0.AddDays(70), lat: 0.1, lon: -22),
            Stay(_t0.AddDays(80), lat: 0.1, lon: -22, radiusM: double.NaN),
        ];

        Assert.Equal(
            PublicPassagesNoChangeFacts.Expected[name],
            PublicPassagesNoChangeFacts.Fingerprint(
                PublicPassagesNoChangeFacts.Run(name, request =>
                    WithStays(request, stays)
                )
            )
        );
    }
}
