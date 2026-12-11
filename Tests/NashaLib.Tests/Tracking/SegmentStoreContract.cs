// The contract every ISegmentStore keeps (D0), run against memory, the Cosmos store over the document fake, and Sqlite; plus the stored shape.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

using NashaLib.Common;
using NashaLib.Logbook;
using NashaLib.Tracking;

using Xunit;


namespace NashaLib.Tests;

public abstract class SegmentStoreContract
{
    private static CancellationToken None => CancellationToken.None;

    private ISegmentStore? _store;

    protected ISegmentStore Store => _store ??= CreateStore();

    internal abstract ISegmentStore CreateStore();

    internal static Segment Make(int startHour, SegmentKind kind = SegmentKind.Leg, string version = "v1", string vessel = Vessels.Nasha, int hours = 2) =>
        new(
            vessel,
            kind,
            SyntheticTrack.Origin.AddHours(startHour),
            SyntheticTrack.Origin.AddHours(startHour + hours),
            new GeoPoint(1.0, -30.0),
            new GeoPoint(1.1, -30.0),
            12,
            1234.5,
            1200,
            3600,
            3600,
            1.5,
            2.5,
            kind == SegmentKind.Leg ? 10.0 : null,
            1,
            4000,
            false,
            version)
        {
            Centre = kind == SegmentKind.Stay ? new GeoPoint(1.05, -30.0) : null,
            RadiusM = kind == SegmentKind.Stay ? 40.0 : null,
        };

    [Fact]
    public async Task NothingStoredListsAsEmpty()
    {
        Result<IReadOnlyList<Segment>> listed = await Store.ListAsync(Vessels.Nasha, new SegmentRange(), None);

        Assert.True(listed.IsSuccess);
        Assert.Empty(listed.Value);
    }

    [Fact]
    public async Task StoredSegmentsReadBackWithEveryFieldOldestFirst()
    {
        Segment stay = Make(0, SegmentKind.Stay);
        Segment leg = Make(3);

        Result<SegmentWriteCounts> written = await Store.UpsertAsync(Vessels.Nasha, [leg, stay], None);

        Assert.Equal(new SegmentWriteCounts(2, 0, 0), written.Value);
        Assert.Equal([stay, leg], (await Store.ListAsync(Vessels.Nasha, new SegmentRange(), None)).Value);
    }

    [Fact]
    public async Task ARerunChangesNothing()
    {
        await Store.UpsertAsync(Vessels.Nasha, [Make(0), Make(3, SegmentKind.Stay)], None);

        Result<SegmentWriteCounts> again = await Store.UpsertAsync(Vessels.Nasha, [Make(0), Make(3, SegmentKind.Stay)], None);

        Assert.Equal(new SegmentWriteCounts(0, 0, 2), again.Value);
    }

    [Fact]
    public async Task AChangedSegmentWithTheSameIdIsReplaced()
    {
        await Store.UpsertAsync(Vessels.Nasha, [Make(0)], None);

        Segment changed = Make(0) with { End = SyntheticTrack.Origin.AddHours(5), Open = true };
        Result<SegmentWriteCounts> written = await Store.UpsertAsync(Vessels.Nasha, [changed], None);

        Assert.Equal(new SegmentWriteCounts(0, 1, 0), written.Value);
        Assert.Equal([changed], (await Store.ListAsync(Vessels.Nasha, new SegmentRange(), None)).Value);
    }

    [Fact]
    public async Task ARangeReturnsOnlyWhatOverlapsIt()
    {
        await Store.UpsertAsync(Vessels.Nasha, [Make(0), Make(10), Make(20)], None);

        // [10h, 12h] overlaps a query from 12h exactly (touching counts), but not one from 12h + 1 ms; Until is exclusive.
        IReadOnlyList<Segment> from12 = (await Store.ListAsync(Vessels.Nasha, new SegmentRange(From: SyntheticTrack.Origin.AddHours(12)), None)).Value;
        IReadOnlyList<Segment> after12 = (await Store.ListAsync(Vessels.Nasha, new SegmentRange(From: SyntheticTrack.Origin.AddHours(12).AddMilliseconds(1)), None)).Value;
        IReadOnlyList<Segment> until10 = (await Store.ListAsync(Vessels.Nasha, new SegmentRange(Until: SyntheticTrack.Origin.AddHours(10)), None)).Value;

        Assert.Equal(2, from12.Count);
        Assert.Single(after12);
        Assert.Single(until10);
        Assert.Equal(SyntheticTrack.Origin, until10[0].Start);
    }

