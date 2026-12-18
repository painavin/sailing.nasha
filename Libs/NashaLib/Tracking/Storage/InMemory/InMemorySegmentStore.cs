/*
 * Module Name
 *
 *      InMemorySegmentStore.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-privacy.md section 9
 *
 * Abstract
 *
 *      Local (the default) and tests. Segments are immutable records, so what
 *      is stored can't be changed by a caller.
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

    private readonly Dictionary<
        (string VesselId, string Id),
        Segment
    > _segments = [];

    public Task<Result<IReadOnlyList<Segment>>> ListAsync(
        string vesselId,
        SegmentRange range,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(range);
        if (SegmentChecks.CheckVessel(vesselId) is { } error)
        {
            return Task.FromResult<Result<IReadOnlyList<Segment>>>(error);
        }

        lock (_gate)
        {
            IReadOnlyList<Segment> found =
            [
                .. _segments
                    .Where(entry =>
                        entry.Key.VesselId == vesselId
                        && SegmentChecks.Overlaps(entry.Value, range)
                    )
                    .Select(entry => entry.Value)
                    .OrderBy(segment => segment.Start)
                    .ThenBy(segment => segment.Id, StringComparer.Ordinal),
            ];
            return Task.FromResult(Result.Success(found));
        }
    }

    public Task<Result<SegmentWriteCounts>> UpsertAsync(
        string vesselId,
        IReadOnlyList<Segment> segments,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        Error? invalid = SegmentChecks.CheckVessel(vesselId)
            ?? SegmentChecks.CheckBatch(vesselId, segments);
        if (invalid is not null)
        {
            return Task.FromResult<Result<SegmentWriteCounts>>(invalid);
        }

        int created = 0,
            updated = 0,
            unchanged = 0;
        lock (_gate)
        {
            foreach (
                Segment? segment in segments.Select(
                    SegmentChecks.ToStoredPrecision
                )
            )
            {
                (string vesselId, string Id) key = (vesselId, segment.Id);
                if (!_segments.TryGetValue(key, out Segment? stored))
                {
                    created++;
                }
                else if (
                    stored == SegmentChecks.KeepOwnerChoices(segment, stored)
                )
                {
                    unchanged++;
                    continue;
                }
                else
                {
                    updated++;
                }

                // The splitter owns neither the public flag nor an Owner's Stay
                // kind; a stored segment keeps its own.
                _segments[key] = stored is null
                    ? segment
                    : SegmentChecks.KeepOwnerChoices(segment, stored);
            }
        }

        return Task.FromResult(
            Result.Success(new SegmentWriteCounts(created, updated, unchanged))
        );
    }

    public Task<Result<IReadOnlyList<StoredLegVisibility>>> ListVisibilityAsync(
        string vesselId,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (SegmentChecks.CheckVessel(vesselId) is { } error)
        {
            return Task.FromResult<Result<IReadOnlyList<StoredLegVisibility>>>(
                error
            );
        }

        lock (_gate)
        {
            IReadOnlyList<StoredLegVisibility> found =
            [
                .. _segments
                    .Where(entry => entry.Key.VesselId == vesselId)
                    .Select(entry => new StoredLegVisibility(
                        entry.Key.Id,
                        entry.Value.PublicVisible,
                        entry.Value.Start,
                        entry.Value.End
                    )
                    {
                        StayKind = entry.Value.StayKind,
                        StayKindSource = entry.Value.StayKindSource,
                        Place = entry.Value.Place,
                        PlaceSource = entry.Value.PlaceSource,
                    })
                    .OrderBy(item => item.Id, StringComparer.Ordinal),
            ];
            return Task.FromResult(Result.Success(found));
        }
    }

    public Task<Result<bool>> SetPublicVisibleAsync(
        string vesselId,
        string segmentId,
        bool visible,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (SegmentChecks.CheckVessel(vesselId) is { } error)
        {
            return Task.FromResult<Result<bool>>(error);
        }

        lock (_gate)
        {
            if (
                !_segments.TryGetValue(
                    (vesselId, segmentId),
                    out Segment? stored
                )
            )
            {
                return Task.FromResult<Result<bool>>(
                    SegmentChecks.NoSuchPassage
                );
            }

            if (stored.PublicVisible == visible)
            {
                return Task.FromResult(Result.Success(false));
            }

            _segments[(vesselId, segmentId)] = stored with
            {
                PublicVisible = visible,
            };
            return Task.FromResult(Result.Success(true));
        }
    }

    public Task<Result<bool>> SetStayKindAsync(
        string vesselId,
        string segmentId,
        StayKind kind,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (SegmentChecks.CheckVessel(vesselId) is { } error)
        {
            return Task.FromResult<Result<bool>>(error);
        }

        lock (_gate)
        {
            if (
                !_segments.TryGetValue(
                    (vesselId, segmentId),
                    out Segment? stored
                )
                || stored.Kind != SegmentKind.Stay
                || !Enum.IsDefined(kind)
            )
            {
                return Task.FromResult<Result<bool>>(SegmentChecks.NoSuchStay);
            }

            if (
                stored.StayKind == kind
                && stored.StayKindSource == ValueSource.Owner
            )
            {
                return Task.FromResult(Result.Success(false));
            }

            _segments[(vesselId, segmentId)] = stored with
            {
                StayKind = kind,
                StayKindSource = ValueSource.Owner,
            };
            return Task.FromResult(Result.Success(true));
        }
    }

    public Task<Result<int>> DeleteAllAsync(
        string vesselId,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (SegmentChecks.CheckVessel(vesselId) is { } error)
        {
            return Task.FromResult<Result<int>>(error);
        }

        lock (_gate)
        {
            List<(string VesselId, string Id)> ids = _segments
                .Keys.Where(key => key.VesselId == vesselId)
                .ToList();
            ids.ForEach(key => _segments.Remove(key));
            return Task.FromResult(Result.Success(ids.Count));
        }
    }

    public Task<Result<int>> DeleteAsync(
        string vesselId,
        IReadOnlyList<string> ids,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(ids);
        if (SegmentChecks.CheckVessel(vesselId) is { } error)
        {
            return Task.FromResult<Result<int>>(error);
        }

        lock (_gate)
        {
            return Task.FromResult(
                Result.Success(
                    ids.Count(id => _segments.Remove((vesselId, id)))
                )
            );
        }
    }
}
