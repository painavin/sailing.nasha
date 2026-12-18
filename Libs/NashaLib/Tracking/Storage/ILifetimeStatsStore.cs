/*
 * Module Name
 *
 *      ILifetimeStatsStore.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-serving.md section 6
 *
 * Abstract
 *
 *      The derived lifetime-stats record, one per vessel. Get returns null when
 *      nothing has been computed yet. Upsert replaces the whole record; the
 *      last writer wins, because every writer derives it from the same
 *      GPS fixes.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;

namespace NashaLib.Tracking;

public interface ILifetimeStatsStore
{
    Task<Result<LifetimeStats?>> GetAsync(
        string vesselId,
        CancellationToken cancellationToken
    );

    Task<Result> UpsertAsync(
        string vesselId,
        LifetimeStats stats,
        CancellationToken cancellationToken
    );
}