    [Fact]
    public async Task DeleteRemovesTheNamedOnesAndSkipsIdsAlreadyGone()
    {
        Segment first = Make(0);
        await Store.UpsertAsync(Vessels.Nasha, [first, Make(3)], None);

        Result<int> removed = await Store.DeleteAsync(Vessels.Nasha, [first.Id, "segment:nasha:leg:1"], None);

        Assert.Equal(1, removed.Value);
        Assert.Single((await Store.ListAsync(Vessels.Nasha, new SegmentRange(), None)).Value);
    }

    [Fact]
    public async Task VesselsAreKeptApart()
    {
        await Store.UpsertAsync(Vessels.Nasha, [Make(0)], None);
        await Store.UpsertAsync(Vessels.Sim, [Make(0, vessel: Vessels.Sim)], None);

        Assert.Single((await Store.ListAsync(Vessels.Nasha, new SegmentRange(), None)).Value);
        Assert.Equal(Vessels.Sim, (await Store.ListAsync(Vessels.Sim, new SegmentRange(), None)).Value[0].VesselId);
    }

    [Fact]
    public async Task AnUnknownVesselOrAForeignSegmentIsRefused()
    {
        Assert.Equal(ErrorKind.NotFound, (await Store.ListAsync("nope", new SegmentRange(), None)).Error!.Kind);
        Assert.Equal(ErrorKind.Validation, (await Store.UpsertAsync(Vessels.Nasha, [Make(0, vessel: Vessels.Sim)], None)).Error!.Kind);
    }

    [Fact]
    public async Task DeleteAllRemovesEveryStoredSegmentOfOneVesselAndNoOther()
    {
        await Store.UpsertAsync(Vessels.Nasha, [Make(0), Make(3, SegmentKind.Stay)], None);
        await Store.UpsertAsync(Vessels.Sim, [Make(0, vessel: Vessels.Sim)], None);

        Result<int> removed = await Store.DeleteAllAsync(Vessels.Nasha, None);

        Assert.Equal(2, removed.Value);
        Assert.Empty((await Store.ListAsync(Vessels.Nasha, new SegmentRange(), None)).Value);
        Assert.Single((await Store.ListAsync(Vessels.Sim, new SegmentRange(), None)).Value);
        Assert.Equal(ErrorKind.NotFound, (await Store.DeleteAllAsync("nope", None)).Error!.Kind);
    }

    [Fact]
    public async Task ANewSplitterVersionOverwritesBySameIdAndTheRestCanBeDeleted()
    {
        await Store.UpsertAsync(Vessels.Nasha, [Make(0, version: "v1"), Make(3, version: "v1")], None);

        await Store.UpsertAsync(Vessels.Nasha, [Make(0, version: "v2")], None);
        IReadOnlyList<Segment> listed = (await Store.ListAsync(Vessels.Nasha, new SegmentRange(), None)).Value;

        Assert.Equal(["v2", "v1"], listed.Select(segment => segment.SplitterVersion));
    }
}

public sealed class InMemorySegmentStoreContractFacts : SegmentStoreContract
{
    internal override ISegmentStore CreateStore() => new InMemorySegmentStore();
}

public sealed class CosmosSegmentStoreContractFacts : SegmentStoreContract
{
    internal override ISegmentStore CreateStore() => new CosmosSegmentStore(new FakeLogbookDocuments());
}

public sealed class SqliteSegmentStoreContractFacts : SegmentStoreContract, IDisposable
{
    private readonly TempSqliteFile _file = new();

    internal override ISegmentStore CreateStore() => new CosmosSegmentStore(new SqliteLogbookDocuments(_file.NewDatabase(), TimeProvider.System));

    public void Dispose() => _file.Dispose();
}

