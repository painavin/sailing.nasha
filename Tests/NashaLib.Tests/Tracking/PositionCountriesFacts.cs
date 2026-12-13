// The country of a position and of a segment (open item #88, decision #120): polygons, the 22.2 km rule, a file that cannot be read, and what the splitter and a Rebuild store. Polygons and positions are made up.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

using NashaLib.Common;
using NashaLib.Tracking;

using Xunit;


namespace NashaLib.Tests;

internal sealed class FakeCountries(Func<double, double, string?> rule) : IPositionCountries
{
    public int Lookups { get; private set; }

    public string? CountryAt(double latitude, double longitude)
    {
        Lookups++;
        return rule(latitude, longitude);
    }

    public static FakeCountries Always(string? code) => new((_, _) => code);
}

internal sealed class FakeCountriesFile(Func<Stream> open) : ICountriesFile
{
    public int Opens { get; private set; }

    public Stream Open()
    {
        Opens++;
        return open();
    }
}

public sealed class PositionCountriesFacts
{
    // A square "AA" from 0 to 2 degrees; "AB" is a territory square inside its bounding box next door (2 to 3 degrees east); "ZZ" has the -99 code and only ISO_A2.
    private const string Square = """
        {"type":"FeatureCollection","features":[
          {"type":"Feature","properties":{"ISO_A2_EH":"AA","ISO_A2":"AA"},"geometry":{"type":"Polygon","coordinates":[[[0,0],[2,0],[2,2],[0,2],[0,0]]]}},
          {"type":"Feature","properties":{"ISO_A2_EH":"AB","ISO_A2":"AA"},"geometry":{"type":"Polygon","coordinates":[[[2,0],[3,0],[3,1],[2,1],[2,0]]]}},
          {"type":"Feature","properties":{"ISO_A2_EH":"-99","ISO_A2":"AC"},"geometry":{"type":"Polygon","coordinates":[[[10,10],[11,10],[11,11],[10,11],[10,10]]]}}
        ]}
        """;

    private static CountryPolygons Polygons() => CountryPolygons.Parse(new MemoryStream(Encoding.UTF8.GetBytes(Square)));

    [Fact]
    public void APointOnLandGetsThePolygonsCountry()
    {
        Assert.Equal("AA", Polygons().CountryAt(1.0, 1.0));
    }

    [Fact]
    public void ATerritoryGetsItsOwnCodeNotItsSovereigns()
    {
        Assert.Equal("AB", Polygons().CountryAt(0.5, 2.5));
    }

    [Fact]
    public void MinusNinetyNineFallsBackToTheIsoA2Attribute()
    {
        Assert.Equal("AC", Polygons().CountryAt(10.5, 10.5));
    }

    [Fact]
    public void ASeaPointWithin22KmGetsTheNearestCountry()
    {
        // About 20 km north of the north edge of "AA" (above its latitude 2), where no other polygon is closer.
        double latitude = 2.0 + 20.0 / 111.195;

        Assert.Equal("AA", Polygons().CountryAt(latitude, 1.0));
    }

    [Fact]
    public void ASeaPointBeyond22KmGetsNull()
    {
        double latitude = 2.0 + 23.0 / 111.195;

        Assert.Null(Polygons().CountryAt(latitude, 1.0));
    }

    [Fact]
    public void TheNearestOfTwoCountriesWinsAtSea()
    {
        // About 5.5 km north of "AB" and 55 km from "AA"'s east edge.
        Assert.Equal("AB", Polygons().CountryAt(1.05, 2.5));
    }

    [Theory]
    [InlineData(double.NaN, 0.0)]
    [InlineData(0.0, double.NaN)]
    [InlineData(91.0, 0.0)]
    [InlineData(0.0, 181.0)]
    public void APositionOffTheGlobeGetsNull(double latitude, double longitude)
    {
        Assert.Null(Polygons().CountryAt(latitude, longitude));
    }

    [Fact]
    public void AFeatureWithNoUsableCodeIsLeftOut()
    {
        string json = """{"type":"FeatureCollection","features":[{"type":"Feature","properties":{"ISO_A2_EH":"-99","ISO_A2":"-99"},"geometry":{"type":"Polygon","coordinates":[[[0,0],[2,0],[2,2],[0,2],[0,0]]]}}]}""";

        CountryPolygons polygons = CountryPolygons.Parse(new MemoryStream(Encoding.UTF8.GetBytes(json)));

        Assert.Equal(0, polygons.Count);
        Assert.Null(polygons.CountryAt(1.0, 1.0));
    }

