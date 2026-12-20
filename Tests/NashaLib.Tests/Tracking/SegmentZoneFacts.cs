/*
 * Module Name
 *
 *      SegmentZoneFacts.cs
 *
 * Abstract
 *
 *      Tests: segment zone.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// The zone of a Leg or Stay (open item #87): from where it is, stored once,
// never re-judged, and nights counted in the Stay's own zone. Positions are
// made up.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public sealed class SegmentZoneFacts
{
    private static CancellationToken None => CancellationToken.None;

    // South of 1.08 degrees north is "Asia/Tokyo", further north
    // "Europe/Paris"; west of -35 is "Pacific/Kiritimati".
    private static readonly FakeZones _byPlace = new(
        (lat, lon) =>
            lon < -35 ? "Pacific/Kiritimati"
            : lat < 1.08 ? "Asia/Tokyo"
            : "Europe/Paris"
    );

    private static LegStaySplit Split(
        IEnumerable<GpsFix> gpsFixes,
        IPositionZones zones,
        string fallback = "UTC"
    ) =>
        new LegStaySplitter(zones).Split(
            Vessels.Nasha,
            [.. gpsFixes],
            new SplitRules(new SegmentOptions(), fallback)
        );

    [Fact]
    public void AStayNeedsAMidnightInTheZoneWhereItIsAndStoresThatZone()
    {
        // Tracks start at 12:00 UTC; 14 hours spans 00:00 UTC. At the
        // "Pacific/Kiritimati" place (UTC+14) the local midnight falls at 10:00
        // UTC, outside the stop.
        LegStaySplit tokyo = Split(
            new SyntheticTrack().Start().Stay(840).GpsFixes,
            _byPlace
        );
        LegStaySplit kiritimati = Split(
            new SyntheticTrack(longitude: -40).Start().Stay(840).GpsFixes,
            _byPlace
        );

        Segment stay = Assert.Single(tokyo.Segments);
        Assert.Equal(
            ("Asia/Tokyo", "Asia/Tokyo"),
            (stay.StartTimeZone, stay.EndTimeZone)
        );
        Assert.DoesNotContain(kiritimati.Segments, segment =>
            segment.Kind == SegmentKind.Stay
        );
    }

    [Fact]
    public void ALegWhoseStartAndEndAreInDifferentZonesStoresBoth()
    {
        SyntheticTrack track = new SyntheticTrack()
            .Start()
            .Stay(840)
            .Sail(120)
            .Stay(1320);

        LegStaySplit split = Split(track.GpsFixes, _byPlace);

        Segment leg = Assert.Single(split.Segments, segment =>
            segment.Kind == SegmentKind.Leg
        );
        Assert.Equal(
            ("Asia/Tokyo", "Europe/Paris"),
            (leg.StartTimeZone, leg.EndTimeZone)
        );
        List<Segment> stays =
        [
            .. split.Segments.Where(segment =>
                segment.Kind == SegmentKind.Stay
            ),
        ];
        Assert.Equal(
            ("Asia/Tokyo", "Asia/Tokyo"),
            (stays[0].StartTimeZone, stays[0].EndTimeZone)
        );
        Assert.Equal(
            ("Europe/Paris", "Europe/Paris"),
            (stays[1].StartTimeZone, stays[1].EndTimeZone)
        );
    }

    [Fact]
    public void WhenTheLookupFailsTheSettingIsUsedAndStoredAsTheZone()
    {
        // At UTC+9 the midnight of a 12:00 start is at 15:00 UTC: a 14 hour
        // stop spans it, and a 2 hour one does not. The fallback is not stored
        // as if it had been found.
        LegStaySplit spans = Split(
            new SyntheticTrack().Start().Stay(840).GpsFixes,
            FakeZones.Always(null),
            "Asia/Tokyo"
        );
        LegStaySplit short2h = Split(
            new SyntheticTrack().Start().Stay(120).GpsFixes,
            FakeZones.Always(null),
            "Asia/Tokyo"
        );

        Segment stay = Assert.Single(spans.Segments);
        Assert.Equal((null, null), (stay.StartTimeZone, stay.EndTimeZone));
        Assert.DoesNotContain(short2h.Segments, segment =>
            segment.Kind == SegmentKind.Stay
        );
    }

    [Fact]
    public void TheSettingIsNotConsultedWhenALookupAnswers()
    {
        LegStaySplit utc = Split(
            new SyntheticTrack().Start().Stay(840).GpsFixes,
            FakeZones.Always("Europe/Paris"),
            "UTC"
        );
        LegStaySplit tokyo = Split(
            new SyntheticTrack().Start().Stay(840).GpsFixes,
            FakeZones.Always("Europe/Paris"),
            "Asia/Tokyo"
        );

        Assert.Equal(utc.Segments, tokyo.Segments);
        Assert.Equal("Europe/Paris", utc.Segments[0].StartTimeZone);
    }

    [Fact]
    public async Task AChangedSettingChangesNoStoredResult()
    {
        List<GpsFix> track = new SyntheticTrack()
            .Start()
            .Stay(840)
            .Sail(120)
            .Stay(1320)
            .GpsFixes;
        PassageLogRig first = new(zones: _byPlace, fallbackZone: "UTC");
        PassageLogRig second = new(
            zones: _byPlace,
            fallbackZone: "Pacific/Auckland"
        );
        foreach (PassageLogRig rig in new[] { first, second })
        {
            await rig.WriteAsync(track);
            await rig.ProcessAsync();
        }

        Assert.Equal(await first.StoredAsync(), await second.StoredAsync());
    }

    [Fact]
    public async Task AStoredZoneIsNotRejudgedByAnOrdinaryRunAfterAPackageUpgradeAndOnlyAReprocessDerivesItAgain()
    {
        List<GpsFix> all = new SyntheticTrack()
            .Start()
            .Stay(840)
            .Sail(120)
            .Stay(1320)
            .GpsFixes;
        PassageLogRig rig = new(zones: FakeZones.Always("Asia/Tokyo"));
        await rig.WriteAsync(all.Take(all.Count - 10));
        await rig.ProcessAsync();
        rig.Upgrade(FakeZones.Always("Europe/Paris"));
        await rig.WriteAsync(all.Skip(all.Count - 10));

        await rig.ProcessAsync();

        // The open Stay is rewritten with its new GPS fixes and keeps the zone
        // it was first judged in; the closed segments are not touched at all.
        Assert.All(await rig.StoredAsync(), segment =>
            Assert.Equal(
                ("Asia/Tokyo", "Asia/Tokyo"),
                (segment.StartTimeZone, segment.EndTimeZone)
            )
        );

        await rig.ReprocessAsync();

        Assert.All(await rig.StoredAsync(), segment =>
            Assert.Equal(
                ("Europe/Paris", "Europe/Paris"),
                (segment.StartTimeZone, segment.EndTimeZone)
            )
        );
    }

    [Fact]
    public async Task ARewrittenSegmentWithoutAKnownStoredZoneTakesTheOneFromTheLookup()
    {
        List<GpsFix> all = new SyntheticTrack().Start().Stay(840).GpsFixes;
        PassageLogRig rig = new(zones: FakeZones.Always("Asia/Tokyo"));
        await rig.WriteAsync(all.Take(all.Count - 5));
        await rig.ProcessAsync();
        Segment stored = Assert.Single(await rig.StoredAsync());
        await rig.Inner.DeleteAsync(Vessels.Nasha, [stored.Id], None);
        await rig.Inner.UpsertAsync(
            Vessels.Nasha,
            [stored with { StartTimeZone = null, EndTimeZone = "Not/AZone" }],
            None
        );
        rig.Upgrade(FakeZones.Always("Europe/Paris"));
        await rig.WriteAsync(all.Skip(all.Count - 5));

        await rig.ProcessAsync();

        Segment after = Assert.Single(await rig.StoredAsync());
        Assert.Equal(
            ("Europe/Paris", "Europe/Paris"),
            (after.StartTimeZone, after.EndTimeZone)
        );
    }

    [Fact]
    public async Task AnOpenLegThatCrossesAZoneBorderInTwoRunsEndsInAnotherZoneWhileItsStartZoneStays()
    {
        FakeZones byPlace = new(
            (lat, _) => lat < 1.08 ? "Asia/Tokyo" : "Europe/Paris"
        );
        List<GpsFix> all = new SyntheticTrack()
            .Start()
            .Stay(840)
            .Sail(240)
            .GpsFixes;
        PassageLogRig rig = new(zones: byPlace);
        await rig.WriteAsync(all.Take(all.Count - 40));
        await rig.ProcessAsync();
        Segment first = (await rig.StoredAsync()).Single(segment =>
            segment.Kind == SegmentKind.Leg
        );
        await rig.WriteAsync(all.Skip(all.Count - 40));

        await rig.ProcessAsync();

        Segment second = (await rig.StoredAsync()).Single(segment =>
            segment.Kind == SegmentKind.Leg
        );
        Assert.Equal(
            ("Asia/Tokyo", "Asia/Tokyo"),
            (first.StartTimeZone, first.EndTimeZone)
        );
        Assert.Equal(
            ("Asia/Tokyo", "Europe/Paris"),
            (second.StartTimeZone, second.EndTimeZone)
        );
    }

    [Fact]
    public async Task AClosedLegKeepsItsStoredZonesAcrossRunsAndAPackageUpgrade()
    {
        FakeZones byPlace = new(
            (lat, _) => lat < 1.08 ? "Asia/Tokyo" : "Europe/Paris"
        );
        List<GpsFix> all = new SyntheticTrack()
            .Start()
            .Stay(840)
            .Sail(240)
            .Stay(1320)
            .GpsFixes;
        PassageLogRig rig = new(zones: byPlace);
        await rig.WriteAsync(all.Take(all.Count - 20));
        await rig.ProcessAsync();
        Segment leg = (await rig.StoredAsync()).Single(segment =>
            segment.Kind == SegmentKind.Leg
        );
        rig.Upgrade(FakeZones.Always("Pacific/Auckland"));
        await rig.WriteAsync(all.Skip(all.Count - 20));

        await rig.ProcessAsync();

        Segment after = (await rig.StoredAsync()).Single(segment =>
            segment.Kind == SegmentKind.Leg
        );
        Assert.Equal(
            (leg.StartTimeZone, leg.EndTimeZone),
            (after.StartTimeZone, after.EndTimeZone)
        );
        Assert.Equal(
            ("Asia/Tokyo", "Europe/Paris"),
            (after.StartTimeZone, after.EndTimeZone)
        );
    }

    private static readonly DateTimeOffset _since = new(
        2025,
        1,
        1,
        0,
        0,
        0,
        TimeSpan.Zero
    );

    private static Segment StayAt(
        DateTimeOffset start,
        DateTimeOffset end,
        string? zone
    ) =>
        LifetimeStatsCalculatorFacts.Seg(
            start,
            end,
            0,
            SegmentKind.Stay,
            false
        ) with
        {
            StayKind = StayKind.Anchor,
            StayKindSource = ValueSource.Default,
            StartTimeZone = zone,
            EndTimeZone = zone,
            Centre = new GeoPoint(1.0, -30.0),
        };

    private static int Nights(Segment stay, IPositionZones? zones = null) =>
        LifetimeStatsCalculator
            .Calculate(
                new LifetimeStatsRequest([stay], _since, _since.AddYears(2))
                {
                    Zones = zones ?? FakeZones.Always(null),
                }
            )
            .NightsAtAnchor;

    [Fact]
    public void NightsAreCountedInTheStaysOwnStoredZoneAcrossAClockChange()
    {
        // Clocks go back in New York on 2026-11-01 and forward on 2026-03-08:
        // three local midnights each way.
        Assert.Equal(
            2,
            Nights(
                StayAt(
                    new DateTimeOffset(2026, 11, 1, 3, 0, 0, TimeSpan.Zero),
                    new DateTimeOffset(2026, 11, 2, 12, 0, 0, TimeSpan.Zero),
                    "America/New_York"
                )
            )
        );
        Assert.Equal(
            3,
            Nights(
                StayAt(
                    new DateTimeOffset(2026, 3, 7, 3, 0, 0, TimeSpan.Zero),
                    new DateTimeOffset(2026, 3, 9, 12, 0, 0, TimeSpan.Zero),
                    "America/New_York"
                )
            )
        );
        DateTimeOffset start = new(2026, 5, 10, 14, 0, 0, TimeSpan.Zero);
        Assert.Equal(1, Nights(StayAt(start, start.AddHours(2), "Asia/Tokyo")));
        Assert.Equal(0, Nights(StayAt(start, start.AddHours(2), "UTC")));
    }

    [Fact]
    public void AStayWithNoStoredZoneIsCountedInTheZoneTheLookupGivesAtItsCentreAndUtcWhenItGivesNone()
    {
        DateTimeOffset start = new(2026, 5, 10, 14, 0, 0, TimeSpan.Zero);
        Segment stay = StayAt(start, start.AddHours(2), null);

        Assert.Equal(1, Nights(stay, FakeZones.Always("Asia/Tokyo")));
        Assert.Equal(0, Nights(stay, FakeZones.Always(null)));
        Assert.Equal(
            0,
            Nights(
                stay with
                {
                    StartTimeZone = "Not/AZone",
                },
                FakeZones.Always(null)
            )
        );
    }

    [Fact]
    public void TheStatsHaveNoWayToReadTheBoatTimeZoneSetting()
    {
        Assert.DoesNotContain(
            typeof(LifetimeStatsRequest).GetProperties(),
            property =>
                property.Name.Contains("BoatTimeZone", StringComparison.Ordinal)
        );
        ConstructorInfo constructor = Assert.Single(
            typeof(LifetimeStatsProcessor).GetConstructors()
        );
        Assert.DoesNotContain(constructor.GetParameters(), parameter =>
            parameter.ParameterType == typeof(SplitRulesSource)
        );
    }

    [Fact]
    public void NoApiResponseCarriesAZone()
    {
        IEnumerable<Type> contracts = typeof(NashaApi.Apis.SegmentsApi)
            .Assembly.GetTypes()
            .Concat(
                typeof(PublicPassageSet)
                    .Assembly.GetTypes()
                    .Where(type =>
                        type.Name.StartsWith("Public", StringComparison.Ordinal)
                    )
            );

        Assert.DoesNotContain(
            contracts.SelectMany(type => type.GetProperties()),
            property => property.Name is "StartTimeZone" or "EndTimeZone"
        );
    }
}
