/*
 * Module Name
 *
 *      InMemoryPassageVisibilityStore.cs
 *
 * Abstract
 *
 *      Local (the default) and tests.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using NashaLib.Common;


namespace NashaLib.Tracking;

internal sealed class InMemoryPassageVisibilityStore : IPassageVisibilityStore
{
    private readonly object _gate = new();

    private readonly Dictionary<string, IReadOnlyList<HiddenPassage>> _sets = new(StringComparer.Ordinal);

    public Task<Result<IReadOnlyList<HiddenPassage>>> ListAsync(string vesselId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (PassageVisibilityChecks.CheckVessel(vesselId) is { } error)
        {
            return Task.FromResult<Result<IReadOnlyList<HiddenPassage>>>(error);
        }

        lock (_gate)
        {
            return Task.FromResult(Result.Success<IReadOnlyList<HiddenPassage>>(_sets.TryGetValue(vesselId, out IReadOnlyList<HiddenPassage>? stored) ? [.. stored] : []));
        }
    }

    public Task<Result<bool>> ApplyAsync(string vesselId, PassageVisibilityChange change, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(change);
        if (PassageVisibilityChecks.CheckVessel(vesselId) is { } error)
        {
            return Task.FromResult<Result<bool>>(error);
        }

        lock (_gate)
        {
            IReadOnlyList<HiddenPassage> current = _sets.TryGetValue(vesselId, out IReadOnlyList<HiddenPassage>? stored) ? stored : [];
            IReadOnlyList<HiddenPassage>? next = HiddenPassages.Apply(current, change with { Passage = PassageVisibilityChecks.ToStoredPrecision(change.Passage) });
            if (PassageVisibilityChecks.CheckChange(current, next) is { } invalid)
            {
                return Task.FromResult<Result<bool>>(invalid);
            }

            if (next is null)
            {
                return Task.FromResult(Result.Success(false));
            }

            _sets[vesselId] = [.. next];
            return Task.FromResult(Result.Success(true));
        }
    }
}
