/*
 * Module Name
 *
 *      ProcessRunModels.cs
 *
 * Abstract
 *
 *      The run record (one per vessel: the lock, the lease and the "requested" flag) and the summary of a run. Counts and
 *      plain words only: never a position, a time inside the log or a zone.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

using NashaLib.Common;

namespace NashaLib.Tracking;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ProcessRunState
{
    Idle = 1,
    Running = 2,
}

// Who asked: the queue after new positions, the Process button, or a person at the command line.
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ProcessRunSource
{
    Queue = 1,
    Button = 2,
    Cli = 3,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ProcessStepStatus
{
    NotRun = 1,
    Done = 2,
    Skipped = 3,
    Failed = 4,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ProcessRunStatus
{
    Done = 1,
    Stopped = 2,
    Skipped = 3,
    Failed = 4,
}

public sealed record ProcessStepSummary(string Name, ProcessStepStatus Status, string Message, IReadOnlyDictionary<string, int> Counts);

public sealed record ProcessRunSummary(
    ProcessRunStatus Status,
    DateTimeOffset StartedAt,
    DateTimeOffset FinishedAt,
    string Message,
    IReadOnlyList<ProcessStepSummary> Steps)
{
    // The step that failed, counted from 1, or null.
    public int? FailedStep
    {
        get
        {
            for (int stepIdx = 0; stepIdx < Steps.Count; stepIdx++)
            {
                if (Steps[stepIdx].Status == ProcessStepStatus.Failed)
                {
                    return stepIdx + 1;
                }
            }

            return null;
        }
    }
}

public sealed record TrackingRun(string VesselId, ProcessRunState State)
{
    public const string DocumentType = "tracking-run";

    public DateTimeOffset? StartedAt { get; init; }

    public DateTimeOffset? FinishedAt { get; init; }

    // While Running: when another request may take the lock over.
    public DateTimeOffset? LeaseUntil { get; init; }

    public string? Actor { get; init; }

    public ProcessRunSource? Source { get; init; }

    public bool Requested { get; init; }

    public DateTimeOffset? RequestedAt { get; init; }

    public ProcessRunSummary? LastSummary { get; init; }

    public static string IdOf(string vesselId) => $"{DocumentType}:{vesselId}";
}

// One step run by hand under the run lock: Field names the step in the audit entry (X4); Run is the work.
public sealed record HandStep<T>(string VesselId, ProcessRunRequest Request, string Field, Func<CancellationToken, Task<Result<T>>> Run);

public sealed class ProcessRunRequest(string actor, ProcessRunSource source)
{
    public string Actor { get; } = actor ?? throw new ArgumentNullException(nameof(actor));

    public ProcessRunSource Source { get; } = source;

    // Passed to the first step only; the queue can never ask for it.
    public bool Rebuild { get; init; }

    // S5: the rebuild may make hidden passages without a matching Leg visible again; without this the first step refuses it.
    public bool ConfirmHiddenLoss { get; init; }

    // The queue handler clears the "requested" flag in the same write that takes the lock.
    public bool ClearRequested { get; init; }
}
