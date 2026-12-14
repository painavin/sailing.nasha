// The country of a segment (open items #88 and #90, decision #131): what the processor stores for a Stay and a Leg, and the rules an ordinary run and a Rebuild keep. Positions are made up.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using NashaLib.Common;
using NashaLib.Tracking;

using Xunit;

namespace NashaLib.Tests;

internal sealed class FakeCountries(Func<double, double, string?> rule) : IPositionCountries
{
    public int Lookups { get; private set; }

    public Task<string?> CountryAtAsync(double latitude, double longitude, CancellationToken cancellationToken)
    {
        Lookups++;
        return Task.FromResult(rule(latitude, longitude));
    }

    public static FakeCountries Always(string? code) => new((_, _) => code);
}

public sealed class PositionCountriesFacts
{
    [Fact]
    public async Task ALegGetsTheCountriesAtItsStartAndEndAndAStayAtItsCentre()
    {
        // South of 1.08 degrees north is "AA", further north "BB"; the track sails north across it.
        FakeCountries byPlace = new((latitude, _) => latitude < 1.08 ? "AA" : "BB");
        PassageLogRig rig = new(countries: byPlace);
        await rig.WriteAsync(new SyntheticTrack().Start().Stay(840).Sail(120).Stay(1320).GpsFixes);

        await rig.ProcessAsync();

        List<Segment> stored = [.. await rig.StoredAsync()];
        Segment leg = Assert.Single(stored, segment => segment.Kind == SegmentKind.Leg);
        Assert.Equal(("AA", "BB"), (leg.StartCountry, leg.EndCountry));
        Assert.Equal([("AA", "AA"), ("BB", "BB")], stored.Where(segment => segment.Kind == SegmentKind.Stay).Select(stay => (stay.StartCountry, stay.EndCountry)));
    }

    [Fact]
    public async Task AStayIsLookedUpAtItsCentreAndALegAtBothEnds()
    {
        List<(double Latitude, double Longitude)> asked = [];
        PassageLogRig rig = new(countries: new FakeCountries((latitude, longitude) =>
        {
            asked.Add((latitude, longitude));
            return "AA";
        }));
        await rig.WriteAsync(new SyntheticTrack().Start().Stay(840).Sail(120).Stay(1320).GpsFixes);

        await rig.ProcessAsync();

        List<Segment> stored = [.. await rig.StoredAsync()];
        foreach (Segment segment in stored)
        {
            GeoPoint[] points = segment.Kind == SegmentKind.Stay ? [segment.Centre!] : [segment.StartPosition, segment.EndPosition];
            foreach (GeoPoint point in points)
            {
                Assert.Contains((point.Latitude, point.Longitude), asked);
            }
        }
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

        Assert.All(await rig.StoredAsync(), segment => Assert.Equal((null, null), (segment.StartCountry, segment.EndCountry)));
    }

    [Fact]
    public async Task AnOrdinaryRunKeepsAStoredCountryAndOnlyARebuildDerivesItAgain()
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
        await rig.RebuildAsync();
        Segment rebuilt = Assert.Single(await rig.StoredAsync());

        Assert.Equal(("AA", "AA"), (ordinary.StartCountry, ordinary.EndCountry));
        Assert.Equal(("BB", "BB"), (rebuilt.StartCountry, rebuilt.EndCountry));
    }

    [Fact]
    public async Task ARebuildFillsTheCountriesOfSegmentsStoredWithNone()
    {
        PassageLogRig rig = new();
        await rig.WriteAsync(new SyntheticTrack().Start().Stay(840).Sail(120).Stay(1320).GpsFixes);
        await rig.ProcessAsync();
        Assert.All(await rig.StoredAsync(), segment => Assert.Null(segment.StartCountry));
        rig.UpgradeCountries(FakeCountries.Always("AA"));

        await rig.ProcessAsync();
        Assert.All(await rig.StoredAsync(), segment => Assert.Null(segment.StartCountry));
        await rig.RebuildAsync();

        Assert.All(await rig.StoredAsync(), segment => Assert.Equal(("AA", "AA"), (segment.StartCountry, segment.EndCountry)));
    }

    [Fact]
    public async Task AnOpenLegsEndCountryMovesWithItsEndAndItsStartCountryStays()
    {
        FakeCountries byPlace = new((latitude, _) => latitude < 1.08 ? "AA" : "BB");
        PassageLogRig rig = new(countries: byPlace);
        SyntheticTrack track = new SyntheticTrack().Start().Stay(840).Sail(30);
        await rig.WriteAsync(track.GpsFixes);
        await rig.ProcessAsync();
        Segment before = Assert.Single(await rig.StoredAsync(), segment => segment.Kind == SegmentKind.Leg);
        int written = track.GpsFixes.Count;

        track.Sail(120);
        await rig.WriteAsync(track.GpsFixes.Skip(written));
        await rig.ProcessAsync();

        Segment after = Assert.Single(await rig.StoredAsync(), segment => segment.Kind == SegmentKind.Leg);
        Assert.Equal(("AA", "AA"), (before.StartCountry, before.EndCountry));
        Assert.Equal(("AA", "BB"), (after.StartCountry, after.EndCountry));
    }

    [Fact]
    public async Task ALookupThatAnswersNullLeavesTheCountryNull()
    {
        PassageLogRig rig = new(countries: FakeCountries.Always(null));
        await rig.WriteAsync(new SyntheticTrack().Start().Stay(840).Sail(120).Stay(1320).GpsFixes);

        await rig.ProcessAsync();

        Assert.All(await rig.StoredAsync(), segment => Assert.Equal((null, null), (segment.StartCountry, segment.EndCountry)));
    }
}
