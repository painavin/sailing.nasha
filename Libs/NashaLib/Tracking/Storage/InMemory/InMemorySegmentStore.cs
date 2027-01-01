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
        SegmentUpsertOptions options,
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
                _segments.TryGetValue(key, out Segment? stored);

                // The splitter owns none of the Owner's fields, so a stored
                // segment keeps its own; a Reprocess also takes the derived ones.
                Segment wanted =
                    stored is null ? segment
                    : options.RefreshDerived
                        ? SegmentChecks.RefreshDerived(segment, stored)
                    : SegmentChecks.KeepOwnerChoices(segment, stored);
                if (options.HideIds.Contains(segment.Id))
                {
                    wanted = wanted with { PublicVisible = false };
                }

                if (stored is null)
                {
                    created++;
                }
                else if (stored == wanted)
                {
                    unchanged++;
                    continue;
                }
                else
                {
                    updated++;
                }

                _segments[key] = wanted;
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
                        OwnerEndAt = entry.Value.OwnerEndAt,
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

    public Task<Result<bool>> SetOwnerEndAsync(
        string vesselId,
        string segmentId,
        DateTimeOffset? endedAt,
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
                || stored.Kind != SegmentKind.Leg
            )
            {
                return Task.FromResult<Result<bool>>(
                    SegmentChecks.NoSuchPassage
                );
            }

            DateTimeOffset? wanted = endedAt is { } at
                ? SegmentChecks.StoredTime(at)
                : null;
            if (stored.OwnerEndAt == wanted)
            {
                return Task.FromResult(Result.Success(false));
            }

            _segments[(vesselId, segmentId)] = stored with
            {
                OwnerEndAt = wanted,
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
