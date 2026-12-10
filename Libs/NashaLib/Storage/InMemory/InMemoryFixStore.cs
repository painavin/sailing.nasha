/*
 * Module Name
 *
 *      InMemoryFixStore.cs
 *
 * Abstract
 *
 *      IFixStore in memory, for Local without Sqlite and for tests. A fix is identified by vessel, day and id, the
 *      same as the Cosmos partition and item id.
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

using NashaLib.Domain.Tracking;

namespace NashaLib.Storage.InMemory;

internal sealed class InMemoryFixStore : IFixStore
{
    private readonly object _gate = new();

    private readonly Dictionary<(string VesselId, string Day, string Id), PositionFix> _fixes = [];

    public Task<Result> CheckReadyAsync(CancellationToken cancellationToken) => Task.FromResult(Result.Success());

    public Task<Result<FixWriteCounts>> WriteAsync(IReadOnlyList<PositionFix> fixes, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (FixStoreChecks.CheckBatch(fixes) is { } error)
        {
            return Task.FromResult<Result<FixWriteCounts>>(error);
        }

        var written = 0;
        var duplicates = 0;
        lock (_gate)
        {
            foreach (var fix in fixes)
            {
                if (_fixes.TryAdd((fix.VesselId, fix.Day, fix.Id), fix with { }))
                {
                    written++;
                }
                else
                {
                    duplicates++;
                }
            }
        }

        return Task.FromResult<Result<FixWriteCounts>>(new FixWriteCounts(written, duplicates));
    }

    public Task<Result<IReadOnlyList<PositionFix>>> ReadAsync(FixRangeQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        List<PositionFix> found;
        lock (_gate)
        {
            found = _fixes.Values
                .Where(fix => fix.VesselId == query.VesselId && fix.Time >= query.From && fix.Time < query.To
                    && (query.Source is null || fix.Source == query.Source))
                .ToList();
        }

        found.Sort(FixStoreChecks.Compare);
        return Task.FromResult<Result<IReadOnlyList<PositionFix>>>(found);
    }

    public Task<Result<IReadOnlyList<FixCount>>> CountAsync(string vesselId, string? source, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        List<FixCount> counts;
        lock (_gate)
        {
            counts = _fixes.Values
                .Where(fix => fix.VesselId == vesselId && (source is null || fix.Source == source))
                .GroupBy(fix => (fix.Source, fix.Day))
                .OrderBy(group => group.Key.Source, StringComparer.Ordinal)
                .ThenBy(group => group.Key.Day, StringComparer.Ordinal)
                .Select(group => new FixCount(vesselId, group.Key.Source, group.Key.Day, group.Count()))
                .ToList();
        }

        return Task.FromResult<Result<IReadOnlyList<FixCount>>>(counts);
    }

    public Task<Result<int>> DeleteVesselAsync(string vesselId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (FixStoreChecks.CheckVessel(vesselId) is { } error)
        {
            return Task.FromResult<Result<int>>(error);
        }

        lock (_gate)
        {
            var keys = _fixes.Keys.Where(key => key.VesselId == vesselId).ToList();
            foreach (var key in keys)
            {
                _fixes.Remove(key);
            }

            return Task.FromResult<Result<int>>(keys.Count);
        }
    }
}