    [Fact]
    public void TheFileIsOpenedOnceAndOnlyWhenFirstAsked()
    {
        FakeCountriesFile file = new(() => new MemoryStream(Encoding.UTF8.GetBytes(Square)));
        NaturalEarthCountries countries = new(file, new FakeLogger<NaturalEarthCountries>());
        Assert.Equal(0, file.Opens);

        Assert.Equal("AA", countries.CountryAt(1.0, 1.0));
        Assert.Equal("AB", countries.CountryAt(0.5, 2.5));

        Assert.Equal(1, file.Opens);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("garbage")]
    public void AFileThatCannotBeReadGivesNullAndOneWarning(string problem)
    {
        FakeCountriesFile file = new(() => problem == "missing" ? throw new FileNotFoundException("gone") : new MemoryStream(Encoding.UTF8.GetBytes("not json")));
        FakeLogger<NaturalEarthCountries> log = new();
        NaturalEarthCountries countries = new(file, log);

        Assert.Null(countries.CountryAt(1.0, 1.0));
        Assert.Null(countries.CountryAt(1.0, 1.0));

        Assert.Equal(1, file.Opens);
        Assert.Equal(LogLevel.Warning, Assert.Single(log.Collector.GetSnapshot()).Level);
    }

    [Fact]
    public void TheLocalFileSourceReadsTheFileAtItsPath()
    {
        string path = Path.Combine(Path.GetTempPath(), $"countries-{Guid.NewGuid():N}.geojson");
        File.WriteAllText(path, Square);
        try
        {
            Assert.Equal("AA", new NaturalEarthCountries(new LocalCountriesFile(path), new FakeLogger<NaturalEarthCountries>()).CountryAt(1.0, 1.0));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void TheOptionsRefuseAnEmptyFileAndABadContainerName()
    {
        CountriesOptionsValidator validator = new();

        Assert.True(validator.Validate(null, new CountriesOptions()).Succeeded);
        Assert.True(validator.Validate(null, new CountriesOptions { File = " " }).Failed);
        Assert.True(validator.Validate(null, new CountriesOptions { ContainerName = "Bad_Name" }).Failed);
    }

    [Fact]
    public void ALegGetsTheCountriesAtItsStartAndEndAndAStayAtItsCentre()
    {
        // South of 1.08 degrees north is "AA", further north "BB"; the track sails north across it.
        FakeCountries byPlace = new((latitude, _) => latitude < 1.08 ? "AA" : "BB");
        SyntheticTrack track = new SyntheticTrack().Start().Stay(840).Sail(120).Stay(1320);

        LegStaySplit split = new LegStaySplitter(FakeZones.Always("UTC"), byPlace).Split(Vessels.Nasha, [.. track.GpsFixes], new SplitRules(new SegmentOptions(), "UTC"));

        Segment leg = Assert.Single(split.Segments, segment => segment.Kind == SegmentKind.Leg);
        Assert.Equal(("AA", "BB"), (leg.StartCountry, leg.EndCountry));
        List<Segment> stays = [.. split.Segments.Where(segment => segment.Kind == SegmentKind.Stay)];
        Assert.Equal([("AA", "AA"), ("BB", "BB")], stays.Select(stay => (stay.StartCountry, stay.EndCountry)));
    }

    [Fact]
    public void ACodeThatIsNotTwoUpperCaseLettersIsNotStored()
    {
        SyntheticTrack track = new SyntheticTrack().Start().Stay(840);

        LegStaySplit split = new LegStaySplitter(FakeZones.Always("UTC"), FakeCountries.Always("usa")).Split(Vessels.Nasha, [.. track.GpsFixes], new SplitRules(new SegmentOptions(), "UTC"));

        Assert.Equal((null, null), (split.Segments[0].StartCountry, split.Segments[0].EndCountry));
    }

    [Fact]
    public void WithNoCountryLookupASegmentHasNone()
    {
        SyntheticTrack track = new SyntheticTrack().Start().Stay(840);

        LegStaySplit split = new LegStaySplitter(FakeZones.Always("UTC")).Split(Vessels.Nasha, [.. track.GpsFixes], new SplitRules(new SegmentOptions(), "UTC"));

        Assert.Equal((null, null), (split.Segments[0].StartCountry, split.Segments[0].EndCountry));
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
    public void ThePolygonSearchBoxWidensWithLatitude()
    {
        // At 60 degrees north a degree of longitude is half as long, so a point 20 km east of an edge still finds it.
        string json = """{"type":"FeatureCollection","features":[{"type":"Feature","properties":{"ISO_A2_EH":"AD","ISO_A2":"AD"},"geometry":{"type":"Polygon","coordinates":[[[0,59],[2,59],[2,61],[0,61],[0,59]]]}}]}""";
        CountryPolygons polygons = CountryPolygons.Parse(new MemoryStream(Encoding.UTF8.GetBytes(json)));
        double longitude = 2.0 + 20.0 / (111.195 * Math.Cos(60.0 * Math.PI / 180));

        Assert.Equal("AD", polygons.CountryAt(60.0, longitude));
        Assert.Null(polygons.CountryAt(60.0, 2.0 + 24.0 / (111.195 * Math.Cos(60.0 * Math.PI / 180))));
    }
}