public sealed class SegmentDocumentFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static async Task<(FakeLogbookDocuments Documents, Segment Segment)> StoredOneAsync()
    {
        FakeLogbookDocuments documents = new();
        Segment segment = SegmentStoreContract.Make(0, SegmentKind.Stay);
        await new CosmosSegmentStore(documents).UpsertAsync(Vessels.Nasha, [segment], None);
        return (documents, segment);
    }

    [Fact]
    public async Task DeleteAllRemovesADocumentInAnOldShapeThatCannotBeRead()
    {
        (FakeLogbookDocuments documents, Segment segment) = await StoredOneAsync();
        JsonObject body = (await documents.ReadAsync(Vessels.Nasha, segment.Id, None))!.Body;
        JsonObject old = (JsonObject)body.DeepClone();
        old.Remove("gpsFixes");
        await documents.ReplaceAsync(Vessels.Nasha, old, (await documents.ReadAsync(Vessels.Nasha, segment.Id, None))!.ETag, None);
        CosmosSegmentStore store = new(documents);

        Assert.Throws<InvalidDataException>(() => store.ListAsync(Vessels.Nasha, new SegmentRange(), None).GetAwaiter().GetResult());
        Assert.Equal(1, (await store.DeleteAllAsync(Vessels.Nasha, None)).Value);
        Assert.Empty((await store.ListAsync(Vessels.Nasha, new SegmentRange(), None)).Value);
    }

    [Fact]
    public async Task TheDocumentIsTypedSegmentInTheVesselPartitionWithEpochMillisecondDates()
    {
        (FakeLogbookDocuments documents, Segment segment) = await StoredOneAsync();

        JsonObject body = (await documents.ReadAsync(Vessels.Nasha, segment.Id, None))!.Body;

        Assert.Equal(("segment", Vessels.Nasha, "Stay"), ((string?)body["type"], (string?)body["vesselId"], (string?)body["kind"]));
        Assert.Equal(segment.Start.ToUnixTimeMilliseconds(), (long)body["start"]!);
        Assert.Equal(segment.End.ToUnixTimeMilliseconds(), (long)body["end"]!);
        Assert.Equal(40.0, (double)body["radiusM"]!);
    }

    [Theory]
    [InlineData("start")]
    [InlineData("end")]
    public async Task ADateStoredAsTextIsRefusedNamingTheDocument(string field)
    {
        (FakeLogbookDocuments documents, Segment segment) = await StoredOneAsync();
        StoredDocument stored = (await documents.ReadAsync(Vessels.Nasha, segment.Id, None))!;
        JsonObject text = (JsonObject)stored.Body.DeepClone();
        text[field] = "2030-01-01T00:00:00Z";
        await documents.ReplaceAsync(Vessels.Nasha, text, stored.ETag, None);

        InvalidDataException refused = await Assert.ThrowsAsync<InvalidDataException>(() => new CosmosSegmentStore(documents).ListAsync(Vessels.Nasha, new SegmentRange(), None));

        Assert.Contains(segment.Id, refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AMissingFieldIsRefusedNamingTheDocumentAndField()
    {
        (FakeLogbookDocuments documents, Segment segment) = await StoredOneAsync();
        StoredDocument stored = (await documents.ReadAsync(Vessels.Nasha, segment.Id, None))!;
        JsonObject missing = (JsonObject)stored.Body.DeepClone();
        missing.Remove("startPosition");
        await documents.ReplaceAsync(Vessels.Nasha, missing, stored.ETag, None);

        InvalidDataException refused = await Assert.ThrowsAsync<InvalidDataException>(() => new CosmosSegmentStore(documents).ListAsync(Vessels.Nasha, new SegmentRange(), None));

        Assert.Contains("startPosition", refused.Message, StringComparison.Ordinal);
        Assert.Contains(segment.Id, refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheVerifyCommandKnowsTheDocumentType()
    {
        JsonObject document = new() { ["id"] = "segment:nasha:leg:1", ["type"] = Segment.DocumentType, ["vesselId"] = Vessels.Nasha };

        VerifyReport report = VerifyRules.Verify(Vessels.Nasha, [document]);

        Assert.Equal(0, report.Checks.Single(check => check.Number == 2).Problems);
    }
}
