/*
 * Module Name
 *
 *      LegTitleFacts.cs
 *
 * Abstract
 *
 *      Open item #122: a Leg is titled from the places of the Stays around it,
 *      and the public title only from Stays the public may see: a hidden Stay,
 *      a Stay in a privacy zone, a Stay inside the delay and a Stay inside the
 *      hold-back give no name. Made-up open-ocean positions and names only.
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

public class LegTitleFacts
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

    [Theory]
    [InlineData("Made-up Cove", "Pretend Bay", "Made-up Cove to Pretend Bay")]
    [InlineData("Made-up Cove", null, "From Made-up Cove")]
    [InlineData(null, "Pretend Bay", "To Pretend Bay")]
    [InlineData("Made-up Cove", "made-up cove", "Round trip from Made-up Cove")]
    [InlineData("  Made-up Cove ", "   ", "From Made-up Cove")]
    [InlineData("   ", "Pretend Bay", "To Pretend Bay")]
    [InlineData(null, null, null)]
    [InlineData("  ", "", null)]
    public void ComposeJoinsTheTwoNamesByTheRules(
        string? origin,
        string? destination,
        string? expected
    ) => Assert.Equal(expected, LegTitles.Compose(origin, destination));

    [Fact]
    public void ANameIsCutAtTheMaximumLength() =>
        Assert.Equal(
            "From " + new string('x', SegmentPlaces.MaxLength),
            LegTitles.Compose(new string('x', 300), null)
        );

    // A Leg of four GPS fixes an hour apart, starting at the given day.
    private static PublicLeg Leg(
        double day,
        bool open = false,
        bool visible = true,
        double lat = 0,
        double lon = -30
    ) =>
        new(
            _t0.AddDays(day),
            _t0.AddDays(day).AddHours(3),
            open,
            Line(day, lat, lon),
            visible
        );

    private static List<GpsFix> Line(double day, double lat, double lon) =>
        [
            .. Enumerable
                .Range(0, 4)
                .Select(stepIdx => new GpsFix(
                    Vessels.Nasha,
                    "sample",
                    GpsFixSourceKind.Import,
                    $"g{day}-{stepIdx}",
                    _t0.AddDays(day).AddHours(stepIdx),
                    lat + stepIdx * 0.05,
                    lon,
                    true
                )),
        ];

    private static PublicStaySegment Stay(
        double day,
        string? place,
        bool visible = true,
        bool open = false,
        double lat = 10,
        double lon = -20
    ) =>
        new(
            _t0.AddDays(day),
            _t0.AddDays(day).AddHours(10),
            open,
            lat,
            lon,
            50,
            StayKind.Anchor,
            visible
        )
        {
            Place = place,
        };

    // The boat's own newest Leg and Stay, far from everything else: they are
    // withheld, so a test's neighbours are the ones before them.
    private static IEnumerable<PublicLeg> Tail => [Leg(50, lat: -40, lon: -50)];

    private static PublicStaySegment TailStay =>
        Stay(51, "Tail Cove", lat: -40, lon: -50);

    private static PublicPassagesResult Build(
        IEnumerable<PublicLeg> legs,
        IEnumerable<PublicStaySegment> stays,
        DateTimeOffset? cutoff = null,
        bool rulesOff = false,
        IReadOnlyList<GpsFix>? references = null,
        IReadOnlyList<PrivacyZoneArea>? zones = null
    ) =>
        PublicPassagesBuilder.Build(
            new PublicPassagesRequest(
                [.. legs, .. Tail],
                references ?? [],
                _since,
                cutoff ?? _far
            )
            {
                Stays = [.. stays, TailStay],
                RulesOff = rulesOff,
                Zones = zones ?? [],
            }
        );

    private static string? TitleOf(PublicPassagesResult result, double day) =>
        Assert
            .Single(result.Passages, passage =>
                passage.StartedAt == _t0.AddDays(day)
            )
            .Title;

    [Fact]
    public void ALegBetweenTwoPublicStaysIsNamedFromBoth()
    {
        PublicPassagesResult result = Build(
            [Leg(1), Leg(3)],
            [
                Stay(0, "Alpha Cove"),
                Stay(2, "Bravo Bay"),
                Stay(4, "Charlie Beach"),
            ]
        );

        Assert.Equal("Alpha Cove to Bravo Bay", TitleOf(result, 1));
        Assert.Equal("Bravo Bay to Charlie Beach", TitleOf(result, 3));
    }

    [Fact]
    public void AHiddenStayGivesNoNameAndTheSearchNeverStepsPastIt()
    {
        PublicPassagesResult result = Build(
            [Leg(1), Leg(3)],
            [
                Stay(0, "Alpha Cove"),
                Stay(2, "Hidden Bay", visible: false),
                Stay(4, "Charlie Beach"),
            ]
        );

        Assert.Equal("From Alpha Cove", TitleOf(result, 1));
        Assert.Equal("To Charlie Beach", TitleOf(result, 3));
        Assert.DoesNotContain(result.Passages, passage =>
            passage.Title!.Contains("Hidden", StringComparison.Ordinal)
        );
        Assert.DoesNotContain(result.Stays, stay => stay.Place == "Hidden Bay");
    }

    [Fact]
    public void AStayInAPrivacyZoneGivesNoName()
    {
        PrivacyZoneArea zone = new(10, -20, 1);
        PublicPassagesResult result = Build(
            [Leg(1)],
            [Stay(0, "Zoned Cove"), Stay(2, "Bravo Bay", lat: 20, lon: -10)],
            zones: [zone]
        );

        Assert.Equal("To Bravo Bay", TitleOf(result, 1));
    }

    [Fact]
    public void AStayInsideTheDelayGivesNoNameWhileTheLegBeforeItIsPublic()
    {
        // The cutoff falls between the Leg's end and the next Stay's end: the
        // Leg is public, the Stay is not yet.
        PublicPassagesResult result = Build(
            [Leg(1)],
            [Stay(0, "Alpha Cove"), Stay(2, "Recent Bay")],
            cutoff: _t0.AddDays(1).AddHours(12)
        );

        Assert.Equal("From Alpha Cove", TitleOf(result, 1));
        Assert.DoesNotContain(result.Stays, stay => stay.Place == "Recent Bay");
    }

    [Fact]
    public void AStayInsideTheHoldBackGivesNoName()
    {
        // The boat's newest GPS fix is next to the second Stay, which is held
        // back; the Leg and the first Stay are far from it.
        GpsFix near = new(
            Vessels.Nasha,
            "sample",
            GpsFixSourceKind.Import,
            "near",
            _t0.AddDays(60),
            30.01,
            -10.01,
            true
        );
        PublicPassagesResult result = Build(
            [Leg(1)],
            [Stay(0, "Alpha Cove"), Stay(2, "Held Bay", lat: 30, lon: -10)],
            references: [near]
        );

        Assert.Equal("From Alpha Cove", TitleOf(result, 1));
        Assert.DoesNotContain(result.Stays, stay => stay.Place == "Held Bay");
    }

    [Fact]
    public void AnOpenStayAndTheNewestStayGiveNoName()
    {
        PublicPassagesResult result = Build(
            [Leg(1)],
            [Stay(0, "Alpha Cove"), Stay(2, "Open Bay", open: true)]
        );

        Assert.Equal("From Alpha Cove", TitleOf(result, 1));
    }

    [Fact]
    public void TheSamePlaceAtBothEndsIsARoundTrip()
    {
        PublicPassagesResult result = Build(
            [Leg(1)],
            [Stay(0, "Alpha Cove"), Stay(2, "Alpha Cove")]
        );

        Assert.Equal("Round trip from Alpha Cove", TitleOf(result, 1));
    }

    [Fact]
    public void AnUnnamedOrWhitespaceEndIsLeftOutAndNeitherEndGivesNoTitle()
    {
        PublicPassagesResult result = Build(
            [Leg(1), Leg(3)],
            [Stay(0, null), Stay(2, "Bravo Bay"), Stay(4, "   ")]
        );

        Assert.Equal("To Bravo Bay", TitleOf(result, 1));
        Assert.Equal("From Bravo Bay", TitleOf(result, 3));
        Assert.Null(
            TitleOf(Build([Leg(1)], [Stay(0, null), Stay(2, "  ")]), 1)
        );
    }

    [Fact]
    public void TheFirstLegWithNoStayBeforeItIsNamedByWhereItEnds()
    {
        PublicPassagesResult result = Build([Leg(1)], [Stay(2, "Bravo Bay")]);

        Assert.Equal("To Bravo Bay", TitleOf(result, 1));
    }

    [Fact]
    public void ALegNeverTakesAStayFromBeyondAnotherLeg()
    {
        PublicPassagesResult result = Build(
            [Leg(1), Leg(3)],
            [Stay(0, "Alpha Cove"), Stay(4, "Charlie Beach")]
        );

        Assert.Equal("From Alpha Cove", TitleOf(result, 1));
        Assert.Equal("To Charlie Beach", TitleOf(result, 3));
    }

    [Fact]
    public void AnOpenLegIsFromItsOriginAndNeverGuessesADestinationWithTheRulesOff()
    {
        PublicPassagesResult result = Build(
            [Leg(1, open: true)],
            [Stay(0, "Alpha Cove")],
            rulesOff: true
        );

        Assert.Equal("From Alpha Cove", TitleOf(result, 1));
    }

    [Fact]
    public void AZeroDelayFollowsTheExistingRuleForTheNamesToo()
    {
        // Rules off: the delay and the hold-back no longer withhold a Stay, but
        // a hidden Stay and the newest Stay still do.
        PublicPassagesResult result = Build(
            [Leg(1), Leg(3)],
            [
                Stay(0, "Alpha Cove"),
                Stay(2, "Hidden Bay", visible: false),
                Stay(4, "Charlie Beach"),
            ],
            cutoff: _t0,
            rulesOff: true
        );

        Assert.Equal("From Alpha Cove", TitleOf(result, 1));
        Assert.Equal("To Charlie Beach", TitleOf(result, 3));
    }

    [Fact]
    public void ALegTheOwnerHidSendsNoTitleAtAll()
    {
        PublicPassagesResult result = Build(
            [Leg(1, visible: false), Leg(3)],
            [
                Stay(0, "Alpha Cove"),
                Stay(2, "Bravo Bay"),
                Stay(4, "Charlie Beach"),
            ]
        );

        Assert.DoesNotContain(result.Passages, passage =>
            passage.StartedAt == _t0.AddDays(1)
        );
        Assert.Equal("Bravo Bay to Charlie Beach", TitleOf(result, 3));
    }

    [Fact]
    public void EveryPieceOfASplitLegCarriesTheLegsTitle()
    {
        // A jump of 20 degrees in an hour is impossible; the Leg is cut in two
        // and both pieces keep the one title.
        List<GpsFix> jumpy =
        [
            .. Line(1, 0, -30),
            .. Enumerable
                .Range(0, 4)
                .Select(stepIdx => new GpsFix(
                    Vessels.Nasha,
                    "sample",
                    GpsFixSourceKind.Import,
                    $"j{stepIdx}",
                    _t0.AddDays(1).AddHours(4 + stepIdx),
                    20 + stepIdx * 0.05,
                    -30,
                    true
                )),
        ];
        PublicLeg split = new(
            _t0.AddDays(1),
            _t0.AddDays(1).AddHours(7),
            false,
            jumpy,
            true
        );

        PublicPassagesResult result = Build(
            [split],
            [Stay(0, "Alpha Cove"), Stay(2, "Bravo Bay")]
        );

        Assert.True(result.Passages.Count >= 2);
        Assert.All(
            result.Passages.Where(passage =>
                passage.StartedAt < _t0.AddDays(10)
            ),
            passage => Assert.Equal("Alpha Cove to Bravo Bay", passage.Title)
        );
    }
}
