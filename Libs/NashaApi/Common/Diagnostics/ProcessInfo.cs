/*
 * Module Name
 *
 *      ProcessInfo.cs
 *
 * Abstract
 *
 *      When this process started, which instance it is, and whether the first
 *      request has been served yet. The first request is the one that paid any
 *      cold start.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Threading;

namespace NashaApi.Helpers;

public sealed class ProcessInfo(
    DateTimeOffset startedAt,
    string instanceId,
    TimeProvider clock
)
{
    private int _firstRequestClaimed;

    public DateTimeOffset StartedAt { get; } = startedAt;

    // Opaque platform instance id (a hash, no personal data); lets KQL count
    // instances and restarts.
    public string InstanceId { get; } = instanceId;

    public TimeSpan Age => clock.GetUtcNow() - StartedAt;

    // True for exactly one caller per process, however many race.
    public bool TryClaimFirstRequest() =>
        Interlocked.Exchange(ref _firstRequestClaimed, 1) == 0;
}
