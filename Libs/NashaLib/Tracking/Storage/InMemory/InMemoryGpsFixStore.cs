/*
 * Module Name
 *
 *      InMemoryGpsFixStore.cs
 *
 * Abstract
 *
 *      IGpsFixStore in memory, for Local without Sqlite and for tests. A
 *      GPS fix is identified by vessel, day and id, the same as the Cosmos
 *      partition and item id.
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

namespace NashaLib.Tracking;

internal sealed class InMemoryGpsFixStore : IGpsFixStore, IGpsFixReplacer
{
    private readonly object _gate = new();

    private readonly Dictionary<
        (string VesselId, string Day, string Id),
        GpsFix
    > _gpsFixes = [];

    public Task<Result> CheckReadyAsync(CancellationToken cancellationToken) =>
        Task.FromResult(Result.Success());

    public Task<Result<GpsFixWriteCounts>> WriteAsync(
        IReadOnlyList<GpsFix> gpsFixes,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (GpsFixStoreChecks.CheckBatch(gpsFixes) is { } error)
        {
            return Task.FromResult<Result<GpsFixWriteCounts>>(error);
        }

        int written = 0;
        int duplicates = 0;
        lock (_gate)
        {
            foreach (GpsFix gpsFix in gpsFixes)
            {
                if (
                    _gpsFixes.TryAdd(
                        (gpsFix.VesselId, gpsFix.Day, gpsFix.Id),
                        gpsFix with
                        { }
                    )
                )
                {
                    written++;
                }
                else
                {
                    duplicates++;
                }
            }
        }

        return Task.FromResult<Result<GpsFixWriteCounts>>(
            new GpsFixWriteCounts(written, duplicates)
        );
    }

    public Task<Result<IReadOnlyList<GpsFix>>> ReadAsync(
        GpsFixRangeQuery query,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        List<GpsFix> found;
        lock (_gate)
        {
            found = _gpsFixes
                .Values.Where(gpsFix =>
                    gpsFix.VesselId == query.VesselId
                    && gpsFix.Time >= query.From
                    && gpsFix.Time < query.To
                    && (query.Source is null || gpsFix.Source == query.Source)
                )
                .ToList();
        }

        found.Sort(GpsFixStoreChecks.Compare);
        return Task.FromResult<Result<IReadOnlyList<GpsFix>>>(found);
    }

    public Task<Result<GpsFixTimeBounds?>> TimeBoundsAsync(
        string vesselId,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            List<DateTimeOffset> times =
            [
                .. _gpsFixes
                    .Values.Where(gpsFix => gpsFix.VesselId == vesselId)
                    .Select(gpsFix => gpsFix.Time),
            ];
            return Task.FromResult<Result<GpsFixTimeBounds?>>(
                times.Count == 0
                    ? null
                    : new GpsFixTimeBounds(times.Min(), times.Max())
            );
        }
    }

    public Task<Result<int>> CountUpToAsync(
        string vesselId,
        DateTimeOffset end,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            return Task.FromResult<Result<int>>(
                _gpsFixes.Values.Count(gpsFix =>
                    gpsFix.VesselId == vesselId && gpsFix.Time <= end
                )
            );
        }
    }

    public Task<Result<IReadOnlyList<GpsFixCount>>> CountAsync(
        string vesselId,
        string? source,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        List<GpsFixCount> counts;
        lock (_gate)
        {
            counts = _gpsFixes
                .Values.Where(gpsFix =>
                    gpsFix.VesselId == vesselId
                    && (source is null || gpsFix.Source == source)
                )
                .GroupBy(gpsFix => (gpsFix.Source, gpsFix.Day))
                .OrderBy(group => group.Key.Source, StringComparer.Ordinal)
                .ThenBy(group => group.Key.Day, StringComparer.Ordinal)
                .Select(group => new GpsFixCount(
                    vesselId,
                    group.Key.Source,
                    group.Key.Day,
                    group.Count()
                ))
                .ToList();
        }

        return Task.FromResult<Result<IReadOnlyList<GpsFixCount>>>(counts);
    }

    public Task<Result<int>> DeleteVesselAsync(
        string vesselId,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (GpsFixStoreChecks.CheckVessel(vesselId) is { } error)
        {
            return Task.FromResult<Result<int>>(error);
        }

        lock (_gate)
        {
            List<(string VesselId, string Day, string Id)> keys = _gpsFixes
                .Keys.Where(key => key.VesselId == vesselId)
                .ToList();
            foreach ((string VesselId, string Day, string Id) key in keys)
            {
                _gpsFixes.Remove(key);
            }

            return Task.FromResult<Result<int>>(keys.Count);
        }
    }

    public Task<Result> ReplaceAsync(
        IReadOnlyList<GpsFix> gpsFixes,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (GpsFixStoreChecks.CheckBatch(gpsFixes) is { } error)
        {
            return Task.FromResult<Result>(error);
        }

        lock (_gate)
        {
            foreach (GpsFix gpsFix in gpsFixes)
            {
                _gpsFixes[(gpsFix.VesselId, gpsFix.Day, gpsFix.Id)] =
                    gpsFix with
                    { };
            }
        }

        return Task.FromResult(Result.Success());
    }
}
