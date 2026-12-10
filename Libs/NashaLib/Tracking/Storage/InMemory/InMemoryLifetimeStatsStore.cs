/*
 * Module Name
 *
 *      InMemoryLifetimeStatsStore.cs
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

internal sealed class InMemoryLifetimeStatsStore : ILifetimeStatsStore
{
    private readonly object _gate = new();

    private readonly Dictionary<string, LifetimeStats> _stats = new(StringComparer.Ordinal);

    public Task<Result<LifetimeStats?>> GetAsync(string vesselId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (LifetimeStatsChecks.CheckVessel(vesselId) is { } error)
        {
            return Task.FromResult<Result<LifetimeStats?>>(error);
        }

        lock (_gate)
        {
            return Task.FromResult(Result.Success<LifetimeStats?>(_stats.TryGetValue(vesselId, out var stored) ? LifetimeStatsChecks.Copy(stored) : null));
        }
    }

    public Task<Result> UpsertAsync(string vesselId, LifetimeStats stats, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(stats);
        if (LifetimeStatsChecks.CheckVessel(vesselId) is { } error)
        {
            return Task.FromResult<Result>(error);
        }

        lock (_gate)
        {
            // Millisecond precision, as the persistent stores keep, so every store answers alike.
            _stats[vesselId] = LifetimeStatsChecks.Copy(LifetimeStatsChecks.ToStoredPrecision(stats));
        }

        return Task.FromResult(Result.Success());
    }
}

internal static class LifetimeStatsChecks
{
    public static Error? CheckVessel(string vesselId) =>
        Vessels.IsKnown(vesselId) ? null : Error.NotFound("There is no such vessel.");

    public static LifetimeStats Copy(LifetimeStats stats) =>
        stats with { Sources = new Dictionary<string, string>(stats.Sources.ToDictionary(), StringComparer.Ordinal) };

    // Stored dates are epoch milliseconds (decision #83).
    public static LifetimeStats ToStoredPrecision(LifetimeStats stats) => stats with
    {
        Since = Trim(stats.Since),
        ComputedThrough = Trim(stats.ComputedThrough),
        ComputedAt = Trim(stats.ComputedAt),
    };

    private static DateTimeOffset Trim(DateTimeOffset value) => StoredInstant.FromEpochMilliseconds(StoredInstant.ToEpochMilliseconds(value));
}
