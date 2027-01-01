/*
 * Module Name
 *
 *      LeasedStores.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-processing.md section 3.5
 *
 * Abstract
 *
 *      The stores a run reaches its data through: each wraps the real store
 *      and renews the run's lease after every successful call, so renewal
 *      cannot be forgotten. A processor holding a lease uses only these
 *      (PassageLogProcessor.WithLease and the like); an architecture test
 *      fails if a processor reaches an unwrapped store. A batch write or
 *      delete goes in slices, with a renewal after each, so no single call
 *      runs long.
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
using Microsoft.Extensions.Primitives;
using NashaLib.Common;
using NashaLib.Settings;

namespace NashaLib.Tracking;

internal static class LeasedCalls
{
    // The documents written or deleted between two renewals.
    [FixedLimit(
        FixedLimitArea.Processing,
        "Segments written or deleted in one call before the run lock is renewed",
        "segments"
    )]
    public const int SliceSize = 100;

    public static async Task<Result<T>> RenewedAsync<T>(
        IRunLease lease,
        Task<Result<T>> call,
        CancellationToken cancellationToken
    )
    {
        Result<T> result = await call;
        if (result.IsSuccess)
        {
            await lease.RenewAsync(cancellationToken);
        }

        return result;
    }
}

internal sealed class LeasedGpsFixStore(IGpsFixStore inner, IRunLease lease)
    : IGpsFixStore
{
    public async Task<Result> CheckReadyAsync(
        CancellationToken cancellationToken
    )
    {
        Result result = await inner.CheckReadyAsync(cancellationToken);
        if (result.IsSuccess)
        {
            await lease.RenewAsync(cancellationToken);
        }

        return result;
    }

    public Task<Result<GpsFixWriteCounts>> WriteAsync(
        IReadOnlyList<GpsFix> gpsFixes,
        CancellationToken cancellationToken
    ) =>
        LeasedCalls.RenewedAsync(
            lease,
            inner.WriteAsync(gpsFixes, cancellationToken),
            cancellationToken
        );

    public Task<Result<IReadOnlyList<GpsFix>>> ReadAsync(
        GpsFixRangeQuery query,
        CancellationToken cancellationToken
    ) =>
        LeasedCalls.RenewedAsync(
            lease,
            inner.ReadAsync(query, cancellationToken),
            cancellationToken
        );

    public Task<Result<GpsFixTimeBounds?>> TimeBoundsAsync(
        string vesselId,
        CancellationToken cancellationToken
    ) =>
        LeasedCalls.RenewedAsync(
            lease,
            inner.TimeBoundsAsync(vesselId, cancellationToken),
            cancellationToken
        );

    public Task<Result<int>> CountUpToAsync(
        string vesselId,
        DateTimeOffset end,
        CancellationToken cancellationToken
    ) =>
        LeasedCalls.RenewedAsync(
            lease,
            inner.CountUpToAsync(vesselId, end, cancellationToken),
            cancellationToken
        );

    public Task<Result<IReadOnlyList<GpsFixCount>>> CountAsync(
        string vesselId,
        string? source,
        CancellationToken cancellationToken
    ) =>
        LeasedCalls.RenewedAsync(
            lease,
            inner.CountAsync(vesselId, source, cancellationToken),
            cancellationToken
        );

    public Task<Result<int>> DeleteVesselAsync(
        string vesselId,
        CancellationToken cancellationToken
    ) =>
        LeasedCalls.RenewedAsync(
            lease,
            inner.DeleteVesselAsync(vesselId, cancellationToken),
            cancellationToken
        );
}

internal sealed class LeasedSegmentStore(ISegmentStore inner, IRunLease lease)
    : ISegmentStore
{
    public Task<Result<IReadOnlyList<Segment>>> ListAsync(
        string vesselId,
        SegmentRange range,
        CancellationToken cancellationToken
    ) =>
        LeasedCalls.RenewedAsync(
            lease,
            inner.ListAsync(vesselId, range, cancellationToken),
            cancellationToken
        );

    public async Task<Result<SegmentWriteCounts>> UpsertAsync(
        string vesselId,
        IReadOnlyList<Segment> segments,
        SegmentUpsertOptions options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(segments);

        int created = 0,
            updated = 0,
            unchanged = 0;
        for (
            int sliceStart = 0;
            sliceStart < Math.Max(segments.Count, 1);
            sliceStart += LeasedCalls.SliceSize
        )
        {
            Result<SegmentWriteCounts> written = await LeasedCalls.RenewedAsync(
                lease,
                inner.UpsertAsync(
                    vesselId,
                    [.. segments.Skip(sliceStart).Take(LeasedCalls.SliceSize)],
                    options,
                    cancellationToken
                ),
                cancellationToken
            );
            if (written.IsFailure)
            {
                return written;
            }

            created += written.Value.Created;
            updated += written.Value.Updated;
            unchanged += written.Value.Unchanged;
        }

        return new SegmentWriteCounts(created, updated, unchanged);
    }

    public Task<Result<IReadOnlyList<StoredLegVisibility>>> ListVisibilityAsync(
        string vesselId,
        CancellationToken cancellationToken
    ) =>
        LeasedCalls.RenewedAsync(
            lease,
            inner.ListVisibilityAsync(vesselId, cancellationToken),
            cancellationToken
        );

    public Task<Result<bool>> SetPublicVisibleAsync(
        string vesselId,
        string segmentId,
        bool visible,
        CancellationToken cancellationToken
    ) =>
        LeasedCalls.RenewedAsync(
            lease,
            inner.SetPublicVisibleAsync(
                vesselId,
                segmentId,
                visible,
                cancellationToken
            ),
            cancellationToken
        );

    public Task<Result<bool>> SetOwnerEndAsync(
        string vesselId,
        string segmentId,
        DateTimeOffset? endedAt,
        CancellationToken cancellationToken
    ) =>
        LeasedCalls.RenewedAsync(
            lease,
            inner.SetOwnerEndAsync(
                vesselId,
                segmentId,
                endedAt,
                cancellationToken
            ),
            cancellationToken
        );

    public Task<Result<bool>> SetStayKindAsync(
        string vesselId,
        string segmentId,
        StayKind kind,
        CancellationToken cancellationToken
    ) =>
        LeasedCalls.RenewedAsync(
            lease,
            inner.SetStayKindAsync(
                vesselId,
                segmentId,
                kind,
                cancellationToken
            ),
            cancellationToken
        );

    public async Task<Result<int>> DeleteAsync(
        string vesselId,
        IReadOnlyList<string> ids,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(ids);

        int removed = 0;
        for (
            int sliceStart = 0;
            sliceStart < Math.Max(ids.Count, 1);
            sliceStart += LeasedCalls.SliceSize
        )
        {
            Result<int> deleted = await LeasedCalls.RenewedAsync(
                lease,
                inner.DeleteAsync(
                    vesselId,
                    [.. ids.Skip(sliceStart).Take(LeasedCalls.SliceSize)],
                    cancellationToken
                ),
                cancellationToken
            );
            if (deleted.IsFailure)
            {
                return deleted;
            }

            removed += deleted.Value;
        }

        return removed;
    }
}

internal sealed class LeasedStatsStore(
    ILifetimeStatsStore inner,
    IRunLease lease
) : ILifetimeStatsStore
{
    public Task<Result<LifetimeStats?>> GetAsync(
        string vesselId,
        CancellationToken cancellationToken
    ) =>
        LeasedCalls.RenewedAsync(
            lease,
            inner.GetAsync(vesselId, cancellationToken),
            cancellationToken
        );

    public async Task<Result> UpsertAsync(
        string vesselId,
        LifetimeStats stats,
        CancellationToken cancellationToken
    )
    {
        Result result = await inner.UpsertAsync(
            vesselId,
            stats,
            cancellationToken
        );
        if (result.IsSuccess)
        {
            await lease.RenewAsync(cancellationToken);
        }

        return result;
    }
}

internal sealed class LeasedAuditLog(IAuditLog inner, IRunLease lease)
    : IAuditLog
{
    public async Task AppendAsync(
        AuditEntry entry,
        CancellationToken cancellationToken
    )
    {
        await inner.AppendAsync(entry, cancellationToken);
        await lease.RenewAsync(cancellationToken);
    }
}

internal sealed class LeasedSettingsReader(
    ISettingsReader inner,
    IRunLease lease
) : ISettingsReader
{
    public SettingsSnapshot Current => inner.Current;

    public async Task<SettingsSnapshot> GetAsync(
        CancellationToken cancellationToken
    )
    {
        SettingsSnapshot snapshot = await inner.GetAsync(cancellationToken);
        await lease.RenewAsync(cancellationToken);
        return snapshot;
    }

    public async Task<SettingsSnapshot> RefreshAsync(
        CancellationToken cancellationToken
    )
    {
        SettingsSnapshot snapshot = await inner.RefreshAsync(cancellationToken);
        await lease.RenewAsync(cancellationToken);
        return snapshot;
    }

    public IChangeToken GetChangeToken() => inner.GetChangeToken();
}
