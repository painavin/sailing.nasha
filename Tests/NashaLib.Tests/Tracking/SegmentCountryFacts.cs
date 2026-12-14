// The reserved country fields of a Segment (open item #88): stored, tolerant to read, kept by an ordinary run, set only by the processor and never public. Positions are made up.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

using NashaLib.Common;
using NashaLib.Tracking;

using Xunit;


namespace NashaLib.Tests;

public sealed class SegmentCountryFacts
{
    private static CancellationToken None => CancellationToken.None;

    public static IEnumerable<object[]> Stores() =>
    [
        [new InMemorySegmentStore()],
        [new CosmosSegmentStore(new FakeLogbookDocuments())],
    ];

    [Theory]
    [MemberData(nameof(Stores))]
    internal async Task TheTwoCountriesRoundTripThroughEveryStore(ISegmentStore store)
    {
        Segment stay = SegmentStoreContract.Make(0, SegmentKind.Stay) with { StartCountry = "US", EndCountry = "US" };
        Segment leg = SegmentStoreContract.Make(5) with { StartCountry = "US", EndCountry = "CA" };

        await store.UpsertAsync(Vessels.Nasha, [stay, leg], None);

        IReadOnlyList<Segment> stored = (await store.ListAsync(Vessels.Nasha, new SegmentRange(), None)).Value;
        Assert.Equal([("US", "US"), ("US", "CA")], stored.Select(segment => (segment.StartCountry, segment.EndCountry)));
    }

    [Theory]
    [MemberData(nameof(Stores))]
    internal async Task AnOrdinaryUpsertKeepsAStoredCountryAndAFreshSegmentHasNone(ISegmentStore store)
    {
        Segment leg = SegmentStoreContract.Make(5);
        await store.UpsertAsync(Vessels.Nasha, [leg with { StartCountry = "US", EndCountry = "CA" }], None);

        await store.UpsertAsync(Vessels.Nasha, [leg with { Open = true }], None);

        Segment after = Assert.Single((await store.ListAsync(Vessels.Nasha, new SegmentRange(), None)).Value);
        Assert.Equal((true, "US", "CA"), (after.Open, after.StartCountry, after.EndCountry));
        Assert.Null(SegmentStoreContract.Make(5).StartCountry);
    }

    [Theory]
    [InlineData("us")]
    [InlineData("USA")]
    [InlineData("U")]
    [InlineData("U1")]
    [InlineData("")]
    [InlineData("É1")]
    public void AMalformedCodeReadsAsNullAndNeverFailsTheRead(string code)
    {
        JsonObject document = SegmentDocument.ToDocument(SegmentStoreContract.Make(5) with { StartCountry = "US" });
        document["startCountry"] = code;
        document["endCountry"] = 7;

        Segment read = SegmentDocument.FromDocument(Vessels.Nasha, document);

        Assert.Null(read.StartCountry);
        Assert.Null(read.EndCountry);
        Assert.Null(SegmentChecks.ToStoredPrecision(SegmentStoreContract.Make(5) with { StartCountry = code }).StartCountry);
    }

    [Fact]
    public void ADocumentWithNoCountryReadsNullAndAValidOneIsKept()
    {
        JsonObject document = SegmentDocument.ToDocument(SegmentStoreContract.Make(5));
        document.Remove("startCountry");
        document.Remove("endCountry");

        Segment none = SegmentDocument.FromDocument(Vessels.Nasha, document);
        document["startCountry"] = "NZ";
        Segment some = SegmentDocument.FromDocument(Vessels.Nasha, document);

        Assert.Equal((null, null), (none.StartCountry, none.EndCountry));
        Assert.Equal(("NZ", null), (some.StartCountry, some.EndCountry));
    }

    [Fact]
    public async Task AnOrdinaryFullAndIncrementalRunKeepTheStoredCountryAndOnlyARebuildClearsIt()
    {
        List<GpsFix> all = new SyntheticTrack().Start().Stay(840).Sail(120).Stay(1320).GpsFixes;
        PassageLogRig rig = new();
        await rig.WriteAsync(all.Take(all.Count - 10));
        await rig.ProcessAsync();
        foreach (Segment segment in await rig.StoredAsync())
        {
            await rig.Inner.UpsertAsync(Vessels.Nasha, [segment with { StartCountry = "US", EndCountry = "US" }], None);
        }

        await rig.WriteAsync(all.Skip(all.Count - 10));
        await rig.ProcessAsync();
        await rig.ProcessAsync();

        Assert.All(await rig.StoredAsync(), segment => Assert.Equal(("US", "US"), (segment.StartCountry, segment.EndCountry)));

        await rig.RebuildAsync();

        Assert.All(await rig.StoredAsync(), segment => Assert.Equal((null, null), (segment.StartCountry, segment.EndCountry)));
    }

    [Fact]
    public async Task ASplitterRunSetsNoCountry()
    {
        PassageLogRig rig = new();
        await rig.WriteAsync(new SyntheticTrack().Start().Stay(840).Sail(120).Stay(1320).GpsFixes);

        await rig.ProcessAsync();

        Assert.All(await rig.StoredAsync(), segment => Assert.Equal((null, null), (segment.StartCountry, segment.EndCountry)));
    }

    [Fact]
    public void NoApiResponseAndNoPublicTypeCarriesACountry()
    {
        IEnumerable<Type> contracts = typeof(NashaApi.Apis.SegmentsApi).Assembly.GetTypes()
            .Concat(typeof(PublicPassageSet).Assembly.GetTypes().Where(type => type.Name.StartsWith("Public", StringComparison.Ordinal)));

        Assert.DoesNotContain(contracts.SelectMany(type => type.GetProperties()), property => property.Name.Contains("Country", StringComparison.Ordinal));
    }
}
