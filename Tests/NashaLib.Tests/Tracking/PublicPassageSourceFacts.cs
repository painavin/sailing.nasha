/*
 * Module Name
 *
 *      PublicPassageSourceFacts.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-privacy.md section 5
 *      docs/architecture/tracking/gps-fix-privacy.md section 9
 *      docs/architecture/tracking/timelapse.md section 1
 *      docs/architecture/mapping/basemap-and-places.md#kinds
 *
 * Abstract
 *
 *      The request-time public source (gps-fix-privacy section 5 to
 *      gps-fix-privacy section 9 and timelapse section 1): the rules apply to
 *      the stored Legs on every call, so a hidden Leg, a new closed Leg or a
 *      changed zone, delay or hold-back shows at once, with no step 2. The
 *      newest GPS fix (not the clock) is the reference, and anything unreadable
 *      or missing fails closed. Made-up open-ocean positions only.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NashaApi.Apis;
using NashaLib.Common;
using NashaLib.Logbook;
using NashaLib.Settings;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public sealed class PublicPassageSourceFacts
{
    private static readonly DateTimeOffset _now = new(
        2026,
        12,
        10,
        12,
        0,
        0,
        TimeSpan.Zero
    );

    private static CancellationToken None => CancellationToken.None;

    private readonly InMemoryGpsFixStore _gpsFixes = new();

    private ISegmentStore _segments = new InMemorySegmentStore();

    private readonly FakeTimeProvider _time = new(_now);

    private PublicPassageSource Source(
        PublicTrackingOptions? options = null,
        MutableMonitor? monitor = null
    ) =>
        new(
            _gpsFixes,
            _segments,
            (IOptionsMonitor<PublicTrackingOptions>?)monitor
                ?? new TestOptionsMonitor<PublicTrackingOptions>(
                    options ?? OneZone()
                ),
            new TestOptionsMonitor<LifetimeStatsOptions>(
                new LifetimeStatsOptions
                {
                    Since = new DateTimeOffset(
                        2026,
                        1,
                        1,
                        0,
                        0,
                        0,
                        TimeSpan.Zero
                    ),
                }
            ),
            TestRules.Source(),
            new SettingsReader(new InMemorySettingsStore(), _time),
            _time
        );

    private static GpsFix MakeGpsFix(
        string id,
        DateTimeOffset time,
        double lat,
        double lon
    ) =>
        new(
            Vessels.Nasha,
            "test",
            GpsFixSourceKind.Import,
            id,
            time,
            lat,
            lon,
            true
        );

    // Four GPS fixes an hour apart drifting north by 0.05 degrees, and the
    // segment that covers them.
    private async Task SeedLegAsync(
        string id,
        DateTimeOffset start,
        double lat,
        double lon,
        bool open = false,
        SegmentKind kind = SegmentKind.Leg
    )
    {
        List<GpsFix> gpsFixes = Enumerable
            .Range(0, 4)
            .Select(stepIdx =>
                MakeGpsFix(
                    $"{id}{stepIdx}",
                    start.AddHours(stepIdx),
                    lat + stepIdx * 0.05,
                    lon
                )
            )
            .ToList();
        Assert.True((await _gpsFixes.WriteAsync(gpsFixes, None)).IsSuccess);
        Segment segment = LifetimeStatsCalculatorFacts.Seg(
            start,
            start.AddHours(3),
            10_000,
            kind,
            open
        );
        Assert.True(
            (
                await _segments.UpsertAsync(Vessels.Nasha, [segment], None)
            ).IsSuccess
        );
    }

    // Three legs a few days apart in the open ocean: the latest is the third.
    private async Task SeedAsync()
    {
        for (int legIdx = 0; legIdx < 3; legIdx++)
        {
            await SeedLegAsync(
                $"l{legIdx}s",
                _now.AddDays(-20 + legIdx * 3),
                0,
                -30 + legIdx * 3
            );
        }
    }

    private static string FirstLegId =>
        Segment.IdOf(Vessels.Nasha, SegmentKind.Leg, _now.AddDays(-20));

    [Fact]
    public async Task TheNewestGpsFixNotTheClockIsTheReferenceForTheHoldBack()
    {
        await SeedAsync();
        // The feed went quiet 17 months ago: the clock is far ahead, the newest
        // GPS fix is still the reference.
        _time.Advance(TimeSpan.FromDays(500));

        PublicPassageSet run = (
            await Source().GetAsync(Vessels.Nasha, None)
        ).Value;

        Assert.Equal(2, run.Passages.Count);
    }

    [Fact]
    public async Task StaleSegmentsAreSafeBecauseTheNewestGpsFixIsReadSeparatelyAsTheReference()
    {
        // The segments end days ago, but the boat has since come back to where
        // the first leg ended: a GPS fix newer than every segment, near that
        // leg's end. Nothing in the segments says so; the newest GPS fix does.
        await SeedAsync();
        await _gpsFixes.WriteAsync(
            [
                MakeGpsFix("now1", _now.AddHours(-30), 0.16, -30),
                MakeGpsFix("now2", _now.AddHours(-29), 0.16, -29.99),
            ],
            None
        );

        PublicPassageSet run = (
            await Source().GetAsync(Vessels.Nasha, None)
        ).Value;

        Assert.Single(run.Passages);
        Assert.DoesNotContain(
            run.Passages.SelectMany(passage => passage.Points),
            point => point.Longitude == -30
        );
    }

    [Fact]
    public async Task AGpsFixNewerThanTheCutoffOnAnEarlierDayThanTheNewestGpsFixStillHoldsALegBack()
    {
        // Old leg A, a later leg B far away (the latest). A GPS fix 20 h ago
        // sits next to A's end; the newest GPS fix, an hour ago, is far from
        // everything. Only the cutoff given to the reads brings the 20 h
        // GPS fix in.
        await SeedLegAsync("a", _now.AddDays(-20), 0, -30);
        await SeedLegAsync("b", _now.AddDays(-17), 0, -10);
        await _gpsFixes.WriteAsync(
            [
                MakeGpsFix("near", _now.AddHours(-20), 0.16, -30),
                MakeGpsFix("newest", _now.AddHours(-1), 30, 40),
            ],
            None
        );

        PublicPassageSet run = (
            await Source().GetAsync(Vessels.Nasha, None)
        ).Value;

        Assert.Empty(run.Passages);
    }

    [Fact]
    public async Task AGpsFixDatedAheadOfTheClockCannotHideTheRealNewestGpsFixOfAStaleFeed()
    {
        // The feed went quiet 60 days ago next to old leg A; one glitch is
        // dated 20 h ahead, far away. The glitch is the newest day in the
        // store, but the real newest GPS fix is the reference, so A stays
        // withheld.
        await SeedLegAsync("a", _now.AddDays(-70), 0, -30);
        await SeedLegAsync("b", _now.AddDays(-68), 0, -10);
        await _gpsFixes.WriteAsync(
            [
                MakeGpsFix("real", _now.AddDays(-60), 0.16, -30),
                MakeGpsFix("glitch", _now.AddHours(20), 30, 40),
            ],
            None
        );

        PublicPassageSet run = (
            await Source().GetAsync(Vessels.Nasha, None)
        ).Value;

        Assert.Empty(run.Passages);
    }

    [Fact]
    public async Task AGpsFixDatedLaterTheSameUtcDayCannotHideTheRealNewestGpsFixOfAStaleFeed()
    {
        // 01:00 UTC; the feed went quiet 60 days ago next to old leg A (0.6 nm
        // from its end); one glitch is dated 10 h ahead, the same UTC day, far
        // away. The real newest GPS fix must still be a reference, so A stays
        // withheld.
        DateTimeOffset earlyToday = new(2026, 12, 11, 1, 0, 0, TimeSpan.Zero);
        _time.SetUtcNow(earlyToday);
        await SeedLegAsync("a", earlyToday.AddDays(-70), 10, 20);
        await SeedLegAsync("b", earlyToday.AddDays(-68), 10, 40);
        await _gpsFixes.WriteAsync(
            [
                MakeGpsFix("real", earlyToday.AddDays(-60), 10.16, 20),
                MakeGpsFix("glitch", earlyToday.AddHours(10), 30, 40),
            ],
            None
        );

        PublicPassageSet run = (
            await Source().GetAsync(Vessels.Nasha, None)
        ).Value;

        Assert.Empty(run.Passages);
    }

    // Old leg A ends at (10.15, 20); leg B is far away and the latest leg. The
    // raw feed's newest GPS fix is a glitch far from everything, dated a
    // plausible hour ago. A newest segment of the given kind ends 0.6 nm from
    // A's end, where the boat really is.
    private async Task SeedGlitchAsync(
        SegmentKind? newest,
        bool open = false,
        double lat = 10.1612345
    )
    {
        await SeedLegAsync("a", _now.AddDays(-20), 10, 20);
        await SeedLegAsync("b", _now.AddDays(-17), 10, 40);
        await _gpsFixes.WriteAsync(
            [MakeGpsFix("glitch", _now.AddHours(-1), 30, 60)],
            None
        );
        if (newest is { } kind)
        {
            Segment segment = LifetimeStatsCalculatorFacts.Seg(
                _now.AddDays(-10),
                _now.AddDays(-9),
                0,
                kind,
                open
            ) with
            {
                EndPosition = new GeoPoint(lat, 20),
            };
            Assert.True(
                (
                    await _segments.UpsertAsync(Vessels.Nasha, [segment], None)
                ).IsSuccess
            );
        }
    }

    [Fact]
    public async Task WithNoNewestSegmentReferenceAGlitchAsTheNewestGpsFixLetsTheOldLegThrough()
    {
        await SeedGlitchAsync(null);

        PublicPassageSet run = (
            await Source().GetAsync(Vessels.Nasha, None)
        ).Value;

        Assert.Single(run.Passages);
    }

    [Theory]
    [InlineData(SegmentKind.Stay, false)]
    [InlineData(SegmentKind.Leg, true)]
    [InlineData(SegmentKind.Leg, false)]
    public async Task TheEndOfTheNewestSegmentOfAnyKindOpenOrClosedHoldsAnOldLegBackWhateverTheNewestGpsFixSays(
        SegmentKind kind,
        bool open
    )
    {
        await SeedGlitchAsync(kind, open);

        PublicPassageSet run = (
            await Source().GetAsync(Vessels.Nasha, None)
        ).Value;

        Assert.Empty(run.Passages);
    }

    [Fact]
    public async Task ANewestSegmentEndBeyondTheHoldBackLeavesTheOldLegPublic()
    {
        await SeedGlitchAsync(SegmentKind.Stay, lat: 12);

        PublicPassageSet run = (
            await Source().GetAsync(Vessels.Nasha, None)
        ).Value;

        Assert.Single(run.Passages);
    }

    [Fact]
    public async Task TheNewestSegmentEndNeverAppearsInThePublicOutput()
    {
        await SeedGlitchAsync(SegmentKind.Stay);

        PublicPassageSet run = (
            await Source().GetAsync(Vessels.Nasha, None)
        ).Value;

        string text = JsonSerializer.Serialize(run);
        Assert.DoesNotContain("10.1612", text, StringComparison.Ordinal);
        Assert.DoesNotContain("1612345", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(5, true)]
    [InlineData(55, true)]
    [InlineData(59, true)]
    [InlineData(60, true)]
    [InlineData(1440, true)]
    [InlineData(0, false)]
    public async Task OnlyADelayOfZeroSwitchesTheRulesOffAndAnyOtherDelayKeepsThemAll(
        int delayMinutes,
        bool rulesOn
    )
    {
        // Three legs, the third the latest; a GPS fix near the end of the
        // first; a zone across the second.
        await SeedAsync();
        await _gpsFixes.WriteAsync(
            [MakeGpsFix("near", _now.AddHours(-30), 0.16, -30)],
            None
        );
        PublicTrackingOptions options = new()
        {
            DelayMinutes = delayMinutes,
            PrivacyZones =
            [
                new PrivacyZoneOptions
                {
                    Name = "Sample zone",
                    Lat = 0.075,
                    Lon = -27,
                    RadiusNm = 1,
                },
            ],
        };

        PublicPassageSet run = (
            await Source(options).GetAsync(Vessels.Nasha, None)
        ).Value;

        Assert.Equal(rulesOn, !options.RulesOff);
        Assert.Equal(!rulesOn, run.RulesOff);
        // Rules on: the latest Leg, the Leg near the newest GPS fix and the
        // zone hold passages back; rules off publishes all three.
        Assert.Equal(rulesOn, run.Passages.Count < 3);
    }

    [Fact]
    public async Task WithTheRulesOffAGpsFixDatedWellAheadOfTheClockIsNotPublishedThroughTheRealInputPath()
    {
        // The leg's last GPS fix is an hour ahead of the clock (past the 15
        // minute tolerance), read from the store like any other.
        await SeedLegAsync("a", _now.AddHours(-2), 10, 20);

        PublicPassageSet run = (
            await Source(new PublicTrackingOptions { DelayMinutes = 0 })
                .GetAsync(Vessels.Nasha, None)
        ).Value;

        PublicPassage piece = Assert.Single(run.Passages);
        Assert.Equal(_now, piece.EndedAt);
        Assert.DoesNotContain(piece.Points, point => point.Time > _now);
        Assert.Contains(piece.Points, point => point.Time == _now);
    }

    [Fact]
    public async Task OnlyLegsArePassagesAndTheOpenSegmentIsWithheld()
    {
        await SeedLegAsync("a", _now.AddDays(-20), 0, -30);
        await SeedLegAsync(
            "stay",
            _now.AddDays(-17),
            0,
            -25,
            kind: SegmentKind.Stay
        );
        await SeedLegAsync("b", _now.AddDays(-14), 0, -20);
        await SeedLegAsync("open", _now.AddDays(-11), 0, -15, open: true);

        PublicPassageSet run = (
            await Source().GetAsync(Vessels.Nasha, None)
        ).Value;

        Assert.Equal(2, run.Passages.Count);
        List<double> longitudes = run
            .Passages.SelectMany(passage => passage.Points)
            .Select(point => point.Longitude)
            .Distinct()
            .Order()
            .ToList();
        Assert.Equal([-30.0, -20.0], longitudes);
    }

    [Fact]
    public async Task ALegIsDrawnFromItsOwnGpsFixesOnlyNotFromTheGpsFixesOfAStayBetweenLegs()
    {
        await SeedLegAsync("a", _now.AddDays(-20), 0, -30);
        await _gpsFixes.WriteAsync(
            [MakeGpsFix("stayfix", _now.AddDays(-19), 5, -5)],
            None
        );
        await SeedLegAsync("b", _now.AddDays(-18), 0, -20);
        await SeedLegAsync("c", _now.AddDays(-5), 0, -10);

        PublicPassageSet run = (
            await Source().GetAsync(Vessels.Nasha, None)
        ).Value;

        Assert.DoesNotContain(
            run.Passages.SelectMany(passage => passage.Points),
            point => point.Latitude == 5
        );
        Assert.Equal(2, run.Passages.Count);
    }

    [Fact]
    public async Task APrivacyZoneFromConfigurationTrimsTheStoredPassages()
    {
        await SeedAsync();
        PublicTrackingOptions zoned = new()
        {
            PrivacyZones =
            [
                new PrivacyZoneOptions
                {
                    Name = "Sample zone",
                    Lat = 0.0,
                    Lon = -30,
                    RadiusNm = 100,
                },
            ],
        };

        PublicPassageSet run = (
            await Source(zoned).GetAsync(Vessels.Nasha, None)
        ).Value;

        Assert.Single(run.Passages);
    }

    private static PublicTrackingOptions OneZone() =>
        new()
        {
            PrivacyZones =
            [
                new PrivacyZoneOptions
                {
                    Name = "Sample zone",
                    Lat = 40,
                    Lon = 40,
                    RadiusNm = 5,
                },
            ],
        };

    [Fact]
    public async Task TheProcessorPassesTheClockSoAFutureDatedGpsFixIsIgnoredAsTimeAndStillHoldsLegsBack()
    {
        await SeedAsync();
        // 20 hours ahead of the clock, at the spot where the first seeded leg
        // ended: a fast tracker clock.
        await _gpsFixes.WriteAsync(
            [MakeGpsFix("future", _now.AddHours(20), 0.15, -30)],
            None
        );

        PublicPassageSet run = (
            await Source().GetAsync(Vessels.Nasha, None)
        ).Value;

        // Without Now in the request the builder would count it as the newest
        // GPS fix instead.
        Assert.Single(run.Passages);
    }

    [Fact]
    public async Task AHiddenLegIsLeftOutAtOnceAndShownAgainAtOnceWithNoRebuild()
    {
        await SeedAsync();
        PublicPassageSource source = Source();

        PublicPassageSet before = (
            await source.GetAsync(Vessels.Nasha, None)
        ).Value;
        await _segments.SetPublicVisibleAsync(
            Vessels.Nasha,
            FirstLegId,
            false,
            None
        );
        PublicPassageSet hidden = (
            await source.GetAsync(Vessels.Nasha, None)
        ).Value;
        await _segments.SetPublicVisibleAsync(
            Vessels.Nasha,
            FirstLegId,
            true,
            None
        );
        PublicPassageSet shown = (
            await source.GetAsync(Vessels.Nasha, None)
        ).Value;

        Assert.Equal(2, before.Passages.Count);
        PublicPassage kept = Assert.Single(hidden.Passages);
        Assert.True(kept.StartedAt >= _now.AddDays(-17));
        Assert.Equal(2, shown.Passages.Count);
    }

    [Fact]
    public async Task AHiddenLegStaysHiddenWithTheRulesOff()
    {
        await SeedAsync();
        await _segments.SetPublicVisibleAsync(
            Vessels.Nasha,
            FirstLegId,
            false,
            None
        );

        PublicPassageSet run = (
            await Source(new PublicTrackingOptions { DelayMinutes = 0 })
                .GetAsync(Vessels.Nasha, None)
        ).Value;

        Assert.Equal(2, run.Passages.Count);
        Assert.True(run.RulesOff);
    }

    [Fact]
    public async Task ANewClosedLegShowsUpOnTheNextCallWithNoStepTwo()
    {
        await SeedLegAsync("a", _now.AddDays(-20), 0, -30);
        await SeedLegAsync("b", _now.AddDays(-17), 0, -25);
        PublicPassageSource source = Source();
        PublicPassageSet before = (
            await source.GetAsync(Vessels.Nasha, None)
        ).Value;

        await SeedLegAsync("c", _now.AddDays(-14), 0, -20);
        PublicPassageSet after = (
            await source.GetAsync(Vessels.Nasha, None)
        ).Value;

        Assert.Single(before.Passages);
        Assert.Equal(2, after.Passages.Count);
    }

    [Fact]
    public async Task AChangedZoneDelayOrHoldBackTakesEffectOnTheNextCallWithNoRebuild()
    {
        await SeedAsync();
        MutableMonitor monitor = new(OneZone());
        PublicPassageSource source = Source(monitor: monitor);
        int plain = (await source.GetAsync(Vessels.Nasha, None))
            .Value
            .Passages
            .Count;

        // A zone across the first Leg's start trims it; a one-month delay holds
        // everything back; a hold-back of 0 frees a near Leg.
        monitor.Current = new PublicTrackingOptions
        {
            PrivacyZones =
            [
                new PrivacyZoneOptions
                {
                    Name = "Sample zone",
                    Lat = 0.0,
                    Lon = -30,
                    RadiusNm = 100,
                },
            ],
        };
        int zoned = (await source.GetAsync(Vessels.Nasha, None))
            .Value
            .Passages
            .Count;
        monitor.Current = new PublicTrackingOptions
        {
            DelayMinutes = 60 * 24 * 30,
            PrivacyZones = OneZone().PrivacyZones,
        };
        int delayed = (await source.GetAsync(Vessels.Nasha, None))
            .Value
            .Passages
            .Count;
        monitor.Current = new PublicTrackingOptions { DelayMinutes = 0 };
        PublicPassageSet off = (
            await source.GetAsync(Vessels.Nasha, None)
        ).Value;

        Assert.Equal(2, plain);
        Assert.Equal(1, zoned);
        Assert.Equal(0, delayed);
        Assert.Equal(3, off.Passages.Count);
        Assert.True(off.RulesOff);
    }

    [Fact]
    public async Task TheHoldBackFollowsTheNewestGpsFixAtRequestTime()
    {
        await SeedAsync();
        PublicPassageSource source = Source();
        int before = (await source.GetAsync(Vessels.Nasha, None))
            .Value
            .Passages
            .Count;

        // The boat comes back next to where the first Leg ended: a GPS fix, no
        // new segment.
        await _gpsFixes.WriteAsync(
            [MakeGpsFix("back", _now.AddHours(-1), 0.16, -30)],
            None
        );
        int after = (await source.GetAsync(Vessels.Nasha, None))
            .Value
            .Passages
            .Count;

        Assert.Equal(2, before);
        Assert.Equal(1, after);
    }

    [Fact]
    public async Task WithNoZoneAndTheRulesOnNothingIsPublished()
    {
        await SeedAsync();

        PublicPassageSet run = (
            await Source(new PublicTrackingOptions())
                .GetAsync(Vessels.Nasha, None)
        ).Value;

        Assert.Empty(run.Passages);
        Assert.False(run.RulesOff);
    }

    [Fact]
    public async Task WithNoSegmentsTheAnswerIsEmpty()
    {
        await _gpsFixes.WriteAsync(
            [
                MakeGpsFix("a", _now.AddDays(-20), 0, -30),
                MakeGpsFix("b", _now.AddDays(-20).AddHours(1), 0.05, -30),
            ],
            None
        );
        PublicPassageSet none = (
            await Source().GetAsync(Vessels.Nasha, None)
        ).Value;

        Assert.Empty(none.Passages);
    }

    // Open item #102: the leak test. Segments carry a made-up time zone,
    // country, place and place source; the answers are serialised and the
    // property sets pinned, so a new public field (a `Tz`, a `Region` on a
    // passage or a Stay) fails here until it is added on purpose, with its
    // rule.
    [Fact]
    public async Task ThePublicAnswersCarryNoZoneCountryOrPlaceSourceAndTheirPropertySetsArePinned()
    {
        await SeedAsync();
        await SeedStayAsync(_now.AddDays(-19), 5, -25, name: "Public Cove");
        await SeedStayAsync(_now.AddDays(-15), 6, -20, name: "Another Cove");
        await SeedStayAsync(
            _now.AddDays(-12),
            7,
            -15,
            visible: false,
            name: "Hidden Cove"
        );
        foreach (
            Segment stored in (
                await _segments.ListAsync(
                    Vessels.Nasha,
                    new SegmentRange(),
                    None
                )
            ).Value
        )
        {
            await _segments.DeleteAsync(Vessels.Nasha, [stored.Id], None);
            Segment marked = stored with
            {
                StartTimeZone = "Pacific/Tahiti",
                EndTimeZone = "Pacific/Tahiti",
            };
            Assert.True(
                (
                    await _segments.UpsertAsync(
                        Vessels.Nasha,
                        [
                            stored.Kind == SegmentKind.Stay
                                ? marked with
                                {
                                    Country = "QQ",
                                }
                                : marked,
                        ],
                        None
                    )
                ).IsSuccess
            );
        }

        PublicPassageSource source = Source();
        PublicPassageSet run = (
            await source.GetAsync(Vessels.Nasha, None)
        ).Value;
        PublicPassagesResponse answer = (
            await new PublicPassagesApi(
                source,
                new TestOptionsMonitor<SiteOptions>(new SiteOptions()),
                _time,
                TestRateLimiter.New()
            ).GetAsync("203.0.113.9", None)
        ).Value;
        PublicSiteResponse site = (
            await new PublicSiteApi(
                new SettingsReader(new InMemorySettingsStore(), _time),
                new TestOptionsMonitor<SiteOptions>(new SiteOptions()),
                _time,
                TestRateLimiter.New(),
                source,
                new PublicSiteApiFacts.FakeRegions(_ => "Made-up Region")
            ).GetAsync("203.0.113.9", None)
        ).Value;

        string[] json =
        [
            System.Text.Json.JsonSerializer.Serialize(run),
            System.Text.Json.JsonSerializer.Serialize(answer),
            System.Text.Json.JsonSerializer.Serialize(site),
        ];
        Assert.NotEmpty(run.Passages);
        Assert.NotEmpty(run.Stays);
        foreach (string text in json)
        {
            Assert.DoesNotContain(
                "Zone",
                text,
                StringComparison.OrdinalIgnoreCase
            );
            Assert.DoesNotContain("Tahiti", text, StringComparison.Ordinal);
            Assert.DoesNotContain(
                "Country",
                text,
                StringComparison.OrdinalIgnoreCase
            );
            Assert.DoesNotContain("QQ", text, StringComparison.Ordinal);
            Assert.DoesNotContain(
                "PlaceSource",
                text,
                StringComparison.OrdinalIgnoreCase
            );
            Assert.DoesNotContain(
                "Hidden Cove",
                text,
                StringComparison.Ordinal
            );
        }

        // A public Stay carries its name; the hidden one and every Leg carry
        // none.
        Assert.Contains("Public Cove", json[0], StringComparison.Ordinal);
        Assert.Contains("Public Cove", json[1], StringComparison.Ordinal);
        Assert.Equal(
            ["Public Cove", "Another Cove"],
            run.Stays.Select(stay => stay.Place)
        );
        Assert.Equal(
            ["Public Cove", "Another Cove"],
            answer.Stays.Select(stay => stay.Place)
        );

        // The sets, exactly: a new property here is a new thing the public can
        // see.
        Assert.Equal(
            ["Passages", "RulesOff", "Stays"],
            PropertiesOf<PublicPassageSet>()
        );
        Assert.Equal(
            ["EndedAt", "Kind", "Latitude", "Longitude", "Place", "StartedAt"],
            PropertiesOf<PublicStay>()
        );
        Assert.Equal(
            ["DistanceM", "EndedAt", "Points", "StartedAt", "Title"],
            PropertiesOf<PublicPassage>()
        );
        Assert.Equal(
            ["Latitude", "Longitude", "Time"],
            PropertiesOf<PublicPoint>()
        );
        Assert.Equal(
            [
                "EndedAt",
                "Id",
                "Kind",
                "Latitude",
                "Longitude",
                "Place",
                "StartedAt",
            ],
            PropertiesOf<PublicStayResponse>()
        );
        Assert.Equal(
            ["Features", "PrivacyRulesOff", "Stays", "Type"],
            PropertiesOf<PublicPassagesResponse>()
        );
        Assert.Equal(
            ["Geometry", "Id", "Properties", "Type"],
            PropertiesOf<PublicPassageFeatureResponse>()
        );
        Assert.Equal(
            ["Coordinates", "Type"],
            PropertiesOf<PublicPassageGeometryResponse>()
        );
        Assert.Equal(
            ["DistanceNm", "EndedAt", "StartedAt", "Times", "Title"],
            PropertiesOf<PublicPassagePropertiesResponse>()
        );
        Assert.Equal(
            [
                "CruisingRegion",
                "GeneralPlans",
                "GeoNamesPrivate",
                "GeoNamesPublic",
                "Region",
                "SeamapPrivate",
                "SeamapPublic",
                "Version",
            ],
            PropertiesOf<PublicSiteResponse>()
        );
        Assert.DoesNotContain(
            typeof(PublicPassageSet)
                .Assembly.GetTypes()
                .Concat(typeof(PublicPassagesApi).Assembly.GetTypes())
                .Where(type =>
                    type.Name.StartsWith("Public", StringComparison.Ordinal)
                )
                .SelectMany(type => type.GetProperties()),
            property =>
                property.Name.Contains("TimeZone", StringComparison.Ordinal)
                || property.Name.Contains("Country", StringComparison.Ordinal)
                || property.Name.Contains(
                    "PlaceSource",
                    StringComparison.Ordinal
                )
        );
    }

    private static string[] PropertiesOf<T>() =>
        [
            .. typeof(T)
                .GetProperties()
                .Select(property => property.Name)
                .Order(StringComparer.Ordinal),
        ];

    // A Stay's place name is public exactly when the Stay is: the same record,
    // so the delay, the hold-back, a zone, the hidden flag and a zero delay act
    // on it as on the position.
    [Fact]
    public async Task AStayCarriesItsNameOnlyWhenTheStayIsPublicAndALegNeverDoes()
    {
        await SeedAsync();
        await SeedStayAsync(_now.AddDays(-19), 5, -25, name: "Public Cove");
        await SeedStayAsync(
            _now.AddDays(-18),
            6,
            -20,
            visible: false,
            name: "Hidden Cove"
        );
        await SeedStayAsync(_now.AddDays(-17), 40, 40, name: "Zone Cove");
        await SeedStayAsync(_now.AddHours(-3), 8, -10, name: "Recent Cove");

        PublicPassageSet run = (
            await Source().GetAsync(Vessels.Nasha, None)
        ).Value;

        // The Stay inside the zone, the hidden one and the one inside the delay
        // are withheld whole, name and all; the newest Stay is the one the boat
        // is at.
        Assert.Equal(["Public Cove"], run.Stays.Select(stay => stay.Place));
        Assert.DoesNotContain(
            run.Passages.SelectMany(passage => passage.Points),
            point => double.IsNaN(point.Latitude)
        );
        Assert.DoesNotContain(typeof(PublicPassage).GetProperties(), property =>
            property.Name.Contains("Place", StringComparison.Ordinal)
        );
    }

    // Open item #122: the public Leg title is built from public Stays only, in
    // the source and in the serialised answer.
    [Fact]
    public async Task APublicLegTitleNeverCarriesTheNameOfAStayThePublicCannotSee()
    {
        await SeedLegAsync("a", _now.AddDays(-30), 0, -30);
        await SeedStayAsync(_now.AddDays(-29), 5, -25, name: "Public Cove");
        await SeedLegAsync("b", _now.AddDays(-27), 0, -20);
        await SeedStayAsync(
            _now.AddDays(-26),
            6,
            -20,
            visible: false,
            name: "Hidden Cove"
        );
        await SeedLegAsync("c", _now.AddDays(-24), 0, -10);
        await SeedStayAsync(_now.AddDays(-23), 40, 40, name: "Zone Cove");
        await SeedLegAsync("d", _now.AddDays(-21), 0, 0);
        await SeedStayAsync(_now.AddHours(-3), 8, -10, name: "Recent Cove");
        await SeedLegAsync("e", _now.AddDays(-10), 20, 20);

        PublicPassageSource source = Source();
        PublicPassageSet run = (
            await source.GetAsync(Vessels.Nasha, None)
        ).Value;
        PublicPassagesResponse answer = (
            await new PublicPassagesApi(
                source,
                new TestOptionsMonitor<SiteOptions>(new SiteOptions()),
                _time,
                TestRateLimiter.New()
            ).GetAsync("203.0.113.9", None)
        ).Value;

        // Leg b ends at the hidden Stay and Legs c and d sit between withheld
        // Stays: no name leaks, and a Leg never reaches past a neighbour for
        // one.
        Assert.Equal(
            ["To Public Cove", "From Public Cove", null, null],
            run.Passages.Select(passage => passage.Title)
        );
        foreach (
            string text in new[]
            {
                System.Text.Json.JsonSerializer.Serialize(run),
                System.Text.Json.JsonSerializer.Serialize(answer),
            }
        )
        {
            Assert.DoesNotContain(
                "Hidden Cove",
                text,
                StringComparison.Ordinal
            );
            Assert.DoesNotContain("Zone Cove", text, StringComparison.Ordinal);
            Assert.DoesNotContain(
                "Recent Cove",
                text,
                StringComparison.Ordinal
            );
        }

        Assert.Equal(
            run.Passages.Select(passage => passage.Title),
            answer.Features.Select(feature => feature.Properties.Title)
        );
    }

    [Fact]
    public async Task AZeroDelayFollowsTheExistingRuleForTheNameToo()
    {
        await SeedAsync();
        await SeedStayAsync(_now.AddDays(-19), 5, -25, name: "Public Cove");
        await SeedStayAsync(
            _now.AddDays(-18),
            6,
            -20,
            visible: false,
            name: "Hidden Cove"
        );
        await SeedStayAsync(_now.AddDays(-14), 7, -15, name: "Newest Cove");

        PublicPassageSet off = (
            await Source(new PublicTrackingOptions { DelayMinutes = 0 })
                .GetAsync(Vessels.Nasha, None)
        ).Value;

        // Rules off: the hidden flag still holds and the newest Stay (where the
        // boat is) is still withheld.
        Assert.True(off.RulesOff);
        Assert.Equal(["Public Cove"], off.Stays.Select(stay => stay.Place));
    }

    // basemap-and-places, the public region text: asked only at a point the
    // public passages show.
    private async Task<(
        List<(double Latitude, double Longitude)> Asked,
        PublicPassageSet Set,
        PublicSiteResponse Site
    )> RegionAsync(PublicTrackingOptions? options = null)
    {
        PublicPassageSource source = Source(options);
        PublicSiteApiFacts.FakeRegions regions = new(_ => "Made-up Region");
        PublicSiteApi api = new(
            new SettingsReader(new InMemorySettingsStore(), _time),
            new TestOptionsMonitor<SiteOptions>(new SiteOptions()),
            _time,
            TestRateLimiter.New(),
            source,
            regions
        );
        PublicSiteResponse site = (
            await api.GetAsync("203.0.113.9", None)
        ).Value;
        return (
            regions.Asked,
            (await source.GetAsync(Vessels.Nasha, None)).Value,
            site
        );
    }

    [Fact]
    public async Task TheRegionIsAskedAtTheLastPublicGpsFixOnlyAndNeverAtAPositionTheRulesWithhold()
    {
        await SeedAsync();

        (
            List<(double Latitude, double Longitude)> asked,
            PublicPassageSet set,
            PublicSiteResponse site
        ) = await RegionAsync();

        PublicPoint last = set
            .Passages.SelectMany(passage => passage.Points)
            .MaxBy(point => point.Time)!;
        Assert.Equal([(last.Latitude, last.Longitude)], asked);
        Assert.Equal("Made-up Region", site.Region);
        // The newest leg and the GPS fixes near the boat are not public, so the
        // answer is never asked about them.
        Assert.DoesNotContain(asked, point => point.Longitude >= -24);
    }

    [Fact]
    public async Task AGpsFixInsideAPrivacyZoneInsideTheDelayOrInsideTheHoldBackNeverGivesARegion()
    {
        // Zone: every leg lies inside a zone around it.
        await SeedAsync();
        PublicTrackingOptions zoned = new()
        {
            PrivacyZones =
            [
                new PrivacyZoneOptions
                {
                    Name = "Sample zone",
                    Lat = 0.0,
                    Lon = -28,
                    RadiusNm = 400,
                },
            ],
        };
        (
            List<(double Latitude, double Longitude)> zoneAsked,
            PublicPassageSet zoneSet,
            PublicSiteResponse zoneSite
        ) = await RegionAsync(zoned);
        Assert.Empty(zoneSet.Passages);
        Assert.Empty(zoneAsked);
        Assert.Equal(string.Empty, zoneSite.Region);

        // Delay: a month's delay holds everything back.
        (
            List<(double Latitude, double Longitude)> delayAsked,
            _,
            PublicSiteResponse delaySite
        ) = await RegionAsync(
            new PublicTrackingOptions { DelayMinutes = 60 * 24 * 30 }
        );
        Assert.Empty(delayAsked);
        Assert.Equal(string.Empty, delaySite.Region);
    }

    [Fact]
    public async Task AGpsFixInsideTheHoldBackNeverGivesARegionAndAZeroDelayFollowsTheExistingRule()
    {
        // The boat is back next to where the first leg ended: that leg is
        // withheld, so it can never name a region.
        await SeedLegAsync("a", _now.AddDays(-20), 0, -30);
        await _gpsFixes.WriteAsync(
            [
                MakeGpsFix("near1", _now.AddHours(-2), 0.16, -30),
                MakeGpsFix("near2", _now.AddHours(-1), 0.16, -29.99),
            ],
            None
        );

        (
            List<(double Latitude, double Longitude)> asked,
            PublicPassageSet set,
            PublicSiteResponse site
        ) = await RegionAsync();

        Assert.Empty(set.Passages);
        Assert.Empty(asked);
        Assert.Equal(string.Empty, site.Region);

        // Rules off: the answer is whatever the passages show, and the region
        // is asked at exactly that point.
        (
            List<(double Latitude, double Longitude)> offAsked,
            PublicPassageSet offSet,
            _
        ) = await RegionAsync(new PublicTrackingOptions { DelayMinutes = 0 });
        Assert.True(offSet.RulesOff);
        PublicPoint? last = offSet
            .Passages.SelectMany(passage => passage.Points)
            .MaxBy(point => point.Time);
        Assert.Equal(
            last is null ? [] : [(last.Latitude, last.Longitude)],
            offAsked
        );
    }

    [Fact]
    public async Task AnUnknownVesselIsNotFound()
    {
        Result<PublicPassageSet> run = await Source().GetAsync("nope", None);

        Assert.Equal(ErrorKind.NotFound, run.Error!.Kind);
    }

    [Fact]
    public async Task AnUnreadableLegAndANonBooleanFlagFailClosedNeverAnUncheckedAnswer()
    {
        FakeLogbookDocuments documents = new();
        _segments = new CosmosSegmentStore(documents);
        await SeedAsync();
        string id = FirstLegId;
        StoredDocument stored = (
            await documents.ReadAsync(Vessels.Nasha, id, None)
        )!;
        JsonObject badFlag = (JsonObject)stored.Body.DeepClone();
        badFlag["publicVisible"] = "false";
        await documents.ReplaceAsync(Vessels.Nasha, badFlag, stored.ETag, None);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Source().GetAsync(Vessels.Nasha, None)
        );

        StoredDocument again = (
            await documents.ReadAsync(Vessels.Nasha, id, None)
        )!;
        JsonObject broken = (JsonObject)again.Body.DeepClone();
        broken["publicVisible"] = true;
        broken.Remove("startPosition");
        await documents.ReplaceAsync(Vessels.Nasha, broken, again.ETag, None);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Source().GetAsync(Vessels.Nasha, None)
        );
    }

    [Fact]
    public async Task AFailingSegmentStoreIsAnErrorNeverAnAnswer()
    {
        await SeedAsync();
        _segments = new FailingSegments();

        Result<PublicPassageSet> run = await Source()
            .GetAsync(Vessels.Nasha, None);

        Assert.True(run.IsFailure);
    }

    [Fact]
    public async Task SettingsThatNeverLoadedStopTheCallInsteadOfPublishingOnDefaults()
    {
        await SeedAsync();
        PublicPassageSource source = new(
            _gpsFixes,
            _segments,
            new TestOptionsMonitor<PublicTrackingOptions>(OneZone()),
            new TestOptionsMonitor<LifetimeStatsOptions>(
                new LifetimeStatsOptions()
            ),
            TestRules.Source(),
            new NeverLoadedSettings(),
            _time
        );

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            source.GetAsync(Vessels.Nasha, None)
        );
    }

    // ---- Stays (open item #75)

    private async Task SeedStayAsync(
        DateTimeOffset start,
        double lat,
        double lon,
        StayKind kind = StayKind.Anchor,
        bool visible = true,
        double radiusM = 40,
        string? name = null
    )
    {
        Segment stay = LifetimeStatsCalculatorFacts.Seg(
            start,
            start.AddHours(30),
            0,
            SegmentKind.Stay
        ) with
        {
            Centre = new GeoPoint(lat, lon),
            RadiusM = radiusM,
            StayKind = kind,
            StayKindSource = ValueSource.Owner,
            PublicVisible = visible,
            EndPosition = new GeoPoint(lat, lon),
            Place = name,
            PlaceSource = name is null ? null : ValueSource.Detected,
        };
        Assert.True(
            (await _segments.UpsertAsync(Vessels.Nasha, [stay], None)).IsSuccess
        );
    }

    [Fact]
    public async Task AStoredStayIsPublicWithItsKindOnceItPassesTheRulesAndTheNewestStayNeverIs()
    {
        await SeedAsync();
        await SeedStayAsync(
            _now.AddDays(-19),
            5.123456,
            -25.654321,
            StayKind.Mooring
        );
        await SeedStayAsync(_now.AddDays(-15), 6, -20, StayKind.Marina);

        PublicPassageSet run = (
            await Source().GetAsync(Vessels.Nasha, None)
        ).Value;

        // The second Stay is the newest Stay, so it is withheld.
        PublicStay stay = Assert.Single(run.Stays);
        Assert.Equal(
            (StayKind.Mooring, 5.1235, -25.6543),
            (stay.Kind, stay.Latitude, stay.Longitude)
        );
        Assert.Equal(2, run.Passages.Count);
    }

    [Fact]
    public async Task AStayHiddenByTheOwnerOrInsideAZoneOrWithinTheHoldBackOfALegOrBeforeTheStartDateIsNotPublic()
    {
        await SeedAsync();
        await SeedStayAsync(_now.AddDays(-19), 5, -25, visible: false);
        await SeedStayAsync(_now.AddDays(-18), 40, 40);
        await SeedStayAsync(_now.AddDays(-16), 0.15, -24);
        await SeedStayAsync(
            new DateTimeOffset(2025, 12, 31, 0, 0, 0, TimeSpan.Zero),
            7,
            -22
        );
        await SeedStayAsync(_now.AddDays(-12), 8, -10);

        PublicPassageSet run = (
            await Source().GetAsync(Vessels.Nasha, None)
        ).Value;

        Assert.Empty(run.Stays);
    }

    [Fact]
    public async Task AStayWithNoCentreFailsTheCall()
    {
        await SeedAsync();

        Segment broken = LifetimeStatsCalculatorFacts.Seg(
            _now.AddDays(-17),
            _now.AddDays(-16),
            0,
            SegmentKind.Stay
        ) with
        {
            Centre = null,
        };
        await _segments.UpsertAsync(Vessels.Nasha, [broken], None);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Source().GetAsync(Vessels.Nasha, None)
        );
    }

    [Fact]
    public async Task AMalformedStoredKindFailsTheCallInsteadOfAnUncheckedAnswer()
    {
        FakeLogbookDocuments documents = new();
        _segments = new CosmosSegmentStore(documents);
        await SeedAsync();
        await SeedStayAsync(_now.AddDays(-19), 5, -25);
        string id = Segment.IdOf(
            Vessels.Nasha,
            SegmentKind.Stay,
            _now.AddDays(-19)
        );
        StoredDocument stored = (
            await documents.ReadAsync(Vessels.Nasha, id, None)
        )!;
        System.Text.Json.Nodes.JsonObject body =
            (System.Text.Json.Nodes.JsonObject)stored.Body.DeepClone();
        body["stayKind"] = "Dock";
        await documents.ReplaceAsync(Vessels.Nasha, body, stored.ETag, None);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Source().GetAsync(Vessels.Nasha, None)
        );
    }

    [Fact]
    public async Task WithTheRulesOffTheStaysFollowThatModeAndStillNeverShowTheNewestOne()
    {
        await SeedAsync();
        await SeedStayAsync(_now.AddDays(-19), 40, 40);
        await SeedStayAsync(_now.AddDays(-15), 6, -20);

        PublicPassageSet off = (
            await Source(new PublicTrackingOptions { DelayMinutes = 0 })
                .GetAsync(Vessels.Nasha, None)
        ).Value;

        Assert.True(off.RulesOff);
        Assert.Equal(40, Assert.Single(off.Stays).Latitude);
    }

    [Fact]
    public void TheAnonymousPathCanOnlyReachThePublicOutputTypeNeverASegmentOrAGpsFixStore()
    {
        Type[] banned =
        [
            typeof(Segment),
            typeof(GpsFix),
            typeof(GeoPoint),
            typeof(ISegmentStore),
            typeof(IGpsFixStore),
        ];
        List<Type> reachable = [];
        foreach (
            ParameterInfo parameter in typeof(PublicPassagesApi)
                .GetConstructors()
                .Single()
                .GetParameters()
        )
        {
            reachable.Add(parameter.ParameterType);
        }

        foreach (MethodInfo method in typeof(IPublicPassageSource).GetMethods())
        {
            reachable.AddRange(Unwrap(method.ReturnType));
            reachable.AddRange(
                method
                    .GetParameters()
                    .Select(parameter => parameter.ParameterType)
            );
        }

        // Every type in the answer's object graph: only the allow-listed public
        // records and primitives.
        List<Type> graph = [];
        Walk(typeof(PublicPassageSet), graph);
        Assert.Contains(typeof(IPublicPassageSource), reachable);
        Assert.DoesNotContain(reachable.Concat(graph), type =>
            banned.Contains(type)
        );
        Assert.All(
            graph.Where(type => type.Namespace == "NashaLib.Tracking"),
            type =>
                Assert.Contains(
                    type,
                    new[]
                    {
                        typeof(PublicPassageSet),
                        typeof(PublicPassage),
                        typeof(PublicPoint),
                        typeof(PublicStay),
                        typeof(StayKind),
                    }
                )
        );
        Assert.DoesNotContain(
            typeof(PublicPassagesApi).GetFields(
                BindingFlags.Instance | BindingFlags.NonPublic
            ),
            field => banned.Contains(field.FieldType)
        );
    }

    private static IEnumerable<Type> Unwrap(Type type) =>
        type.IsGenericType
            ? type.GetGenericArguments()
                .SelectMany(Unwrap)
                .Append(type.GetGenericTypeDefinition())
            : [type];

    private static void Walk(Type type, List<Type> seen)
    {
        foreach (Type inner in Unwrap(type))
        {
            if (
                seen.Contains(inner)
                || inner.IsPrimitive
                || inner == typeof(string)
                || inner == typeof(DateTimeOffset)
                || inner.Namespace?.StartsWith(
                    "System",
                    StringComparison.Ordinal
                ) == true
            )
            {
                continue;
            }

            seen.Add(inner);
            foreach (
                PropertyInfo property in inner.GetProperties(
                    BindingFlags.Instance | BindingFlags.Public
                )
            )
            {
                Walk(property.PropertyType, seen);
            }
        }
    }

    private sealed class MutableMonitor(PublicTrackingOptions current)
        : IOptionsMonitor<PublicTrackingOptions>
    {
        public PublicTrackingOptions Current { get; set; } = current;

        public PublicTrackingOptions CurrentValue => Current;

        public PublicTrackingOptions Get(string? name) => Current;

        public IDisposable? OnChange(
            Action<PublicTrackingOptions, string?> listener
        ) => null;
    }

    private sealed class FailingSegments : ISegmentStore
    {
        public Task<Result<IReadOnlyList<Segment>>> ListAsync(
            string vesselId,
            SegmentRange range,
            CancellationToken cancellationToken
        ) =>
            Task.FromResult<Result<IReadOnlyList<Segment>>>(
                Error.NotFound("segments are down")
            );

        public Task<Result<SegmentWriteCounts>> UpsertAsync(
            string vesselId,
            IReadOnlyList<Segment> segments,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException();

        public Task<
            Result<IReadOnlyList<StoredLegVisibility>>
        > ListVisibilityAsync(
            string vesselId,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException();

        public Task<Result<bool>> SetPublicVisibleAsync(
            string vesselId,
            string segmentId,
            bool visible,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException();

        public Task<Result<bool>> SetStayKindAsync(
            string vesselId,
            string segmentId,
            StayKind kind,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException();

        public Task<Result<int>> DeleteAsync(
            string vesselId,
            IReadOnlyList<string> ids,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException();

        public Task<Result<int>> DeleteAllAsync(
            string vesselId,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException();
    }

    private sealed class NeverLoadedSettings : ISettingsReader
    {
        public SettingsSnapshot Current => throw new NotSupportedException();

        public Task<SettingsSnapshot> GetAsync(
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("never loaded");

        public Task<SettingsSnapshot> RefreshAsync(
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("never loaded");

        public Microsoft.Extensions.Primitives.IChangeToken GetChangeToken() =>
            throw new NotSupportedException();
    }
}

public sealed class PublicPassagesOptionsFacts
{
    private static bool Valid(PublicTrackingOptions options) =>
        new PublicTrackingOptionsValidator().Validate(null, options).Succeeded;

    private static PrivacyZoneOptions Zone(
        string name = "A",
        double lat = 1,
        double lon = 2,
        double radius = 25
    ) =>
        new()
        {
            Name = name,
            Lat = lat,
            Lon = lon,
            RadiusNm = radius,
        };

    [Theory]
    [InlineData(0, true)]
    [InlineData(25, true)]
    [InlineData(500, true)]
    [InlineData(-0.1, false)]
    [InlineData(500.1, false)]
    [InlineData(double.NaN, false)]
    public void TheHoldBackIsValidatedAtTheEdges(double nm, bool valid)
    {
        Assert.Equal(
            valid,
            Valid(new PublicTrackingOptions { HoldBackNm = nm })
        );
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(1439, true)]
    [InlineData(1440, true)]
    [InlineData(PublicTrackingOptions.MaxDelayMinutes, true)]
    [InlineData(PublicTrackingOptions.MaxDelayMinutes + 1, false)]
    public void TheDelayIsAnyWholeMinuteFromZeroTo72Hours(int hours, bool valid)
    {
        Assert.Equal(
            valid,
            Valid(new PublicTrackingOptions { DelayMinutes = hours })
        );
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(59, false)]
    [InlineData(60, false)]
    [InlineData(PublicTrackingOptions.MaxDelayMinutes, false)]
    public void OnlyAnExactZeroDelayIsRulesOffAndNotEvenAnInvalidNegativeOneIs(
        int delayMinutes,
        bool rulesOff
    )
    {
        Assert.Equal(
            rulesOff,
            new PublicTrackingOptions { DelayMinutes = delayMinutes }.RulesOff
        );
    }

    [Fact]
    public void TheDefaultsAre25NmAndNoZones()
    {
        PublicTrackingOptions options = new();

        Assert.Equal((25, 0), (options.HoldBackNm, options.PrivacyZones.Count));
        Assert.Equal(25, new PrivacyZoneOptions().RadiusNm);
        Assert.True(Valid(options));
    }

    [Theory]
    [InlineData(-90, 180, 0.1, true)]
    [InlineData(90, -180, 500, true)]
    [InlineData(90.1, 0, 25, false)]
    [InlineData(-90.1, 0, 25, false)]
    [InlineData(0, 180.1, 25, false)]
    [InlineData(0, -180.1, 25, false)]
    [InlineData(0, 0, 0.09, false)]
    [InlineData(0, 0, 500.1, false)]
    [InlineData(double.NaN, 0, 25, false)]
    [InlineData(0, 0, double.NaN, false)]
    public void AZoneIsValidatedAtTheEdges(
        double lat,
        double lon,
        double radius,
        bool valid
    )
    {
        Assert.Equal(
            valid,
            Valid(
                new PublicTrackingOptions
                {
                    PrivacyZones = [Zone(lat: lat, lon: lon, radius: radius)],
                }
            )
        );
    }

    [Fact]
    public void NamesMustBeNonEmptyAndUniqueAndTheListIsCapped()
    {
        Assert.False(
            Valid(new PublicTrackingOptions { PrivacyZones = [Zone(" ")] })
        );
        Assert.False(
            Valid(
                new PublicTrackingOptions
                {
                    PrivacyZones = [Zone("A"), Zone("a ")],
                }
            )
        );
        Assert.True(
            Valid(
                new PublicTrackingOptions
                {
                    PrivacyZones = [Zone("A"), Zone("B")],
                }
            )
        );
        List<PrivacyZoneOptions> many = Enumerable
            .Range(0, PublicTrackingOptions.MaxPrivacyZones + 1)
            .Select(zoneIdx => Zone($"z{zoneIdx}"))
            .ToList();
        Assert.False(Valid(new PublicTrackingOptions { PrivacyZones = many }));
        Assert.True(
            Valid(
                new PublicTrackingOptions
                {
                    PrivacyZones =
                    [
                        .. many.Take(PublicTrackingOptions.MaxPrivacyZones),
                    ],
                }
            )
        );
    }

    [Fact]
    public void TheOptionsCapAndTheSettingsCapOnPrivacyZonesAreTheSameNumber() =>
        Assert.Equal(
            PrivacyZones.MaxZones,
            PublicTrackingOptions.MaxPrivacyZones
        );

    [Fact]
    public void ValidationMessagesNameTheIndexNeverTheZoneNameOrPosition()
    {
        ValidateOptionsResult result =
            new PublicTrackingOptionsValidator().Validate(
                null,
                new PublicTrackingOptions
                {
                    PrivacyZones = [Zone("Secret place", lat: 95)],
                }
            );

        string message = string.Join(' ', result.Failures!);
        Assert.Contains(
            "PrivacyZones:0:Lat",
            message,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain("Secret", message, StringComparison.Ordinal);
        Assert.DoesNotContain("95", message, StringComparison.Ordinal);
    }

    [Fact]
    public void ZonesAndTheHoldBackAreBoundFromConfigurationAndABadOneStopsStartup()
    {
        IConfigurationRoot good = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Nasha:Public:HoldBackNm"] = "40",
                    ["Nasha:Public:PrivacyZones:0:Name"] = "Sample zone",
                    ["Nasha:Public:PrivacyZones:0:Lat"] = "1.5",
                    ["Nasha:Public:PrivacyZones:0:Lon"] = "-2.5",
                }
            )
            .Build();
        IConfigurationRoot bad = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Nasha:Public:HoldBackNm"] = "900",
                }
            )
            .Build();

        PublicTrackingOptions options = new ServiceCollection()
            .AddNashaLib(good)
            .BuildServiceProvider()
            .GetRequiredService<IOptions<PublicTrackingOptions>>()
            .Value;

        Assert.Equal(40, options.HoldBackNm);
        PrivacyZoneOptions zone = Assert.Single(options.PrivacyZones);
        Assert.Equal((1.5, -2.5, 25), (zone.Lat, zone.Lon, zone.RadiusNm));
        Assert.Throws<OptionsValidationException>(() =>
            new ServiceCollection()
                .AddNashaLib(bad)
                .BuildServiceProvider()
                .GetRequiredService<IOptions<PublicTrackingOptions>>()
                .Value
        );
    }
}
