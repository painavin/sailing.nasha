/*
 * Module Name
 *
 *      ThrowingTestAlarmStore.cs
 *
 * Abstract
 *
 *      A test alarm store that throws, like the Cosmos path does on a 429 or
 *      503, on chosen read and write numbers (1 is the first).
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
using NashaLib.Notify;

namespace NashaLib.Tests;

internal sealed class ThrowingTestAlarmStore(ITestAlarmStore inner)
    : ITestAlarmStore
{
    public int Gets { get; private set; }

    public int Writes { get; private set; }

    public HashSet<int> ThrowGets { get; } = [];

    public HashSet<int> ThrowWrites { get; } = [];

    // Every read or write from this number on throws.
    public int ThrowGetsFrom { get; set; } = int.MaxValue;

    public int ThrowWritesFrom { get; set; } = int.MaxValue;

    public Task<Result<StoredTestAlarm?>> GetAsync(
        string vesselId,
        CancellationToken cancellationToken
    )
    {
        Gets++;
        return ThrowGets.Contains(Gets) || Gets >= ThrowGetsFrom
            ? throw new InvalidOperationException(
                "fake: the store answered 503"
            )
            : inner.GetAsync(vesselId, cancellationToken);
    }

    public Task<Result<bool>> TryWriteAsync(
        string vesselId,
        TestAlarmRecord record,
        string? ifMatch,
        CancellationToken cancellationToken
    )
    {
        Writes++;
        return ThrowWrites.Contains(Writes) || Writes >= ThrowWritesFrom
            ? throw new InvalidOperationException(
                "fake: the store answered 429"
            )
            : inner.TryWriteAsync(vesselId, record, ifMatch, cancellationToken);
    }
}
