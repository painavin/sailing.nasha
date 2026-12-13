// The zone of a position (open item #87): GeoTimeZone resolves on this machine, falls back only when it cannot, and a stored zone is judged once. Positions are made up.
using System;
using System.Collections.Generic;
using System.Linq;

using NashaLib.Common;
using NashaLib.Tracking;

using Xunit;


namespace NashaLib.Tests;

// A lookup the test controls: the zone by a rule, and a count of the lookups made.
internal sealed class FakeZones(Func<double, double, string?> rule) : IPositionZones
{
    public int Lookups { get; private set; }

    public string? ZoneIdAt(double latitude, double longitude)
    {
        Lookups++;
        return rule(latitude, longitude);
    }

    public static FakeZones Always(string? id) => new((_, _) => id);
}

public sealed class PositionZonesFacts
{
    private readonly GeoPositionZones _geo = GeoPositionZones.Instance;

    [Fact]
    public void OpenSeaResolvesToAnEtcZoneThatThisMachineKnows()
    {
        string? id = _geo.ZoneIdAt(0.0, -30.0);

        Assert.StartsWith("Etc/GMT", id, StringComparison.Ordinal);
        Assert.NotNull(SegmentZones.Find(id));
        Assert.Equal(TimeSpan.FromHours(-2), SegmentZones.Find(id)!.BaseUtcOffset);
    }

    [Fact]
    public void EitherSideOfAZoneBorderGivesItsOwnZone()
    {
        string? west = _geo.ZoneIdAt(0.0, -22.6);
        string? east = _geo.ZoneIdAt(0.0, -22.4);

        Assert.NotEqual(west, east);
        Assert.Equal(TimeSpan.FromHours(-2), SegmentZones.Find(west)!.BaseUtcOffset);
        Assert.Equal(TimeSpan.FromHours(-1), SegmentZones.Find(east)!.BaseUtcOffset);
    }

    [Fact]
    public void EitherSideOfTheAntimeridianIsTwelveHoursEitherWay()
    {
        TimeSpan west = SegmentZones.Find(_geo.ZoneIdAt(0.0, 179.9))!.BaseUtcOffset;
        TimeSpan east = SegmentZones.Find(_geo.ZoneIdAt(0.0, -179.9))!.BaseUtcOffset;

        Assert.Equal((TimeSpan.FromHours(12), TimeSpan.FromHours(-12)), (west, east));
    }

    [Theory]
    [InlineData(91.0, 0.0)]
    [InlineData(-91.0, 0.0)]
    [InlineData(0.0, 181.0)]
    [InlineData(double.NaN, 0.0)]
    public void APositionTheLookupCannotResolveIsNullAndNeverThrows(double latitude, double longitude)
    {
        Assert.Null(_geo.ZoneIdAt(latitude, longitude));
    }

    [Fact]
    public void TheEtcZonesAGeoLookupAnswersAtSeaAreKnownOnThisMachine()
    {
        // The ids a made-up open-sea sweep can store; a machine that did not know one would read it as absent and derive it again.
        foreach (double lon in new[] { -179.0, -150.0, -120.0, -90.0, -60.0, -30.0, 0.0, 30.0, 60.0, 90.0, 120.0, 150.0, 179.0 })
        {
            Assert.NotNull(SegmentZones.Find(_geo.ZoneIdAt(0.0, lon)));
        }
    }

    [Fact]
    public void AnIdThisMachineDoesNotKnowCountsAsAbsentForAReader()
    {
        Assert.Null(SegmentZones.Find("Not/AZone"));
        Assert.Null(SegmentZones.Find(""));
        Assert.Null(SegmentZones.Find(null));
        Segment stay = SegmentStoreContract.Make(0, SegmentKind.Stay) with { StartTimeZone = "Not/AZone", Centre = new GeoPoint(1, 2) };

        Assert.Equal("Asia/Tokyo", SegmentZones.StartZone(stay, FakeZones.Always("Asia/Tokyo")).Id);
        Assert.Equal(TimeZoneInfo.Utc, SegmentZones.StartZone(stay, FakeZones.Always(null)));
    }

