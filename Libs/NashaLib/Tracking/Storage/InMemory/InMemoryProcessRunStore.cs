/*
 * Module Name
 *
 *      InMemoryProcessRunStore.cs
 *
 * Abstract
 *
 *      Local (the default) and tests: a run record with a counter for an ETag,
 *      so the races behave as they do in Cosmos.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;

namespace NashaLib.Tracking;

internal sealed class InMemoryProcessRunStore : IProcessRunStore
{
    private readonly object _gate = new();

    private readonly Dictionary<string, (TrackingRun Run, long Version)> _runs =
        new(StringComparer.Ordinal);

    private long _version;

    public Task<Result<StoredRun?>> GetAsync(
        string vesselId,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (ProcessRunChecks.CheckVessel(vesselId) is { } error)
        {
            return Task.FromResult<Result<StoredRun?>>(error);
        }

        lock (_gate)
        {
            return Task.FromResult(
                Result.Success<StoredRun?>(
                    _runs.TryGetValue(
                        vesselId,
                        out (TrackingRun Run, long Version) stored
                    )
                        ? new StoredRun(stored.Run, ETagOf(stored.Version))
                        : null
                )
            );
        }
    }

    public Task<Result<bool>> TryWriteAsync(
        string vesselId,
        TrackingRun run,
        string? ifMatch,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(run);
        if (ProcessRunChecks.CheckVessel(vesselId) is { } error)
        {
            return Task.FromResult<Result<bool>>(error);
        }

        lock (_gate)
        {
            bool exists = _runs.TryGetValue(
                vesselId,
                out (TrackingRun Run, long Version) stored
            );
            if (
                ifMatch is null
                    ? exists
                    : !exists || ETagOf(stored.Version) != ifMatch
            )
            {
                return Task.FromResult(Result.Success(false));
            }

            _runs[vesselId] = (
                ProcessRunChecks.ToStoredPrecision(run),
                ++_version
            );
            return Task.FromResult(Result.Success(true));
        }
    }

    private static string ETagOf(long version) =>
        version.ToString(CultureInfo.InvariantCulture);
}
