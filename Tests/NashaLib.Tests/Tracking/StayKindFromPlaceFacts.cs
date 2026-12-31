/*
 * Module Name
 *
 *      StayKindFromPlaceFacts.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-processing.md section 5
 *      docs/architecture/mapping/basemap-and-places.md#kinds
 *
 * Abstract
 *
 *      A Stay's kind is guessed from the place at its centre: a marina or
 *      harbour makes a Marina, an anchorage an Anchor (Detected); Laid up by
 *      nights stays first; no place, or a bay, island or town, keeps the
 *      Marina (Default); an Owner's kind is never overwritten by a run or a
 *      Reprocess; the night counters follow the kind.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Mapping.GeoNames;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

internal sealed class PlaceKindCountries(PlaceMatch? match) : IPositionCountries
{
    public Task<string?> CountryAtAsync(
        double latitude,
        double longitude,
        CancellationToken cancellationToken
    ) => Task.FromResult<string?>(null);

    public Task<string?> PlaceNameAtAsync(
        double latitude,
        double longitude,
        CancellationToken cancellationToken
    ) => Task.FromResult(match?.Name);

    public Task<PlaceMatch?> PlaceAtAsync(
        double latitude,
        double longitude,
        CancellationToken cancellationToken
    ) => Task.FromResult(match);
}

public sealed class StayKindFromPlaceDetectorFacts
{
    private static readonly DateTimeOffset _t0 = new(
        2026,
        1,
        1,
        12,
        0,
        0,
        TimeSpan.Zero
    );

    private static Segment StayOf(int nights, bool open = false) =>
        SegmentStoreContract.Make(0, SegmentKind.Stay) with
        {
            Start = _t0,
            End = _t0.AddDays(nights),
            Open = open,
        };

    private static (StayKind Kind, ValueSource Source) Guess(
        int nights,
        PlaceKind? placeKind,
        bool open = false
    ) =>
        StayKindDetector.Guess(
            StayOf(nights, open),
            new SegmentOptions(),
            TimeZoneInfo.Utc,
            placeKind
        );

    [Theory]
    [InlineData(PlaceKind.Marina, StayKind.Marina)]
    [InlineData(PlaceKind.Harbour, StayKind.Marina)]
    [InlineData(PlaceKind.Anchorage, StayKind.Anchor)]
    public void AMarinaHarbourOrAnchoragePlaceIsDetected(
        PlaceKind placeKind,
        StayKind expected
    )
    {
        Assert.Equal((expected, ValueSource.Detected), Guess(2, placeKind));
    }

    [Theory]
    [InlineData(PlaceKind.Bay)]
    [InlineData(PlaceKind.Island)]
    [InlineData(PlaceKind.Point)]
    [InlineData(PlaceKind.Town)]
    [InlineData(PlaceKind.Region)]
    [InlineData(PlaceKind.Other)]
    [InlineData(null)]
    public void AnyOtherPlaceOrNoneKeepsTheMarinaDefault(PlaceKind? placeKind)
    {
        Assert.Equal(
            (StayKind.Marina, ValueSource.Default),
            Guess(2, placeKind)
        );
    }

    [Theory]
    [InlineData(59, StayKind.Anchor, ValueSource.Detected)]
    [InlineData(60, StayKind.LaidUp, ValueSource.Detected)]
    public void LaidUpByNightsIsFirstAndAnAnchorageBelowTheThresholdIsAnAnchor(
        int nights,
        StayKind kind,
        ValueSource source
    )
    {
        Assert.Equal((kind, source), Guess(nights, PlaceKind.Anchorage));
    }

    [Fact]
    public void AnOpenStayIsGuessedOnItsSpanSoFarAndItsPlace()
    {
        Assert.Equal(
            (StayKind.Anchor, ValueSource.Detected),
            Guess(1, PlaceKind.Anchorage, open: true)
        );
        Assert.Equal(
            (StayKind.LaidUp, ValueSource.Detected),
            Guess(61, PlaceKind.Anchorage, open: true)
        );
    }

    [Theory]
    [InlineData(ValueSource.Owner, StayKind.Mooring)]
    [InlineData(ValueSource.Detected, StayKind.LaidUp)]
    public void WithPlaceNeverOverwritesAnOwnerKindOrADetectedLaidUp(
        ValueSource source,
        StayKind kind
    )
    {
        Segment stay = StayOf(2) with
        {
            StayKind = kind,
            StayKindSource = source,
        };

        Segment result = StayKindDetector.WithPlace(stay, PlaceKind.Anchorage);

        Assert.Equal((kind, source), (result.StayKind, result.StayKindSource));
    }

    [Fact]
    public void WithPlaceRefinesADefaultAndLeavesTheVisibilityAlone()
    {
        Segment stay = StayOf(2) with
        {
            StayKind = StayKind.Marina,
            StayKindSource = ValueSource.Default,
            PublicVisible = false,
        };

        Segment result = StayKindDetector.WithPlace(stay, PlaceKind.Anchorage);

        Assert.Equal(
            (StayKind.Anchor, ValueSource.Detected, false),
            (result.StayKind!.Value, result.StayKindSource!.Value, false)
        );
        Assert.False(result.PublicVisible);
        Assert.False(
            StayKindDetector.HidesByDefault(
                StayKind.Anchor,
                ValueSource.Detected
            )
        );
        Assert.False(
            StayKindDetector.HidesByDefault(
                StayKind.Marina,
                ValueSource.Detected
            )
        );
    }

    [Fact]
    public void ThePlaceRulesReturnTheKindOfThePlaceTheyPicked()
    {
        List<(GeoNamesPoint Place, double Metres)> near =
        [
            (Point(1, "Town", "P", "PPL"), 100),
            (Point(2, "The Roads", "H", "ANCH"), 500),
            (Point(3, "Bay", "H", "BAY"), 200),
        ];

        Assert.Equal(
            new PlaceMatch("The Roads", PlaceKind.Anchorage),
            PlaceNameRules.ChoosePlace(near)
        );
        Assert.Equal("The Roads", PlaceNameRules.Choose(near));
        near.Add((Point(4, "Berth", "S", "MAR"), 250));
        Assert.Equal(
            new PlaceMatch("Berth", PlaceKind.Marina),
            PlaceNameRules.ChoosePlace(near)
        );
        Assert.Null(PlaceNameRules.ChoosePlace([]));
    }

    private static GeoNamesPoint Point(
        long id,
        string name,
        string featureClass,
        string featureCode
    ) =>
        new(id, 1, -30, "AA")
        {
            Name = name,
            FeatureClass = featureClass,
            FeatureCode = featureCode,
            Population = 5_000,
        };
}

public sealed class StayKindFromPlaceRunFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static PassageLogRig RigWith(PlaceKind? kind) =>
        new(
            countries: new PlaceKindCountries(
                kind is { } placeKind ? new PlaceMatch("Spot", placeKind) : null
            )
        );

    private static SyntheticTrack Track() =>
        new SyntheticTrack().Start().Stay(840).Sail(120).Stay(1320);

    private static IEnumerable<Segment> Stays(IEnumerable<Segment> segments) =>
        segments.Where(segment => segment.Kind == SegmentKind.Stay);

    [Theory]
    [InlineData(PlaceKind.Marina, StayKind.Marina, ValueSource.Detected)]
    [InlineData(PlaceKind.Harbour, StayKind.Marina, ValueSource.Detected)]
    [InlineData(PlaceKind.Anchorage, StayKind.Anchor, ValueSource.Detected)]
    [InlineData(PlaceKind.Bay, StayKind.Marina, ValueSource.Default)]
    [InlineData(PlaceKind.Town, StayKind.Marina, ValueSource.Default)]
    [InlineData(null, StayKind.Marina, ValueSource.Default)]
    public async Task EveryStayGetsTheKindOfThePlaceAtItsCentre(
        PlaceKind? placeKind,
        StayKind kind,
        ValueSource source
    )
    {
        PassageLogRig rig = RigWith(placeKind);
        await rig.WriteAsync(Track().GpsFixes);

        await rig.ProcessAsync();

        List<Segment> stays = [.. Stays(await rig.StoredAsync())];
        Assert.Equal(2, stays.Count);
        Assert.All(stays, stay =>
        {
            Assert.Equal(
                (kind, source, true),
                (
                    stay.StayKind!.Value,
                    stay.StayKindSource!.Value,
                    stay.PublicVisible
                )
            );
        });
    }

    [Fact]
    public async Task AReprocessDerivesADetectedKindAgainAndNeverAnOwnerKind()
    {
        PassageLogRig rig = RigWith(PlaceKind.Marina);
        await rig.WriteAsync(Track().GpsFixes);
        await rig.ProcessAsync();
        List<Segment> stays = [.. Stays(await rig.StoredAsync())];
        await rig.Inner.SetStayKindAsync(
            Vessels.Nasha,
            stays[0].Id,
            StayKind.Mooring,
            None
        );
        rig.UpgradeCountries(
            new PlaceKindCountries(new PlaceMatch("Spot", PlaceKind.Anchorage))
        );

        await rig.ProcessAsync();
        await rig.ReprocessAsync();

        List<Segment> after = [.. Stays(await rig.StoredAsync())];
        Assert.Equal(
            (StayKind.Mooring, ValueSource.Owner),
            (after[0].StayKind!.Value, after[0].StayKindSource!.Value)
        );
        Assert.Equal(
            (StayKind.Anchor, ValueSource.Detected),
            (after[1].StayKind!.Value, after[1].StayKindSource!.Value)
        );
    }

    [Fact]
    public async Task AnOrdinaryRunDoesNotOverwriteAnOwnerKindOfAnOpenStay()
    {
        PassageLogRig rig = RigWith(PlaceKind.Anchorage);
        SyntheticTrack track = new SyntheticTrack().Start().Stay(840);
        await rig.WriteAsync(track.GpsFixes);
        await rig.ProcessAsync();
        Segment stay = Assert.Single(await rig.StoredAsync());
        await rig.Inner.SetStayKindAsync(
            Vessels.Nasha,
            stay.Id,
            StayKind.Marina,
            None
        );
        int written = track.GpsFixes.Count;
        track.Stay(120);
        await rig.WriteAsync(track.GpsFixes.Skip(written));

        await rig.ProcessAsync();

        Segment kept = Assert.Single(await rig.StoredAsync());
        Assert.Equal(
            (StayKind.Marina, ValueSource.Owner),
            (kept.StayKind!.Value, kept.StayKindSource!.Value)
        );
    }

    [Fact]
    public async Task ADetectedAnchorStayCountsInTheAnchorCounter()
    {
        PassageLogRig rig = RigWith(PlaceKind.Anchorage);
        await rig.WriteAsync(
            new SyntheticTrack().Start().Stay(60 * 24 * 3).GpsFixes
        );
        await rig.ProcessAsync();
        List<Segment> stored = await rig.StoredAsync();
        DateTimeOffset since = stored.Min(segment => segment.Start).AddDays(-1);

        LifetimeStats stats = LifetimeStatsCalculator.Calculate(
            new LifetimeStatsRequest(stored, since, since.AddDays(30))
        );

        Assert.Equal(
            (StayKind.Anchor, true, true),
            (
                stored[0].StayKind!.Value,
                stats.NightsAtAnchor > 0,
                stats.NightsInMarina == 0
            )
        );
    }
}
