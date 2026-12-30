/*
 * Module Name
 *
 *      InMemoryInventoryStore.cs
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 6
 *
 * Abstract
 *
 *      Spares in a dictionary, for tests and when no storage is configured.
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
using NashaLib.Common;

namespace NashaLib.Inventory;

internal sealed class InMemoryInventoryStore : IInventoryStore
{
    private readonly Lock _gate = new();

    private readonly Dictionary<(string VesselId, string Id), Spare> _spares =
    [];

    public Task<IReadOnlyList<Spare>> ListAsync(
        string vesselId,
        CancellationToken cancellationToken
    )
    {
        lock (_gate)
        {
            return Task.FromResult(
                SpareOrder.Sorted(
                    _spares
                        .Where(entry => entry.Key.VesselId == vesselId)
                        .Select(entry => entry.Value)
                )
            );
        }
    }

    public Task<Result<Spare>> CreateAsync(
        Spare spare,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(spare);

        lock (_gate)
        {
            if (_spares.ContainsKey((spare.VesselId, spare.Id)))
            {
                return Task.FromResult<Result<Spare>>(
                    InventoryStoreErrors.AlreadyExists(spare.Id)
                );
            }

            if (
                _spares.Keys.Count(key => key.VesselId == spare.VesselId)
                >= SpareLimits.MaxSpares
            )
            {
                return Task.FromResult<Result<Spare>>(
                    InventoryStoreErrors.TooMany()
                );
            }

            _spares[(spare.VesselId, spare.Id)] = spare;
            return Task.FromResult<Result<Spare>>(spare);
        }
    }

    public Task<Result<Spare>> UpdateAsync(
        string vesselId,
        string spareId,
        Func<Spare, Result<Spare>> change,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(change);

        // The lock makes the read and the write one step, so nothing lands in
        // between and the change runs once.
        lock (_gate)
        {
            if (!_spares.TryGetValue((vesselId, spareId), out Spare? current))
            {
                return Task.FromResult<Result<Spare>>(
                    InventoryStoreErrors.NotFound(spareId)
                );
            }

            Result<Spare> changed = change(current);
            if (changed.IsSuccess)
            {
                _spares[(vesselId, spareId)] = changed.Value;
            }

            return Task.FromResult(changed);
        }
    }

    public Task<Result> DeleteAsync(
        string vesselId,
        string spareId,
        CancellationToken cancellationToken
    )
    {
        lock (_gate)
        {
            return Task.FromResult(
                _spares.Remove((vesselId, spareId))
                    ? Result.Success()
                    : InventoryStoreErrors.NotFound(spareId)
            );
        }
    }
}
