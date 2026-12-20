/*
 * Module Name
 *
 *      ProcessRunModels.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-processing.md section 3.5
 *      docs/architecture/tracking/gps-fix-privacy.md section 9
 *      docs/architecture/common/security.md section 1
 *
 * Abstract
 *
 *      The run record (one per vessel: the lock, the lease and the "requested"
 *      flag) and the summary of a run. Counts and plain words only: never a
 *      position or a zone (the one time is the pinned end of the run).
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

// Who asked: the queue after new positions, the Process button, or a person at
// the command line.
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

    // No run produces this any more; kept so a summary stored before the time
    // budget was removed still loads.
    Stopped = 2,
    Skipped = 3,
    Failed = 4,
}

public sealed record ProcessStepSummary(
    string Name,
    ProcessStepStatus Status,
    string Message,
    IReadOnlyDictionary<string, int> Counts
)
{
    // The passage log step: the newest GPS fix time the run read up to (a
    // time, never a position).
    public DateTimeOffset? ProcessedUpTo { get; init; }
}

public sealed record ProcessRunSummary(
    ProcessRunStatus Status,
    DateTimeOffset StartedAt,
    DateTimeOffset FinishedAt,
    string Message,
    IReadOnlyList<ProcessStepSummary> Steps
)
{
    // The lease renewals of the run and the longest time between two of them
    // (milliseconds), kept to tune the lease; never in an API answer.
    public int Renewals { get; init; }

    public long LongestRenewalGapMs { get; init; }

    // Set by the runner: this run was a Reprocess (the handler aborts a failed
    // one and never retries it).
    public bool Reprocess { get; init; }

    // The newest GPS fix time the passage log step read up to, or null.
    public DateTimeOffset? ProcessedUpTo =>
        Steps.Count > 0 ? Steps[0].ProcessedUpTo : null;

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

// A Reprocess that failed and was aborted: a short plain message (no positions,
// no stack trace), who asked and when. Shown once to the Owner, then
// acknowledged and cleared.
public sealed record ReprocessFailure(
    string Message,
    string? RequestedBy,
    DateTimeOffset At
);

// Who holds the lock while the record is Running: a processing run, or an
// edit (a hide, a Stay kind, a setting a run reads).
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum LockHolderKind
{
    Run = 1,
    Edit = 2,
}

public sealed record TrackingRun(string VesselId, ProcessRunState State)
{
    public const string DocumentType = "tracking-run";

    public DateTimeOffset? StartedAt { get; init; }

    public DateTimeOffset? FinishedAt { get; init; }

    // While Running: when another request may take the lock over. The holder
    // renews it after every successful operation (ProcessOptions.Lease).
    public DateTimeOffset? LeaseUntil { get; init; }

    // While Running: who holds the lock, so only the holder renews or
    // releases it.
    public string? HolderId { get; init; }

    public LockHolderKind HolderKind { get; init; } = LockHolderKind.Run;

    public string? Actor { get; init; }

    public ProcessRunSource? Source { get; init; }

    public bool Requested { get; init; }

    public DateTimeOffset? RequestedAt { get; init; }

    // New GPS fixes arrived (or a run stopped part way), so the passage log has
    // work; what exactly is unprocessed is derived from the data, never kept
    // here.
    public bool PositionsPending { get; init; }

    // A recount of the lifetime stats is still owed (a Stay kind changed, or a
    // run stopped before the stats step).
    public bool StatsPending { get; init; }

    // GPS fixes written that are older than the newest stored segment: ordinary
    // processing does not reprocess them, only a Reprocess does.
    public int LateGpsFixes { get; init; }

    // A button press has its own queued message (it runs at once, not after the
    // batching delay); this says one is waiting, so two presses send one.
    public bool PressRequested { get; init; }

    // The Owner's Reprocess press, kept here and not on the queue message (which
    // carries only the vessel). Cleared when the Reprocess ends, finished or
    // failed: a failed one is aborted, never retried.
    public bool ReprocessRequested { get; init; }

    public ReprocessFailure? ReprocessFailure { get; init; }

    // The Owner's answer to the hidden-loss warning, given with that press.
    public bool ReprocessConfirmHidden { get; init; }

    // Who pressed the button, so the queued run is audited as that Owner; null
    // when nobody pressed it.
    public string? RequestedBy { get; init; }

    public ProcessRunSummary? LastSummary { get; init; }

    public static string IdOf(string vesselId) => $"{DocumentType}:{vesselId}";
}

// One step run by hand under the run lock; Run is the work, and its processor
// writes the audit entry.
public sealed record HandStep<T>(
    string VesselId,
    ProcessRunRequest Request,
    Func<IRunLease, CancellationToken, Task<Result<T>>> Run
)
{
    // What the step covers when it succeeds: the passage log or the stats
    // recount.
    public ProcessSteps Steps { get; init; } = ProcessSteps.PassageLog;

    // A Reprocess's count of GPS fixes that arrived while it ran (see
    // SegmentsRun.LateDuringRun).
    public Func<T, int>? LateDuringRun { get; init; }
}

// The steps a run does: a Stay kind change needs only the stats; new GPS fixes
// need the passage log (what is unprocessed) and then the stats.
[Flags]
public enum ProcessSteps
{
    None = 0,
    PassageLog = 1,
    Stats = 2,
    Both = PassageLog | Stats,
}

public sealed class ProcessRunRequest(string actor, ProcessRunSource source)
{
    public string Actor { get; } =
        actor ?? throw new ArgumentNullException(nameof(actor));

    public ProcessRunSource Source { get; } = source;

    // Passed to the first step only; the queue can never ask for it.
    public bool Reprocess { get; init; }

    // The reprocess may make hidden passages without a matching Leg visible
    // again; without this the first step refuses it.
    public bool ConfirmHiddenLoss { get; init; }

    // The queue handler clears the "requested" flag in the same write that
    // takes the lock.
    public bool ClearRequested { get; init; }

    // The queue handler: the lock-taking write reads the Owner's Reprocess
    // request from the record, so a press landing during the handoff is never
    // lost or doubled.
    public bool TakeReprocessFromRecord { get; init; }
}
