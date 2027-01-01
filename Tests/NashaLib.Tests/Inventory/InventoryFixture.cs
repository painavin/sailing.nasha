/*
 * Module Name
 *
 *      InventoryFixture.cs
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 11
 *
 * Abstract
 *
 *      A private fake store, the API wired to it and seeded spares, for the
 *      inventory rule, role and trigger tests.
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
using Microsoft.Extensions.Logging.Abstractions;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Inventory;
using NashaLib.Logbook;
using NashaLib.People;

namespace NashaLib.Tests;

internal sealed class FakeSpareStore : IInventoryStore
{
    private readonly Dictionary<string, Spare> _spares = [];

    // Set to make the next UpdateAsync answer as if three tries lost.
    public bool Busy { get; set; }

    public Task<IReadOnlyList<Spare>> ListAsync(
        string vesselId,
        CancellationToken cancellationToken
    ) =>
        Task.FromResult<IReadOnlyList<Spare>>([
            .. _spares.Values.Where(spare => spare.VesselId == vesselId),
        ]);

    public Task<Result<Spare>> CreateAsync(
        Spare spare,
        CancellationToken cancellationToken
    )
    {
        _spares[spare.Id] = spare;
        return Task.FromResult(Result.Success(spare));
    }

    public Task<Result<Spare>> UpdateAsync(
        string vesselId,
        string spareId,
        Func<Spare, Result<Spare>> change,
        CancellationToken cancellationToken
    )
    {
        if (Busy)
        {
            return Task.FromResult(
                Result.Failure<Spare>(InventoryStoreErrors.Busy())
            );
        }

        if (
            !_spares.TryGetValue(spareId, out Spare? spare)
            || spare.VesselId != vesselId
        )
        {
            return Task.FromResult(
                Result.Failure<Spare>(InventoryStoreErrors.NotFound(spareId))
            );
        }

        Result<Spare> next = change(spare);
        if (next.IsSuccess)
        {
            _spares[spareId] = next.Value;
        }

        return Task.FromResult(next);
    }

    public Task<Result> DeleteAsync(
        string vesselId,
        string spareId,
        CancellationToken cancellationToken
    ) =>
        Task.FromResult(
            _spares.Remove(spareId)
                ? Result.Success()
                : Result.Failure(InventoryStoreErrors.NotFound(spareId))
        );

    public Spare Get(string spareId) => _spares[spareId];

    public int Count => _spares.Count;
}

internal sealed class InventoryFixture
{
    public static readonly DateTimeOffset Now = LogbookApiFixture.Now;

    public const string SpareId = "s-impeller";

    public InventoryFixture(IAuditLog? auditLog = null)
    {
        Store
            .CreateAsync(Seed(), CancellationToken.None)
            .GetAwaiter()
            .GetResult();
        Media = new InMemoryMediaStore(
            Clock,
            new TestOptionsMonitor<MediaOptions>(MediaSettings)
        );
        Api = new InventoryApi(
            Store,
            auditLog ?? Audit,
            new FakePeopleDirectory([
                new(
                    LogbookApiFixture.EditorId.ToString("D"),
                    "Alex Editor",
                    ["editor"]
                ),
            ]),
            new InventoryFiles(Media, NullLogger<InventoryFiles>.Instance),
            new RoleGuard(),
            new TestOptionsMonitor<LogbookOptions>(new LogbookOptions()),
            Clock
        );
    }

    public FakeSpareStore Store { get; } = new();

    public InMemoryAuditLog Audit { get; } = new();

    public FixedTimeProvider Clock { get; } = new(Now);

    public MediaOptions MediaSettings { get; } = new();

    public InMemoryMediaStore Media { get; }

    public InventoryApi Api { get; }

    public static Spare Seed(
        string id = SpareId,
        string name = "Impeller",
        int onHand = 1,
        int minimum = 2
    ) =>
        new(
            id,
            Vessels.Nasha,
            name,
            "Engines",
            onHand,
            minimum,
            new AuditStamp(
                "someone",
                Now.AddDays(-5),
                "someone",
                Now.AddDays(-5)
            )
        )
        {
            Location = "Port engine bay",
        };

    public static CreateSpareRequest CreateRequest() =>
        new("Fuel filter", "Engines", 4, 2) { Location = "Starboard locker" };

    public static UpdateSpareRequest UpdateRequest() =>
        new("Impeller kit", "Engines", 3);
}
