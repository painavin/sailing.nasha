/*
 * Module Name
 *
 *      LifetimeStatsStoreContract.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-serving.md section 6
 *
 * Abstract
 *
 *      The contract every ILifetimeStatsStore keeps, run against memory, the
 *      Cosmos store over the in-memory document fake, and Sqlite. There is no
 *      live-Cosmos variant: that store is the same code over the same
 *      ILogbookDocuments seam the live logbook contract already exercises. Also
 *      the stored document's shape.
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

public abstract class LifetimeStatsStoreContract
{
    private static readonly DateTimeOffset _since = new(
        2025,
        1,
        1,
        0,
        0,
        0,
        TimeSpan.Zero
    );

    private static CancellationToken None => CancellationToken.None;

    private ILifetimeStatsStore? _store;

    protected ILifetimeStatsStore Store => _store ??= CreateStore();

    internal abstract ILifetimeStatsStore CreateStore();

    internal static LifetimeStats Stats(
        double miles = 12.3,
        DateTimeOffset? computedAt = null
    ) =>
        LifetimeStatsCalculator.Calculate(
            new LifetimeStatsRequest(
                [],
                _since,
                computedAt ?? _since.AddDays(101)
            )
        ) with
        {
            MilesSailedNm = miles,
        };

    [Fact]
    public async Task NothingStoredReadsAsNull()
    {
        Result<LifetimeStats?> read = await Store.GetAsync(Vessels.Nasha, None);

        Assert.True(read.IsSuccess);
        Assert.Null(read.Value);
    }

    [Fact]
    public async Task AStoredRecordReadsBackWithEveryField()
    {
        LifetimeStats stats = Stats() with
        {
            Passages = 3,
            NightsAtAnchor = 4,
            NightsOnMooring = 5,
            NightsInMarina = 6,
            CountriesVisited = 7,
        };

        Assert.True(
            (await Store.UpsertAsync(Vessels.Nasha, stats, None)).IsSuccess
        );
        LifetimeStats read = (await Store.GetAsync(Vessels.Nasha, None)).Value!;

        Assert.Equal(
            (12.3, 3, 4, 5, 6, 7, stats.Since, stats.ComputedAt),
            (
                read.MilesSailedNm,
                read.Passages,
                read.NightsAtAnchor,
                read.NightsOnMooring,
                read.NightsInMarina,
                read.CountriesVisited,
                read.Since,
                read.ComputedAt
            )
        );
    }

    [Fact]
    public async Task ASecondUpsertReplacesTheFirst()
    {
        await Store.UpsertAsync(Vessels.Nasha, Stats(1.0), None);
        await Store.UpsertAsync(
            Vessels.Nasha,
            Stats(2.0, _since.AddDays(200)),
            None
        );

        LifetimeStats read = (await Store.GetAsync(Vessels.Nasha, None)).Value!;

        Assert.Equal(
            (2.0, _since.AddDays(200)),
            (read.MilesSailedNm, read.ComputedAt)
        );
    }

    [Fact]
    public async Task VesselsAreKeptApart()
    {
        await Store.UpsertAsync(Vessels.Nasha, Stats(5.0), None);

        Assert.Null((await Store.GetAsync(Vessels.Sim, None)).Value);
        await Store.UpsertAsync(Vessels.Sim, Stats(9.0), None);
        Assert.Equal(
            5.0,
            (await Store.GetAsync(Vessels.Nasha, None)).Value!.MilesSailedNm
        );
    }

    [Fact]
    public async Task AnUnknownVesselIsNotFoundForBothCalls()
    {
        Assert.Equal(
            ErrorKind.NotFound,
            (await Store.GetAsync("atlantis", None)).Error!.Kind
        );
        Assert.Equal(
            ErrorKind.NotFound,
            (await Store.UpsertAsync("atlantis", Stats(), None)).Error!.Kind
        );
    }

    [Fact]
    public async Task SubMillisecondTicksAreDroppedLikeEveryOtherStoredDate()
    {
        DateTimeOffset withTicks = _since.AddDays(101).AddTicks(1234);

        await Store.UpsertAsync(
            Vessels.Nasha,
            Stats(computedAt: withTicks),
            None
        );

        Assert.Equal(
            _since.AddDays(101),
            (await Store.GetAsync(Vessels.Nasha, None)).Value!.ComputedAt
        );
    }
}

public sealed class InMemoryLifetimeStatsStoreContractFacts
    : LifetimeStatsStoreContract
{
    internal override ILifetimeStatsStore CreateStore() =>
        new InMemoryLifetimeStatsStore();
}

public sealed class CosmosLifetimeStatsStoreContractFacts
    : LifetimeStatsStoreContract
{
    internal override ILifetimeStatsStore CreateStore() =>
        new CosmosLifetimeStatsStore(new FakeLogbookDocuments());
}

public sealed class SqliteLifetimeStatsStoreContractFacts
    : LifetimeStatsStoreContract,
        IDisposable
{
    private readonly TempSqliteFile _file = new();

    internal override ILifetimeStatsStore CreateStore() =>
        new CosmosLifetimeStatsStore(
            new SqliteLogbookDocuments(_file.NewDatabase(), TimeProvider.System)
        );

    public void Dispose() => _file.Dispose();
}

public sealed class LifetimeStatsDocumentFacts
{
    private static CancellationToken None => CancellationToken.None;

    [Fact]
    public async Task TheDocumentIsOneRecordInTheVesselPartitionWithEpochMillisecondDates()
    {
        FakeLogbookDocuments documents = new();
        await new CosmosLifetimeStatsStore(documents).UpsertAsync(
            Vessels.Nasha,
            LifetimeStatsStoreContract.Stats(),
            None
        );

        JsonObject body = (
            await documents.ReadAsync(
                Vessels.Nasha,
                "lifetime-stats:nasha",
                None
            )
        )!.Body;

        Assert.Equal(
            ("lifetime-stats", Vessels.Nasha),
            ((string?)body["type"], (string?)body["vesselId"])
        );
        Assert.Equal(
            new DateTimeOffset(
                2025,
                1,
                1,
                0,
                0,
                0,
                TimeSpan.Zero
            ).ToUnixTimeMilliseconds(),
            (long)body["since"]!
        );
        Assert.False(body.ContainsKey("sources"));
        Assert.False(body.ContainsKey("detectorVersion"));
        Assert.Equal(1, documents.Count);
    }

    [Fact]
    public async Task ADateStoredAsIsoTextIsRefusedNamingTheDocument()
    {
        FakeLogbookDocuments documents = new();
        await new CosmosLifetimeStatsStore(documents).UpsertAsync(
            Vessels.Nasha,
            LifetimeStatsStoreContract.Stats(),
            None
        );
        StoredDocument stored = (
            await documents.ReadAsync(
                Vessels.Nasha,
                "lifetime-stats:nasha",
                None
            )
        )!;
        JsonObject text = (JsonObject)stored.Body.DeepClone();
        text["computedAt"] = "2025-01-01T00:00:00.0000000Z";
        await documents.ReplaceAsync(Vessels.Nasha, text, stored.ETag, None);

        InvalidDataException refused =
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                new CosmosLifetimeStatsStore(documents).GetAsync(
                    Vessels.Nasha,
                    None
                )
            );

        Assert.Contains(
            "lifetime-stats:nasha",
            refused.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ALostRaceIsRetriedAndTheLastWriterWins()
    {
        RacingDocuments racing = new(new FakeLogbookDocuments());
        CosmosLifetimeStatsStore store = new(racing);
        await store.UpsertAsync(
            Vessels.Nasha,
            LifetimeStatsStoreContract.Stats(1.0),
            None
        );

        // Another writer replaces the document between our read and our
        // replace, so the ETag we hold is stale.
        racing.BumpBeforeNextReplace = true;
        Result saved = await store.UpsertAsync(
            Vessels.Nasha,
            LifetimeStatsStoreContract.Stats(2.0),
            None
        );

        Assert.True(saved.IsSuccess);
        Assert.Equal(
            2.0,
            (await store.GetAsync(Vessels.Nasha, None)).Value!.MilesSailedNm
        );
        Assert.Equal(2, racing.Replaces);
    }

    private sealed class RacingDocuments(ILogbookDocuments inner)
        : ILogbookDocuments
    {
        public bool BumpBeforeNextReplace { get; set; }

        public int Replaces { get; private set; }

        public Task<StoredDocument?> ReadAsync(
            string vesselId,
            string id,
            CancellationToken cancellationToken
        ) => inner.ReadAsync(vesselId, id, cancellationToken);

        public Task<DocumentWrite> CreateAsync(
            string vesselId,
            JsonObject document,
            CancellationToken cancellationToken
        ) => inner.CreateAsync(vesselId, document, cancellationToken);

        public async Task<DocumentWrite> ReplaceAsync(
            string vesselId,
            JsonObject document,
            string ifMatch,
            CancellationToken cancellationToken
        )
        {
            Replaces++;
            if (BumpBeforeNextReplace)
            {
                BumpBeforeNextReplace = false;
                await inner.ReplaceAsync(
                    vesselId,
                    (JsonObject)document.DeepClone(),
                    ifMatch,
                    cancellationToken
                );
            }

            return await inner.ReplaceAsync(
                vesselId,
                document,
                ifMatch,
                cancellationToken
            );
        }

        public Task<DocumentWrite> DeleteAsync(
            string vesselId,
            string id,
            string? ifMatch,
            CancellationToken cancellationToken
        ) => inner.DeleteAsync(vesselId, id, ifMatch, cancellationToken);

        public Task<BatchWrite> ReplaceAndCreateAsync(
            string vesselId,
            JsonObject replacement,
            string ifMatch,
            IReadOnlyList<JsonObject> creations,
            CancellationToken cancellationToken
        ) =>
            inner.ReplaceAndCreateAsync(
                vesselId,
                replacement,
                ifMatch,
                creations,
                cancellationToken
            );

        public Task<DocumentWrite> DeleteBatchAsync(
            string vesselId,
            IReadOnlyList<string> ids,
            CancellationToken cancellationToken
        ) => inner.DeleteBatchAsync(vesselId, ids, cancellationToken);

        public Task<IReadOnlyList<StoredDocument>> QueryAsync(
            string vesselId,
            LogbookQuery query,
            CancellationToken cancellationToken
        ) => inner.QueryAsync(vesselId, query, cancellationToken);

        public Task<int> CountAsync(
            string vesselId,
            LogbookQuery query,
            CancellationToken cancellationToken
        ) => inner.CountAsync(vesselId, query, cancellationToken);
    }

    [Fact]
    public void TheVerifyCommandKnowsTheDocumentType()
    {
        JsonObject document = new()
        {
            ["id"] = "lifetime-stats:nasha",
            ["type"] = LifetimeStats.DocumentType,
            ["vesselId"] = Vessels.Nasha,
        };

        VerifyReport report = VerifyRules.Verify(Vessels.Nasha, [document]);

        Assert.Equal(
            0,
            report.Checks.Single(check => check.Number == 2).Problems
        );
    }
}
