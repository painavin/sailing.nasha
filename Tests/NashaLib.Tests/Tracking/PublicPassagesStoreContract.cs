/*
 * Module Name
 *
 *      PublicPassagesStoreContract.cs
 *
 * Abstract
 *
 *      The contract every IPublicPassagesStore keeps (S3, S9), run against memory, the Cosmos store over the in-memory
 *      document fake, and Sqlite; plus the stored document's shape (epoch-millisecond dates, one document per vessel) and
 *      the size the point cap allows. Made-up open-ocean positions only.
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
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Logbook;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public abstract class PublicPassagesStoreContract
{
    private static readonly DateTimeOffset _since = new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static CancellationToken None => CancellationToken.None;

    private IPublicPassagesStore? _store;

    protected IPublicPassagesStore Store => _store ??= CreateStore();

    internal abstract IPublicPassagesStore CreateStore();

    internal static PublicPassagesRecord Record(int passages = 2, DateTimeOffset? computedAt = null) =>
        new(
            [.. Enumerable.Range(0, passages).Select(passageIdx => new PublicPassage(
                _since.AddDays(passageIdx),
                _since.AddDays(passageIdx).AddHours(2),
                7400,
                [
                    new PublicPoint(_since.AddDays(passageIdx), 1.0, -30.0),
                    new PublicPoint(_since.AddDays(passageIdx).AddHours(2), 1.1, -30.0),
                ]))],
            _since,
            _since.AddDays(100),
            computedAt ?? _since.AddDays(101));

    [Fact]
    public async Task NothingStoredReadsAsNull()
    {
        Result<PublicPassagesRecord?> read = await Store.GetAsync(Vessels.Nasha, None);

        Assert.True(read.IsSuccess);
        Assert.Null(read.Value);
    }

    [Fact]
    public async Task AStoredRecordReadsBackWithEveryField()
    {
        PublicPassagesRecord record = Record();

        Assert.True((await Store.UpsertAsync(Vessels.Nasha, record, None)).IsSuccess);
        PublicPassagesRecord read = (await Store.GetAsync(Vessels.Nasha, None)).Value!;

        Assert.Equal((record.Since, record.ComputedThrough, record.ComputedAt), (read.Since, read.ComputedThrough, read.ComputedAt));
        Assert.True(record.SameResultAs(read));
        Assert.Equal(record.Passages[1].Points[1], read.Passages[1].Points[1]);
    }

    [Fact]
    public async Task ASecondUpsertReplacesTheFirst()
    {
        await Store.UpsertAsync(Vessels.Nasha, Record(1), None);
        await Store.UpsertAsync(Vessels.Nasha, Record(3, _since.AddDays(200)), None);

        PublicPassagesRecord read = (await Store.GetAsync(Vessels.Nasha, None)).Value!;

        Assert.Equal((3, _since.AddDays(200)), (read.Passages.Count, read.ComputedAt));
    }

    [Fact]
    public async Task AnEmptyRecordIsStoredAndReadBackEmpty()
    {
        await Store.UpsertAsync(Vessels.Nasha, Record(0), None);

        Assert.Empty((await Store.GetAsync(Vessels.Nasha, None)).Value!.Passages);
    }

    [Fact]
    public async Task VesselsAreKeptApart()
    {
        await Store.UpsertAsync(Vessels.Nasha, Record(1), None);

        Assert.Null((await Store.GetAsync(Vessels.Sim, None)).Value);
        await Store.UpsertAsync(Vessels.Sim, Record(4), None);
        Assert.Single((await Store.GetAsync(Vessels.Nasha, None)).Value!.Passages);
    }

    [Fact]
    public async Task AnUnknownVesselIsNotFoundForBothCalls()
    {
        Assert.Equal(ErrorKind.NotFound, (await Store.GetAsync("atlantis", None)).Error!.Kind);
        Assert.Equal(ErrorKind.NotFound, (await Store.UpsertAsync("atlantis", Record(), None)).Error!.Kind);
    }

    [Fact]
    public async Task SubMillisecondTicksAreDroppedLikeEveryOtherStoredDate()
    {
        PublicPassagesRecord record = Record(1);
        record = record with { Passages = [record.Passages[0] with { Points = [record.Passages[0].Points[0] with { Time = _since.AddTicks(1234) }, record.Passages[0].Points[1]] }] };

        await Store.UpsertAsync(Vessels.Nasha, record, None);

        Assert.Equal(_since, (await Store.GetAsync(Vessels.Nasha, None)).Value!.Passages[0].Points[0].Time);
    }
}

public sealed class InMemoryPublicPassagesStoreContractFacts : PublicPassagesStoreContract
{
    internal override IPublicPassagesStore CreateStore() => new InMemoryPublicPassagesStore();
}

public sealed class CosmosPublicPassagesStoreContractFacts : PublicPassagesStoreContract
{
    internal override IPublicPassagesStore CreateStore() => new CosmosPublicPassagesStore(new FakeLogbookDocuments());
}

public sealed class SqlitePublicPassagesStoreContractFacts : PublicPassagesStoreContract, IDisposable
{
    private readonly TempSqliteFile _file = new();

    internal override IPublicPassagesStore CreateStore() => new CosmosPublicPassagesStore(new SqliteLogbookDocuments(_file.NewDatabase(), TimeProvider.System));

    public void Dispose() => _file.Dispose();
}

public sealed class PublicPassagesDocumentFacts
{
    private static CancellationToken None => CancellationToken.None;

    [Fact]
    public async Task TheDocumentIsOneRecordInTheVesselPartitionWithEpochMillisecondDates()
    {
        FakeLogbookDocuments documents = new();
        await new CosmosPublicPassagesStore(documents).UpsertAsync(Vessels.Nasha, PublicPassagesStoreContract.Record(), None);

        JsonObject body = (await documents.ReadAsync(Vessels.Nasha, "public-passages:nasha", None))!.Body;

        Assert.Equal(("public-passages", Vessels.Nasha), ((string?)body["type"], (string?)body["vesselId"]));
        Assert.Equal(new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds(), (long)body["since"]!);
        Assert.Equal(new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds(), (long)body["passages"]![0]!["points"]![0]!["time"]!);
        Assert.Equal(1, documents.Count);
    }

    [Fact]
    public async Task AFullRecordStaysWellUnderTheDocumentSizeLimit()
    {
        List<PublicPoint> points = Enumerable.Range(0, PublicPassagesBuilder.MaxPointsPerPassage)
            .Select(pointIdx => new PublicPoint(new DateTimeOffset(2025, 6, 1, 0, 0, 0, TimeSpan.Zero).AddMinutes(pointIdx), 12.123456789012345 + pointIdx * 0.001, -123.123456789012345))
            .ToList();
        PublicPassage passage = new(points[0].Time, points[^1].Time, 123456, points);
        PublicPassagesRecord record = new([.. Enumerable.Repeat(passage, PublicPassagesBuilder.MaxPassages)], new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero), points[^1].Time, points[^1].Time);
        FakeLogbookDocuments documents = new();

        await new CosmosPublicPassagesStore(documents).UpsertAsync(Vessels.Nasha, record, None);

        int size = (await documents.ReadAsync(Vessels.Nasha, "public-passages:nasha", None))!.Body.ToJsonString().Length;
        // Cosmos allows 2 MB a document; the cap keeps the worst case under 1 MB.
        Assert.InRange(size, 1, 1_000_000);
    }

    [Fact]
    public async Task ARecordStoredWithTheRetiredDroppedOldestPropertyStillReadsBack()
    {
        FakeLogbookDocuments documents = new();
        CosmosPublicPassagesStore store = new(documents);
        await store.UpsertAsync(Vessels.Nasha, PublicPassagesStoreContract.Record(), None);
        StoredDocument stored = (await documents.ReadAsync(Vessels.Nasha, "public-passages:nasha", None))!;
        JsonObject oldShape = (JsonObject)stored.Body.DeepClone();
        oldShape["droppedOldestDistanceM"] = 12345.6;
        await documents.ReplaceAsync(Vessels.Nasha, oldShape, stored.ETag, None);

        Result<PublicPassagesRecord?> read = await store.GetAsync(Vessels.Nasha, None);

        Assert.True(read.IsSuccess);
        Assert.NotNull(read.Value);
        Assert.Equal(PublicPassagesStoreContract.Record().Passages.Count, read.Value.Passages.Count);
    }

    [Fact]
    public async Task ADateStoredAsIsoTextIsRefusedNamingTheDocument()
    {
        FakeLogbookDocuments documents = new();
        await new CosmosPublicPassagesStore(documents).UpsertAsync(Vessels.Nasha, PublicPassagesStoreContract.Record(), None);
        StoredDocument stored = (await documents.ReadAsync(Vessels.Nasha, "public-passages:nasha", None))!;
        JsonObject text = (JsonObject)stored.Body.DeepClone();
        text["computedAt"] = "2025-01-01T00:00:00.0000000Z";
        await documents.ReplaceAsync(Vessels.Nasha, text, stored.ETag, None);

        InvalidDataException refused = await Assert.ThrowsAsync<InvalidDataException>(() => new CosmosPublicPassagesStore(documents).GetAsync(Vessels.Nasha, None));

        Assert.Contains("public-passages:nasha", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheVerifyCommandKnowsTheDocumentType()
    {
        JsonObject document = new() { ["id"] = "public-passages:nasha", ["type"] = PublicPassagesRecord.DocumentType, ["vesselId"] = Vessels.Nasha };

        VerifyReport report = VerifyRules.Verify(Vessels.Nasha, [document]);

        Assert.Equal(0, report.Checks.Single(check => check.Number == 2).Problems);
    }
}
