/*
 * Module Name
 *
 *      IPublicPassagesStore.cs
 *
 * Abstract
 *
 *      The derived public-passages record, one per vessel (S3, S9). Get returns null when nothing has been computed yet.
 *      Upsert replaces the whole record; the last writer wins, because every writer derives it from the same GPS fixes.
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

public interface IPublicPassagesStore
{
    Task<Result<PublicPassagesRecord?>> GetAsync(string vesselId, CancellationToken cancellationToken);

    Task<Result> UpsertAsync(string vesselId, PublicPassagesRecord record, CancellationToken cancellationToken);
}
