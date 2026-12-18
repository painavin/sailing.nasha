/*
 * Module Name
 *
 *      FlakyTestAlarmStore.cs
 *
 * Abstract
 *
 *      A test alarm store that can fail or lose a write, or let a test write
 *      something else first (the timer), to prove a run is never left ringing
 *      with no record (open item 77).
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

internal sealed class FlakyTestAlarmStore(ITestAlarmStore inner)
    : ITestAlarmStore
{
    public int Writes { get; private set; }

    // Write numbers (1 is the first) that answer with a failure, and numbers
    // that run a hook first.
    public HashSet<int> FailWrites { get; } = [];

    public Dictionary<int, Func<Task>> Before { get; } = new();

    public ITestAlarmStore Inner { get; } = inner;

    public Task<Result<StoredTestAlarm?>> GetAsync(
        string vesselId,
        CancellationToken cancellationToken
    ) => Inner.GetAsync(vesselId, cancellationToken);

    public async Task<Result<bool>> TryWriteAsync(
        string vesselId,
        TestAlarmRecord record,
        string? ifMatch,
        CancellationToken cancellationToken
    )
    {
        Writes++;
        if (Before.TryGetValue(Writes, out Func<Task>? hook))
        {
            await hook();
        }

        return FailWrites.Contains(Writes)
            ? Error.Conflict(
                "The test alarm record could not be written (fake outage)."
            )
            : await Inner.TryWriteAsync(
                vesselId,
                record,
                ifMatch,
                cancellationToken
            );
    }
}
