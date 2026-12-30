/*
 * Module Name
 *
 *      IInventoryStore.cs
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 3
 *      docs/architecture/inventory/inventory.md section 6
 *
 * Abstract
 *
 *      Storage for spares, per vessel (documents of type `spare` in the
 *      Cosmos `logbook` container, partition /vesselId). The last write wins:
 *      there is no ETag. UpdateAsync re-applies a change when another write
 *      lands in between. Implementations: Cosmos, SQLite and in memory.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;

namespace NashaLib.Inventory;

public interface IInventoryStore
{
    // Every spare of the vessel, by name A to Z then id.
    Task<IReadOnlyList<Spare>> ListAsync(
        string vesselId,
        CancellationToken cancellationToken
    );

    // Validation when the id exists or the vessel already holds
    // SpareLimits.MaxSpares.
    Task<Result<Spare>> CreateAsync(
        Spare spare,
        CancellationToken cancellationToken
    );

    // Reads the spare, applies `change` and writes it with the database's own
    // conditional write. If another write landed in between, it reads again and
    // applies `change` again, at most three times, then
    // InventoryStoreErrors.Busy. NotFound if gone. A failure returned by
    // `change` is returned as it is and nothing is written. `change` does no
    // I/O: it may run up to three times.
    Task<Result<Spare>> UpdateAsync(
        string vesselId,
        string spareId,
        Func<Spare, Result<Spare>> change,
        CancellationToken cancellationToken
    );

    // NotFound if gone.
    Task<Result> DeleteAsync(
        string vesselId,
        string spareId,
        CancellationToken cancellationToken
    );
}

public static class InventoryStoreErrors
{
    public static Error NotFound(string spareId) =>
        Error.NotFound($"Spare {spareId} was not found.");

    public static Error AlreadyExists(string spareId) =>
        Error.Validation($"Spare {spareId} already exists.");

    public static Error TooMany() =>
        Error.Validation(
            $"A vessel can hold at most {SpareLimits.MaxSpares} spares."
        );

    public static Error Busy() =>
        Error.Busy("Someone else is changing this spare right now. Try again.");
}
