/*
 * Module Name
 *
 *      InMemorySegmentStore.cs
 *
 * Abstract
 *
 *      Local (the default) and tests. Segments are immutable records, so what is stored can't be changed by a caller.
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

internal sealed class InMemorySegmentStore : ISegmentStore
{
    private readonly object _gate = new();

    private readonly Dictionary<(string VesselId, string Id), Segment> _segments = [];

    public Task<Result<IReadOnlyList<Segment>>> ListAsync(string vesselId, SegmentRange range, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(range);
        if (SegmentChecks.CheckVessel(vesselId) is { } error)
        {
            return Task.FromResult<Result<IReadOnlyList<Segment>>>(error);
        }

        lock (_gate)
        {
            IReadOnlyList<Segment> found = [.. _segments
                .Where(entry => entry.Key.VesselId == vesselId && SegmentChecks.Overlaps(entry.Value, range))
                .Select(entry => entry.Value)
                .OrderBy(segment => segment.Start)
                .ThenBy(segment => segment.Id, StringComparer.Ordinal)];
            return Task.FromResult(Result.Success(found));
        }
    }

    public Task<Result<SegmentWriteCounts>> UpsertAsync(string vesselId, IReadOnlyList<Segment> segments, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Error? invalid = SegmentChecks.CheckVessel(vesselId) ?? SegmentChecks.CheckBatch(vesselId, segments);
        if (invalid is not null)
        {
            return Task.FromResult<Result<SegmentWriteCounts>>(invalid);
        }

        int created = 0, updated = 0, unchanged = 0;
        lock (_gate)
        {
            foreach (Segment? segment in segments.Select(SegmentChecks.ToStoredPrecision))
            {
                (string vesselId, string Id) key = (vesselId, segment.Id);
                if (!_segments.TryGetValue(key, out Segment? stored))
                {
                    created++;
                }
                else if (stored == segment)
                {
                    unchanged++;
                    continue;
                }
                else
                {
                    updated++;
                }

                _segments[key] = segment;
            }
        }

        return Task.FromResult(Result.Success(new SegmentWriteCounts(created, updated, unchanged)));
    }

    public Task<Result<int>> DeleteAllAsync(string vesselId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (SegmentChecks.CheckVessel(vesselId) is { } error)
        {
            return Task.FromResult<Result<int>>(error);
        }

        lock (_gate)
        {
            List<(string VesselId, string Id)> ids = _segments.Keys.Where(key => key.VesselId == vesselId).ToList();
            ids.ForEach(key => _segments.Remove(key));
            return Task.FromResult(Result.Success(ids.Count));
        }
    }

    public Task<Result<int>> DeleteAsync(string vesselId, IReadOnlyList<string> ids, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(ids);
        if (SegmentChecks.CheckVessel(vesselId) is { } error)
        {
            return Task.FromResult<Result<int>>(error);
        }

        lock (_gate)
        {
            return Task.FromResult(Result.Success(ids.Count(id => _segments.Remove((vesselId, id)))));
        }
    }
}
