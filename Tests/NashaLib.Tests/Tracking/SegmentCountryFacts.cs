/*
 * Module Name
 *
 *      SegmentCountryFacts.cs
 *
 * Reference
 *
 *      docs/architecture/mapping/basemap-and-places.md#kinds
 *
 * Abstract
 *
 *      The country of a Stay (narrowing #131): stored on Stays only, tolerant
 *      to read, kept by an ordinary run, set only by the processor and never
 *      public. A Leg has none. Positions are made up.
 *
 * Author
 *
 *      Navin Pai
 *
 */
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
    internal async Task AStaysCountryRoundTripsThroughEveryStoreAndALegIsRefusedOne(
        ISegmentStore store
    )
    {
        Segment stay = SegmentStoreContract.Make(0, SegmentKind.Stay) with
        {
            Country = "US",
        };
        Segment leg = SegmentStoreContract.Make(5);

        await store.UpsertAsync(Vessels.Nasha, [stay, leg], None);
        Result<SegmentWriteCounts> withCountry = await store.UpsertAsync(
            Vessels.Nasha,
            [leg with { Country = "CA" }],
            None
        );

        IReadOnlyList<Segment> stored = (
            await store.ListAsync(Vessels.Nasha, new SegmentRange(), None)
        ).Value;
        Assert.Equal(
            new string?[] { "US", null },
            stored.Select(segment => segment.Country)
        );
        Assert.Equal(ErrorKind.Validation, withCountry.Error!.Kind);
    }

    [Theory]
    [MemberData(nameof(Stores))]
    internal async Task AnOrdinaryUpsertKeepsAStoredStayCountryAndAFreshSegmentHasNone(
        ISegmentStore store
    )
    {
        Segment stay = SegmentStoreContract.Make(0, SegmentKind.Stay);
        await store.UpsertAsync(
            Vessels.Nasha,
            [stay with { Country = "US" }],
            None
        );

        await store.UpsertAsync(
            Vessels.Nasha,
            [stay with { Open = true, Country = "CA" }],
            None
        );

        Segment after = Assert.Single(
            (
                await store.ListAsync(Vessels.Nasha, new SegmentRange(), None)
            ).Value
        );
        Assert.Equal((true, "US"), (after.Open, after.Country));
        Assert.Null(SegmentStoreContract.Make(0, SegmentKind.Stay).Country);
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
        JsonObject document = SegmentDocument.ToDocument(
            SegmentStoreContract.Make(0, SegmentKind.Stay) with
            {
                Country = "US",
            }
        );
        document["country"] = code;

        Segment read = SegmentDocument.FromDocument(Vessels.Nasha, document);

        Assert.Null(read.Country);
        Assert.Null(
            SegmentChecks
                .ToStoredPrecision(
                    SegmentStoreContract.Make(0, SegmentKind.Stay) with
                    {
                        Country = code,
                    }
                )
                .Country
        );
    }

    [Fact]
    public void ADocumentWithNoCountryReadsNullAndAValidOneIsKept()
    {
        JsonObject document = SegmentDocument.ToDocument(
            SegmentStoreContract.Make(0, SegmentKind.Stay)
        );
        document.Remove("country");

        Segment none = SegmentDocument.FromDocument(Vessels.Nasha, document);
        document["country"] = "NZ";
        Segment some = SegmentDocument.FromDocument(Vessels.Nasha, document);

        Assert.Null(none.Country);
        Assert.Equal("NZ", some.Country);
    }

    [Fact]
    public async Task AnOrdinaryFullAndIncrementalRunKeepTheStoredStayCountryAndOnlyAReprocessClearsIt()
    {
        List<GpsFix> all = new SyntheticTrack()
            .Start()
            .Stay(840)
            .Sail(120)
            .Stay(1320)
            .GpsFixes;
        PassageLogRig rig = new();
        await rig.WriteAsync(all.Take(all.Count - 10));
        await rig.ProcessAsync();
        foreach (
            Segment stay in (await rig.StoredAsync()).Where(segment =>
                segment.Kind == SegmentKind.Stay
            )
        )
        {
            await rig.Inner.UpsertAsync(
                Vessels.Nasha,
                [stay with { Country = "US" }],
                None
            );
        }

        await rig.WriteAsync(all.Skip(all.Count - 10));
        await rig.ProcessAsync();
        await rig.ProcessAsync();

        Assert.All(
            (await rig.StoredAsync()).Where(segment =>
                segment.Kind == SegmentKind.Stay
            ),
            stay => Assert.Equal("US", stay.Country)
        );

        await rig.ReprocessAsync();

        Assert.All(await rig.StoredAsync(), segment =>
            Assert.Null(segment.Country)
        );
    }

    [Fact]
    public async Task ASplitterRunSetsNoCountry()
    {
        PassageLogRig rig = new();
        await rig.WriteAsync(
            new SyntheticTrack().Start().Stay(840).Sail(120).Stay(1320).GpsFixes
        );

        await rig.ProcessAsync();

        Assert.All(await rig.StoredAsync(), segment =>
            Assert.Null(segment.Country)
        );
    }

    [Fact]
    public void NoSegmentHasAStartOrEndCountryOrPlaceAndOnlyAStayCarriesACountryOrPlace()
    {
        string[] names =
        [
            .. typeof(Segment)
                .GetProperties()
                .Select(property => property.Name),
        ];

        Assert.DoesNotContain(names, name =>
            name is "StartCountry" or "EndCountry" or "StartPlace" or "EndPlace"
        );
        Assert.Contains("Country", names);
        Assert.Contains("Place", names);
        Assert.Contains("PlaceSource", names);
        Assert.DoesNotContain(
            typeof(SegmentBuiltEvent).GetProperties(),
            property =>
                property.Name.Contains("Country", StringComparison.Ordinal)
        );
    }

    [Fact]
    public void NoApiResponseAndNoPublicTypeCarriesACountry()
    {
        // The Owner's visit numbers carry the visitor's country,
        // not the boat's.
        IEnumerable<Type> contracts = typeof(NashaApi.Apis.SegmentsApi)
            .Assembly.GetTypes()
            .Where(type =>
                !type.Name.StartsWith("Visit", StringComparison.Ordinal)
            )
            .Concat(
                typeof(PublicPassageSet)
                    .Assembly.GetTypes()
                    .Where(type =>
                        type.Name.StartsWith("Public", StringComparison.Ordinal)
                    )
            );

        Assert.DoesNotContain(
            contracts.SelectMany(type => type.GetProperties()),
            property =>
                property.Name.Contains("Country", StringComparison.Ordinal)
        );
    }
}
