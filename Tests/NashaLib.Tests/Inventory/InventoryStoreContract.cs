/*
 * Module Name
 *
 *      InventoryStoreContract.cs
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 6
 *      docs/architecture/inventory/inventory.md section 11
 *
 * Abstract
 *
 *      What IInventoryStore promises, run against the in-memory store and the
 *      Cosmos store over the fake seam and over SQLite so they cannot drift.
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
using NashaLib.Inventory;
using NashaLib.Logbook;
using Xunit;

namespace NashaLib.Tests;

public abstract class InventoryStoreContract : IDisposable
{
    private const string Vessel = "nasha";

    private static readonly CancellationToken _none = CancellationToken.None;

    protected static readonly DateTimeOffset _at = new(
        2026,
        12,
        28,
        15,
        10,
        0,
        TimeSpan.Zero
    );

    private IInventoryStore? _store;

    internal abstract IInventoryStore Create();

    public virtual void Dispose() { }

    private IInventoryStore Store => _store ??= Create();

    internal static Spare Make(
        string id,
        string name = "Impeller",
        string vessel = Vessel,
        int onHand = 1
    ) =>
        new(
            id,
            vessel,
            name,
            "Engines",
            onHand,
            2,
            new AuditStamp("navin", _at, "navin", _at)
        )
        {
            Location = "Port engine bay",
            Critical = true,
            LastUsedAt = _at,
            Changes = [new SpareChange(_at, "navin", -1)],
        };

    [Fact]
    public async Task CreatedSpareIsListedWithEveryField()
    {
        Spare spare = Make("s-1");
        Assert.True((await Store.CreateAsync(spare, _none)).IsSuccess);

        IReadOnlyList<Spare> listed = await Store.ListAsync(Vessel, _none);

        Spare read = Assert.Single(listed);
        Assert.Equal(spare.Id, read.Id);
        Assert.Equal(spare.Location, read.Location);
        Assert.Equal(spare.Stamp, read.Stamp);
        Assert.Equal(spare.LastUsedAt, read.LastUsedAt);
        Assert.Equal(spare.Changes, read.Changes);
        Assert.True(read.Critical);
        Assert.False(read.ToBuy);
    }

    [Fact]
    public async Task ListIsByNameThenIdAndPerVessel()
    {
        await Store.CreateAsync(Make("s-2", "fuel filter"), _none);
        await Store.CreateAsync(Make("s-3", "Anode"), _none);
        await Store.CreateAsync(Make("s-1", "Anode"), _none);
        await Store.CreateAsync(Make("s-9", "Other", "other"), _none);

        IReadOnlyList<Spare> listed = await Store.ListAsync(Vessel, _none);

        Assert.Equal(["s-1", "s-3", "s-2"], listed.Select(s => s.Id));
    }

    [Fact]
    public async Task CreateRefusesATakenIdAndTheFiveHundredthPlusOne()
    {
        await Store.CreateAsync(Make("s-1"), _none);
        Result<Spare> again = await Store.CreateAsync(Make("s-1"), _none);
        Assert.Equal(
            InventoryStoreErrors.AlreadyExists("s-1").Message,
            again.Error!.Message
        );

        for (int spareIdx = 2; spareIdx <= SpareLimits.MaxSpares; spareIdx++)
        {
            Assert.True(
                (
                    await Store.CreateAsync(Make($"s-{spareIdx}"), _none)
                ).IsSuccess
            );
        }

        Result<Spare> over = await Store.CreateAsync(Make("s-over"), _none);
        Assert.Equal(
            InventoryStoreErrors.TooMany().Message,
            over.Error!.Message
        );
    }

    [Fact]
    public async Task UpdateAppliesTheChangeAndPersistsIt()
    {
        await Store.CreateAsync(Make("s-1", onHand: 3), _none);

        Result<Spare> updated = await Store.UpdateAsync(
            Vessel,
            "s-1",
            spare => spare with { OnHand = spare.OnHand - 1 },
            _none
        );

        Assert.Equal(2, updated.Value.OnHand);
        Assert.Equal(
            2,
            Assert.Single(await Store.ListAsync(Vessel, _none)).OnHand
        );
    }

    [Fact]
    public async Task UpdateReturnsTheChangesFailureAndWritesNothing()
    {
        await Store.CreateAsync(Make("s-1", onHand: 1), _none);
        Error refusal = Error.Validation("delta", "Only 1 on hand");

        Result<Spare> refused = await Store.UpdateAsync(
            Vessel,
            "s-1",
            _ => refusal,
            _none
        );

        Assert.Same(refusal, refused.Error);
        Assert.Equal(
            1,
            Assert.Single(await Store.ListAsync(Vessel, _none)).OnHand
        );
    }

    [Fact]
    public async Task UpdateAndDeleteOfAMissingOrOtherVesselsSpareAreNotFound()
    {
        await Store.CreateAsync(Make("s-1"), _none);

        Result<Spare> missing = await Store.UpdateAsync(
            Vessel,
            "s-x",
            spare => spare,
            _none
        );
        Result<Spare> otherVessel = await Store.UpdateAsync(
            "other",
            "s-1",
            spare => spare,
            _none
        );
        Result deleted = await Store.DeleteAsync("other", "s-1", _none);

        Assert.Equal(ErrorKind.NotFound, missing.Error!.Kind);
        Assert.Equal(ErrorKind.NotFound, otherVessel.Error!.Kind);
        Assert.Equal(ErrorKind.NotFound, deleted.Error!.Kind);
    }

    [Fact]
    public async Task DeleteRemovesTheSpareOnce()
    {
        await Store.CreateAsync(Make("s-1"), _none);

        Assert.True((await Store.DeleteAsync(Vessel, "s-1", _none)).IsSuccess);

        Assert.Empty(await Store.ListAsync(Vessel, _none));
        Assert.Equal(
            ErrorKind.NotFound,
            (await Store.DeleteAsync(Vessel, "s-1", _none)).Error!.Kind
        );
    }
}

public sealed class InMemoryInventoryStoreFacts : InventoryStoreContract
{
    internal override IInventoryStore Create() => new InMemoryInventoryStore();
}

public sealed class FakeSeamInventoryStoreFacts : InventoryStoreContract
{
    internal override IInventoryStore Create() =>
        new CosmosInventoryStore(new FakeLogbookDocuments());

    [Fact]
    public async Task ASpareIsOneSpareDocumentWithAPrefixedId()
    {
        FakeLogbookDocuments documents = new();
        CosmosInventoryStore store = new(documents);
        await store.CreateAsync(Make("s-1"), CancellationToken.None);

        JsonObject raw = documents.Raw("nasha", "spare:s-1")!;

        Assert.Equal("spare", (string?)raw["type"]);
        Assert.Equal("nasha", (string?)raw["vesselId"]);
        Assert.Equal(_at.ToUnixTimeMilliseconds(), (long)raw["lastUsedAt"]!);
    }

    [Fact]
    public async Task AWriteLandingInBetweenReappliesTheChange()
    {
        FakeLogbookDocuments documents = new();
        CosmosInventoryStore store = new(documents);
        await store.CreateAsync(Make("s-1", onHand: 5), CancellationToken.None);
        int runs = 0;

        // The nested update stands for another phone writing in between.
        Result<Spare> result = await store.UpdateAsync(
            "nasha",
            "s-1",
            spare =>
            {
                runs++;
                if (runs == 1)
                {
                    store
                        .UpdateAsync(
                            "nasha",
                            "s-1",
                            other => other with { OnHand = other.OnHand + 10 },
                            CancellationToken.None
                        )
                        .GetAwaiter()
                        .GetResult();
                }

                return spare with
                {
                    OnHand = spare.OnHand - 1,
                };
            },
            CancellationToken.None
        );

        Assert.Equal(2, runs);
        Assert.Equal(14, result.Value.OnHand);
    }

    [Fact]
    public async Task ThreeLostRacesEndInBusy()
    {
        FakeLogbookDocuments documents = new();
        CosmosInventoryStore store = new(documents);
        await store.CreateAsync(Make("s-1", onHand: 5), CancellationToken.None);
        int runs = 0;

        Result<Spare> result = await store.UpdateAsync(
            "nasha",
            "s-1",
            spare =>
            {
                runs++;
                store
                    .UpdateAsync(
                        "nasha",
                        "s-1",
                        other => other with { Notes = $"write {runs}" },
                        CancellationToken.None
                    )
                    .GetAwaiter()
                    .GetResult();
                return spare;
            },
            CancellationToken.None
        );

        Assert.Equal(3, runs);
        Assert.Equal(ErrorKind.Busy, result.Error!.Kind);
    }
}

public sealed class SqliteInventoryStoreFacts : InventoryStoreContract
{
    private readonly TempSqliteFile _file = new();

    internal override IInventoryStore Create() =>
        new CosmosInventoryStore(
            new SqliteLogbookDocuments(_file.NewDatabase(), TimeProvider.System)
        );

    public override void Dispose() => _file.Dispose();
}
