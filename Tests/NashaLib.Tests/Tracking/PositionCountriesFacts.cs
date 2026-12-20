/*
 * Module Name
 *
 *      PositionCountriesFacts.cs
 *
 * Reference
 *
 *      docs/architecture/mapping/basemap-and-places.md#kinds
 *
 * Abstract
 *
 *      The country and the place name of a Stay (narrowing #131): what the
 *      processor stores for a Stay from its centre, none for a Leg, and the
 *      rules an ordinary run and a Reprocess keep. Positions are made up.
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
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

internal sealed class FakeCountries(
    Func<double, double, string?> rule,
    Func<double, double, string?>? placeRule = null
) : IPositionCountries
{
    public int Lookups { get; private set; }

    public int PlaceLookups { get; private set; }

    public Task<string?> CountryAtAsync(
        double latitude,
        double longitude,
        CancellationToken cancellationToken
    )
    {
        Lookups++;
        return Task.FromResult(rule(latitude, longitude));
    }

    public Task<string?> PlaceNameAtAsync(
        double latitude,
        double longitude,
        CancellationToken cancellationToken
    )
    {
        PlaceLookups++;
        return Task.FromResult(placeRule?.Invoke(latitude, longitude));
    }

    public static FakeCountries Always(string? code, string? place = null) =>
        new((_, _) => code, (_, _) => place);
}

public sealed class PositionCountriesFacts
{
    [Fact]
    public async Task AStayGetsItsCountryAtItsCentreAndALegGetsNone()
    {
        // South of 1.08 degrees north is "AA", further north "BB"; the track
        // sails north across it.
        FakeCountries byPlace = new(
            (latitude, _) => latitude < 1.08 ? "AA" : "BB"
        );
        PassageLogRig rig = new(countries: byPlace);
        await rig.WriteAsync(
            new SyntheticTrack().Start().Stay(840).Sail(120).Stay(1320).GpsFixes
        );

        await rig.ProcessAsync();

        List<Segment> stored = [.. await rig.StoredAsync()];
        Assert.Null(
            Assert
                .Single(stored, segment => segment.Kind == SegmentKind.Leg)
                .Country
        );
        Assert.Equal(
            ["AA", "BB"],
            stored
                .Where(segment => segment.Kind == SegmentKind.Stay)
                .Select(stay => stay.Country)
        );
    }

    [Fact]
    public async Task AStayIsLookedUpAtItsCentreAndALegIsNeverLookedUp()
    {
        List<(double Latitude, double Longitude)> asked = [];
        FakeCountries fake = new(
            (latitude, longitude) =>
            {
                asked.Add((latitude, longitude));
                return "AA";
            }
        );
        PassageLogRig rig = new(countries: fake);
        await rig.WriteAsync(
            new SyntheticTrack().Start().Stay(840).Sail(120).Stay(1320).GpsFixes
        );

        await rig.ProcessAsync();

        List<Segment> stored = [.. await rig.StoredAsync()];
        List<Segment> stays =
        [
            .. stored.Where(segment => segment.Kind == SegmentKind.Stay),
        ];
        Assert.Equal(stays.Count, fake.Lookups);
        Assert.Equal(stays.Count, fake.PlaceLookups);
        foreach (Segment stay in stays)
        {
            Assert.Contains(
                (stay.Centre!.Latitude, stay.Centre.Longitude),
                asked
            );
        }

        Segment leg = Assert.Single(stored, segment =>
            segment.Kind == SegmentKind.Leg
        );
        Assert.DoesNotContain(
            (leg.StartPosition.Latitude, leg.StartPosition.Longitude),
            asked
        );
        Assert.DoesNotContain(
            (leg.EndPosition.Latitude, leg.EndPosition.Longitude),
            asked
        );
    }

    [Theory]
    [InlineData("usa")]
    [InlineData("U1")]
    [InlineData("")]
    public async Task ACodeThatIsNotTwoUpperCaseLettersIsNotStored(string code)
    {
        PassageLogRig rig = new(countries: FakeCountries.Always(code));
        await rig.WriteAsync(new SyntheticTrack().Start().Stay(840).GpsFixes);

        await rig.ProcessAsync();

        Assert.All(await rig.StoredAsync(), segment =>
            Assert.Null(segment.Country)
        );
    }

    [Fact]
    public async Task AnOrdinaryRunKeepsAStoredCountryAndOnlyAReprocessDerivesItAgain()
    {
        PassageLogRig rig = new(countries: FakeCountries.Always("AA"));
        SyntheticTrack track = new SyntheticTrack().Start().Stay(840);
        await rig.WriteAsync(track.GpsFixes);
        await rig.ProcessAsync();
        rig.UpgradeCountries(FakeCountries.Always("BB"));
        int written = track.GpsFixes.Count;
        track.Stay(60);
        await rig.WriteAsync(track.GpsFixes.Skip(written));

        await rig.ProcessAsync();
        Segment ordinary = Assert.Single(await rig.StoredAsync());
        await rig.ReprocessAsync();
        Segment reprocessed = Assert.Single(await rig.StoredAsync());

        Assert.Equal("AA", ordinary.Country);
        Assert.Equal("BB", reprocessed.Country);
    }

    [Fact]
    public async Task AReprocessFillsTheCountryOfStaysStoredWithNone()
    {
        PassageLogRig rig = new();
        await rig.WriteAsync(
            new SyntheticTrack().Start().Stay(840).Sail(120).Stay(1320).GpsFixes
        );
        await rig.ProcessAsync();
        Assert.All(await rig.StoredAsync(), segment =>
            Assert.Null(segment.Country)
        );
        rig.UpgradeCountries(FakeCountries.Always("AA"));

        await rig.ProcessAsync();
        Assert.All(await rig.StoredAsync(), segment =>
            Assert.Null(segment.Country)
        );
        await rig.ReprocessAsync();

        List<Segment> stored = [.. await rig.StoredAsync()];
        Assert.All(
            stored.Where(segment => segment.Kind == SegmentKind.Stay),
            stay => Assert.Equal("AA", stay.Country)
        );
        Assert.Null(
            Assert
                .Single(stored, segment => segment.Kind == SegmentKind.Leg)
                .Country
        );
    }

    [Fact]
    public async Task ALookupThatAnswersNullLeavesTheCountryAndPlaceNull()
    {
        PassageLogRig rig = new(countries: FakeCountries.Always(null));
        await rig.WriteAsync(
            new SyntheticTrack().Start().Stay(840).Sail(120).Stay(1320).GpsFixes
        );

        await rig.ProcessAsync();

        Assert.All(await rig.StoredAsync(), segment =>
            Assert.Equal(
                (null, null, null),
                (segment.Country, segment.Place, segment.PlaceSource)
            )
        );
    }
}
