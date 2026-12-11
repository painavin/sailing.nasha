/*
 * Module Name
 *
 *      InMemoryPublicPassagesStore.cs
 *
 * Abstract
 *
 *      Local (the default) and tests. Keeps a copy, so a caller can't change what is stored.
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

internal sealed class InMemoryPublicPassagesStore : IPublicPassagesStore
{
    private readonly object _gate = new();

    private readonly Dictionary<string, PublicPassagesRecord> _stats = new(StringComparer.Ordinal);

    public Task<Result<PublicPassagesRecord?>> GetAsync(string vesselId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (PublicPassagesChecks.CheckVessel(vesselId) is { } error)
        {
            return Task.FromResult<Result<PublicPassagesRecord?>>(error);
        }

        lock (_gate)
        {
            return Task.FromResult(Result.Success<PublicPassagesRecord?>(_stats.TryGetValue(vesselId, out PublicPassagesRecord? stored) ? PublicPassagesChecks.Copy(stored) : null));
        }
    }

    public Task<Result> UpsertAsync(string vesselId, PublicPassagesRecord record, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(record);
        if (PublicPassagesChecks.CheckVessel(vesselId) is { } error)
        {
            return Task.FromResult<Result>(error);
        }

        lock (_gate)
        {
            // Millisecond precision, as the persistent stores keep, so every store answers alike.
            _stats[vesselId] = PublicPassagesChecks.Copy(PublicPassagesChecks.ToStoredPrecision(record));
        }

        return Task.FromResult(Result.Success());
    }
}

internal static class PublicPassagesChecks
{
    public static Error? CheckVessel(string vesselId) =>
        Vessels.IsKnown(vesselId) ? null : Error.NotFound("There is no such vessel.");

    public static PublicPassagesRecord Copy(PublicPassagesRecord record) =>
        record with { Passages = [.. record.Passages.Select(passage => passage with { Points = [.. passage.Points] })] };

    // Stored dates are epoch milliseconds (decision #83).
    public static PublicPassagesRecord ToStoredPrecision(PublicPassagesRecord record) => record with
    {
        Since = Trim(record.Since),
        ComputedThrough = Trim(record.ComputedThrough),
        ComputedAt = Trim(record.ComputedAt),
        Passages =
        [
            .. record.Passages.Select(passage => passage with
            {
                StartedAt = Trim(passage.StartedAt),
                EndedAt = Trim(passage.EndedAt),
                Points = [.. passage.Points.Select(point => point with { Time = Trim(point.Time) })],
            }),
        ],
    };

    private static DateTimeOffset Trim(DateTimeOffset value) => StoredInstant.FromEpochMilliseconds(StoredInstant.ToEpochMilliseconds(value));
}