    [Fact]
    public void AStoredZoneIsUsedWithoutAnyLookup()
    {
        FakeZones lookup = FakeZones.Always("Asia/Tokyo");
        Segment leg = SegmentStoreContract.Make(0) with { StartTimeZone = "Europe/Paris", EndTimeZone = "Asia/Kolkata" };

        Assert.Equal("Europe/Paris", SegmentZones.StartZone(leg, lookup).Id);
        Assert.Equal("Asia/Kolkata", SegmentZones.EndZone(leg, lookup).Id);
        Assert.Equal(0, lookup.Lookups);
    }

    [Fact]
    public void KeepOwnerChoicesKeepsTheStoredZoneAndFillsAMissingOneFromTheNewSegment()
    {
        Segment incoming = SegmentStoreContract.Make(0) with { StartTimeZone = "Asia/Tokyo", EndTimeZone = "Asia/Tokyo" };
        Segment stored = incoming with { StartTimeZone = "Europe/Paris", EndTimeZone = null };

        Segment kept = SegmentChecks.KeepOwnerChoices(incoming, stored);

        Assert.Equal(("Europe/Paris", "Asia/Tokyo"), (kept.StartTimeZone, kept.EndTimeZone));
    }

    [Fact]
    public void AStoredZoneThatIsNotTextReadsAsAbsentAndAZoneIdRoundTripsAsWritten()
    {
        Segment stay = SegmentStoreContract.Make(0, SegmentKind.Stay) with { StartTimeZone = "Asia/Tokyo", EndTimeZone = "Asia/Tokyo" };
        System.Text.Json.Nodes.JsonObject document = SegmentDocument.ToDocument(stay);

        Segment same = SegmentDocument.FromDocument(Vessels.Nasha, (System.Text.Json.Nodes.JsonObject)document.DeepClone());
        document["startTimeZone"] = 5;
        document["endTimeZone"] = System.Text.Json.Nodes.JsonValue.Create("Not/AZone");
        Segment odd = SegmentDocument.FromDocument(Vessels.Nasha, document);

        Assert.Equal(("Asia/Tokyo", "Asia/Tokyo"), (same.StartTimeZone, same.EndTimeZone));
        Assert.Null(odd.StartTimeZone);
        Assert.Null(SegmentZones.Find(odd.EndTimeZone));
        Assert.Equal("Asia/Tokyo", SegmentZones.StartZone(odd, FakeZones.Always("Asia/Tokyo")).Id);
    }

    [Fact]
    public void TheDefaultSplitterVersionNamesNoZone()
    {
        string version = new SplitRules(new SegmentOptions(), "Asia/Tokyo").SplitterVersion;

        Assert.DoesNotContain("tz=", version, StringComparison.Ordinal);
        Assert.DoesNotContain("Asia", version, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("3;stay=400m/30min;move=0.5kn/10min;gap=1h;gate=20kn;minleg=2;stay-kind=1;tz=America/New_York", true)]
    [InlineData("4;stay=400m/30min;move=0.5kn/10min;gap=1h;gate=20kn;minleg=2;stay-kind=1", true)]
    [InlineData("3;anything", true)]
    [InlineData("2;anything", false)]
    [InlineData("1;anything", false)]
    [InlineData("99;stay=400m/30min", false)]
    [InlineData("0;stay=400m/30min", false)]
    [InlineData("-3;stay=400m/30min", false)]
    [InlineData("x;stay=400m/30min", false)]
    [InlineData("3", false)]
    [InlineData(";stay", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void OlderVersionsAreAcceptedAndMalformedOrNewerOnesFailClosed(string? version, bool accepted)
    {
        Assert.Equal(accepted, SplitterVersions.IsAccepted(version));
    }
}
