/*
 * Module Name
 *
 *      ProcessRunner.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-processing.md section 3.5
 *      docs/architecture/common/security.md section 1
 *      docs/architecture/tracking/gps-fix-privacy.md section 9
 *      docs/architecture/common/time-and-dates.md section 1
 *
 * Abstract
 *
 *      Runs the two processing steps for a vessel in order: the passage log,
 *      the lifetime stats. One run at a time per vessel (a lock with a lease in
 *      the run record), a time budget checked between steps and through the
 *      steps' cancellation token, one audit entry written before anything else,
 *      and a summary of counts and plain words (never a position, a time in the
 *      log or a zone). Only the queue handler (and the command line, through
 *      RunHandStepAsync) calls this; the Process buttons queue a request
 *      instead.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NashaLib.Common;
using NashaLib.Settings;

namespace NashaLib.Tracking;

public sealed class ProcessRunner(
    IProcessRunStore store,
    PassageLogProcessor passageLog,
    LifetimeStatsProcessor lifetimeStats,
    BoatTimeZoneDeriver boatTimeZone,
    IAuditLog auditLog,
    IOptionsMonitor<ProcessOptions> options,
    TimeProvider timeProvider,
    ILogger<ProcessRunner>? logger = null
)
{
    public const string SystemActor = "system";

    public const string PassageLogStep = "Passage log";

    public const string LifetimeStatsStep = "Lifetime stats";

    public const string StoppedMessage =
        "Stopped part way: the time budget ran out, after writing what was finished. The rest is still to process.";

    public const string NoPositionsMessage =
        "There are no stored positions yet, so there is nothing to process.";

    // The attempts to take the lock when the record keeps changing under us
    // (GPS fixes arriving set the flag).
    [FixedLimit(
        FixedLimitArea.Processing,
        "Tries to take the run lock when the record keeps changing",
        "attempts"
    )]
    private const int LockAttempts = 3;

    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger.Instance;

    public async Task<Result<ProcessRunSummary>> RunAsync(
        string vesselId,
        ProcessRunRequest request,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Vessels.IsKnown(vesselId))
        {
            return Error.NotFound("There is no such vessel.");
        }

        // A caller never asks the queue source for a rebuild; the queue takes
        // an Owner's request from the run record (TakeRebuildFromRecord).
        if (request.Rebuild && request.Source == ProcessRunSource.Queue)
        {
            return Error.Validation(
                "A rebuild can't be requested from the queue."
            );
        }

        ProcessOptions settingsOptions = options.CurrentValue;
        DateTimeOffset startedAt = Trim(timeProvider.GetUtcNow());
        Result<RunLease> acquired = await AcquireAsync(
            vesselId,
            request,
            null,
            settingsOptions,
            startedAt,
            cancellationToken
        );
        if (acquired.IsFailure)
        {
            return acquired.Error;
        }

        RunLease lease = acquired.Value;
        request = lease.Request;
        ProcessRunSummary summary;
        try
        {
            // The audit entry comes first. If it can't be written nothing has
            // been processed, and the lock is released below.
            await AppendAuditAsync(
                vesselId,
                request,
                startedAt,
                StepFields(lease.Steps),
                cancellationToken
            );
            summary = await RunStepsAsync(
                vesselId,
                request,
                lease,
                startedAt,
                settingsOptions,
                cancellationToken
            );
        }
        catch (Exception failure)
            when (failure is not OperationCanceledException)
        {
            _logger.LogError(
                failure,
                "A processing run failed for {Vessel}",
                vesselId
            );
            if (lease.Rebuild)
            {
                // A failed Rebuild is aborted at once and the queue's retries
                // run it as an incremental run, so the alert is raised here.
                _logger.LogError(
                    "ProcessRequestPoisoned: the Rebuild for {Vessel} failed with an error and is aborted",
                    vesselId
                );
            }
            await ReleaseAsync(
                vesselId,
                startedAt,
                FailedSummary(
                    startedAt,
                    "The run stopped on an error; see the log."
                ),
                lease,
                ProcessSteps.None,
                CancellationToken.None
            );
            throw;
        }
        catch (OperationCanceledException)
        {
            await ReleaseAsync(
                vesselId,
                startedAt,
                FailedSummary(startedAt, "The run was cancelled."),
                lease,
                ProcessSteps.None,
                CancellationToken.None
            );
            throw;
        }

        summary = summary with { Rebuild = request.Rebuild };
        await ReleaseAsync(
            vesselId,
            startedAt,
            summary,
            lease,
            StepsDone(summary),
            cancellationToken
        );
        _logger.LogInformation(
            "Processing run for {Vessel}: {Status} (source {Source}, failed step {FailedStep})",
            vesselId,
            summary.Status,
            request.Source,
            summary.FailedStep
        );
        return summary;
    }

    // How many hidden passages, hidden Stays and Owner-set Stay kinds a rebuild
    // would lose (their id is gone). A dry run: nothing is stored.
    public async Task<Result<OwnerChoiceLoss>> PreviewHiddenLossAsync(
        string vesselId,
        CancellationToken cancellationToken
    )
    {
        Result<SegmentsRun> dry = await passageLog.RunAsync(
            new SegmentRunRequest(vesselId) { Rebuild = true },
            cancellationToken
        );
        return dry.IsFailure ? dry.Error : dry.Value.Loss;
    }

    // The runner says Conflict for a held lock (the queue puts the message back
    // on it); a caller that answers a person says Busy with the same words (409
    // on the wire, not the ETag mismatch's 412).
    public static Error AsBusy(Error error)
    {
        ArgumentNullException.ThrowIfNull(error);

        return error.Kind == ErrorKind.Conflict
            ? Error.Busy(error.Message)
            : error;
    }

    // A hand run of one step (NashaApp tracking process, stats --apply): the
    // same lock and lease as a full run, held for that step only.
    public async Task<Result<T>> RunHandStepAsync<T>(
        HandStep<T> step,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(step);
        if (!Vessels.IsKnown(step.VesselId))
        {
            return Error.NotFound("There is no such vessel.");
        }

        DateTimeOffset startedAt = Trim(timeProvider.GetUtcNow());
        Result<RunLease> acquired = await AcquireAsync(
            step.VesselId,
            step.Request,
            step.Steps,
            options.CurrentValue,
            startedAt,
            cancellationToken
        );
        if (acquired.IsFailure)
        {
            return AsBusy(acquired.Error);
        }

        ProcessSteps done = ProcessSteps.None;
        try
        {
            // The step's processor writes its own audit entry, with the person
            // and `source:cli`; there is no second one here.
            Result<T> ran = await step.Run(cancellationToken);
            done =
                ran.IsSuccess && (step.IsComplete?.Invoke(ran.Value) ?? true)
                    ? step.Steps
                    : ProcessSteps.None;
            return ran;
        }
        finally
        {
            // Every path, including a failure and a cancellation; the last
            // summary of a full run stays as it was.
            await ReleaseAsync(
                step.VesselId,
                startedAt,
                null,
                acquired.Value,
                done,
                CancellationToken.None
            );
        }
    }

    // When a hand run should stop between chunks: the same budget and margin as
    // the queue's.
    public DateTimeOffset StopAtFromNow() =>
        timeProvider.GetUtcNow()
        + options.CurrentValue.RunBudget
        - options.CurrentValue.QueueStopMargin;

    // What a run took when it got the lock: the steps it will do, whether it is
    // a rebuild, and the late GPS fixes counted when it started.
    private sealed record RunLease(
        ProcessSteps Steps,
        bool Rebuild,
        int LateAtStart,
        ProcessRunRequest Request
    );

    private async Task<Result<RunLease>> AcquireAsync(
        string vesselId,
        ProcessRunRequest asked,
        ProcessSteps? handSteps,
        ProcessOptions settingsOptions,
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        for (int attemptIdx = 0; attemptIdx < LockAttempts; attemptIdx++)
        {
            Result<StoredRun?> read = await store.GetAsync(
                vesselId,
                cancellationToken
            );
            if (read.IsFailure)
            {
                return read.Error;
            }

            TrackingRun run = read.Value?.Run
                ?? new TrackingRun(vesselId, ProcessRunState.Idle);
            if (
                run.State == ProcessRunState.Running
                && run.LeaseUntil is { } until
                && until > now
            )
            {
                return Error.Conflict(
                    "Processing is already running for this vessel. Try again in a few minutes."
                );
            }

            bool takeover = run.State == ProcessRunState.Running;

            // The Owner's Rebuild press rides on the record (not the message):
            // its actor and hidden-loss answer are the ones stored with that
            // press.
            ProcessRunRequest request =
                asked.TakeRebuildFromRecord && run.RebuildRequested
                    ? new ProcessRunRequest(
                        run.RequestedBy ?? ProcessRunner.SystemActor,
                        asked.Source
                    )
                    {
                        Rebuild = true,
                        ConfirmHiddenLoss = run.RebuildConfirmHidden,
                        ClearRequested = asked.ClearRequested,
                    }
                    : asked;
            RunLease lease = LeaseFor(request, handSteps, run, takeover);
            TrackingRun taken = run with
            {
                PositionsPending =
                    !lease.Steps.HasFlag(ProcessSteps.PassageLog)
                    && run.PositionsPending,
                StatsPending =
                    !lease.Steps.HasFlag(ProcessSteps.Stats)
                    && run.StatsPending,
                State = ProcessRunState.Running,
                StartedAt = now,
                FinishedAt = null,
                LeaseUntil = now + settingsOptions.RunLease,
                Actor = request.Actor,
                Source = request.Source,
                Requested = !request.ClearRequested && run.Requested,
                PressRequested = !request.ClearRequested && run.PressRequested,
                RequestedAt = request.ClearRequested ? null : run.RequestedAt,
            };
            Result<bool> written = await store.TryWriteAsync(
                vesselId,
                taken,
                read.Value?.ETag,
                cancellationToken
            );
            if (written.IsFailure)
            {
                return written.Error;
            }

            if (!written.Value)
            {
                continue;
            }

            if (takeover)
            {
                _logger.LogWarning(
                    "A processing run for {Vessel} took over an expired lease",
                    vesselId
                );
                await auditLog.AppendAsync(
                    new AuditEntry(
                        now,
                        request.Actor,
                        vesselId,
                        AuditActions.TrackingProcessTakeover,
                        TrackingRun.DocumentType,
                        TrackingRun.IdOf(vesselId),
                        ["lease"]
                    ),
                    cancellationToken
                );
            }

            return lease;
        }

        return Error.Conflict(
            "Processing is busy for this vessel. Try again in a few minutes."
        );
    }

    // A hand step does what it says; the button, a rebuild and a queue run with
    // positions pending do both steps; a queue run with only a recount owed
    // does the stats alone. A run an earlier crash left Running did not finish
    // its passage log, so its taker does it.
    private static RunLease LeaseFor(
        ProcessRunRequest request,
        ProcessSteps? handSteps,
        TrackingRun run,
        bool takeover
    )
    {
        ProcessSteps steps = handSteps
            ?? (
                request.Rebuild
                || request.Source != ProcessRunSource.Queue
                || run.PositionsPending
                || takeover
                    ? ProcessSteps.Both
                    : ProcessSteps.Stats
            );
        return new RunLease(steps, request.Rebuild, run.LateGpsFixes, request);
    }

    private static string[] StepFields(ProcessSteps steps) =>
        steps switch
        {
            ProcessSteps.Stats => ["lifetimeStats"],
            _ => ["passageLog", "lifetimeStats"],
        };

    private static ProcessSteps StepsDone(ProcessRunSummary summary)
    {
        ProcessSteps done = ProcessSteps.None;
        foreach (
            ProcessStepSummary step in summary.Steps.Where(step =>
                step.Status
                    is ProcessStepStatus.Done
                        or ProcessStepStatus.Skipped
            )
        )
        {
            done |=
                step.Name == PassageLogStep
                    ? ProcessSteps.PassageLog
                    : ProcessSteps.Stats;
        }

        return done;
    }

    private async Task AppendAuditAsync(
        string vesselId,
        ProcessRunRequest request,
        DateTimeOffset now,
        string[] stepFields,
        CancellationToken cancellationToken
    )
    {
        List<string> fields =
        [
            $"source:{request.Source.ToString().ToLowerInvariant()}",
            .. stepFields,
        ];
        if (request.Rebuild)
        {
            await auditLog.AppendAsync(
                new AuditEntry(
                    now,
                    request.Actor,
                    vesselId,
                    AuditActions.TrackingProcessRebuild,
                    TrackingRun.DocumentType,
                    TrackingRun.IdOf(vesselId),
                    ["rebuild", .. fields]
                ),
                cancellationToken
            );
        }

        await auditLog.AppendAsync(
            new AuditEntry(
                now,
                request.Actor,
                vesselId,
                AuditActions.TrackingProcessRun,
                TrackingRun.DocumentType,
                TrackingRun.IdOf(vesselId),
                fields
            ),
            cancellationToken
        );
    }

    private async Task<ProcessRunSummary> RunStepsAsync(
        string vesselId,
        ProcessRunRequest request,
        RunLease lease,
        DateTimeOffset startedAt,
        ProcessOptions processOptions,
        CancellationToken cancellationToken
    )
    {
        DateTimeOffset deadline = startedAt + processOptions.RunBudget;
        List<ProcessStepSummary> steps = new();
        bool noGpsFixes = false;
        RunProgress progress = new();

        // The loop stops between chunks a margin before the budget; a rebuild
        // cannot stop part way.
        DateTimeOffset? stopAt = request.Rebuild
            ? null
            : deadline - processOptions.QueueStopMargin;

        // Step 1: only a stats recount skips it, so a failing passage log can
        // never block one.
        (ProcessStepSummary Step, bool Stopped) first = !lease.Steps.HasFlag(
            ProcessSteps.PassageLog
        )
            ? (
                new ProcessStepSummary(
                    PassageLogStep,
                    ProcessStepStatus.Skipped,
                    "Not needed: only the lifetime stats were asked for.",
                    Counts()
                ),
                false
            )
            : await StepAsync(
                PassageLogStep,
                deadline,
                cancellationToken,
                async stepToken =>
                {
                    // Every trigger processes what is unprocessed, in chunks; only
                    // a rebuild reads everything.
                    Result<SegmentsRun> ran;
                    try
                    {
                        ran = await passageLog.RunAsync(
                            new SegmentRunRequest(vesselId)
                            {
                                Apply = true,
                                Rebuild = request.Rebuild,
                                ConfirmHiddenLoss = request.ConfirmHiddenLoss,
                                StopAt = stopAt,
                                Progress = progress,
                            },
                            stepToken
                        );
                    }
                    catch (OperationCanceledException)
                        when (!cancellationToken.IsCancellationRequested
                            && progress.ChunksDone == 0
                            && !request.Rebuild
                        )
                    {
                        // Not one chunk fitted in the whole budget: stopping and
                        // requeuing would repeat forever, so it fails and the queue
                        // retries and then poisons it.
                        return Failed(
                            PassageLogStep,
                            "One chunk of GPS fixes took longer than the whole time budget; no chunk was finished."
                        );
                    }

                    if (ran.IsFailure)
                    {
                        return Failed(PassageLogStep, ran.Error.Message);
                    }

                    LegStaySplit split = ran.Value.Split;
                    IReadOnlyDictionary<string, int> counts = Counts(
                        ("gpsFixesRead", split.GpsFixesRead),
                        ("legs", split.Legs),
                        ("stays", split.Stays),
                        ("gaps", split.Gaps),
                        ("created", ran.Value.Written.Created),
                        ("updated", ran.Value.Written.Updated),
                        ("removed", ran.Value.Removed),
                        ("hiddenKept", ran.Value.HiddenKept),
                        ("hiddenLost", ran.Value.HiddenLost),
                        ("hiddenStaysKept", ran.Value.HiddenStaysKept),
                        ("hiddenStaysLost", ran.Value.HiddenStaysLost),
                        ("stayKindsKept", ran.Value.StayKindsKept),
                        ("stayKindsLost", ran.Value.StayKindsLost),
                        ("chunks", ran.Value.Chunks)
                    );
                    noGpsFixes = ran.Value.NoGpsFixes;
                    if (ran.Value.Stopped)
                    {
                        // NotRun: the step is not finished, so its work stays owed
                        // and the caller queues or asks for the rest.
                        return new ProcessStepSummary(
                            PassageLogStep,
                            ProcessStepStatus.NotRun,
                            StoppedMessage,
                            counts
                        );
                    }

                    // One lookup per finished run, from the last GPS fix it
                    // handled; a run with nothing new has none and writes nothing.
                    if (
                        ran.Value is
                        {
                            Applied: true,
                            NothingToProcess: false,
                            LastGpsFix: { } lastGpsFix
                        }
                    )
                    {
                        Result<bool> zone = await boatTimeZone.DeriveAsync(
                            vesselId,
                            lastGpsFix,
                            stepToken
                        );
                        if (zone.IsFailure)
                        {
                            return Failed(
                                PassageLogStep,
                                "The boat time zone could not be stored: "
                                    + zone.Error.Message
                            );
                        }
                    }

                    return new ProcessStepSummary(
                        PassageLogStep,
                        ProcessStepStatus.Done,
                        ran.Value.NothingToProcess
                            ? "Nothing to process."
                            : "Legs and stays are up to date.",
                        counts
                    );
                }
            );
        steps.Add(first.Step);
        if (first.Stopped)
        {
            return Finish(startedAt, steps, stopped: true);
        }

        if (first.Step.Status == ProcessStepStatus.Failed)
        {
            return Finish(startedAt, steps, stopped: false);
        }

        if (noGpsFixes)
        {
            steps.Add(
                new ProcessStepSummary(
                    LifetimeStatsStep,
                    ProcessStepStatus.NotRun,
                    NoPositionsMessage,
                    Counts()
                )
            );
            return new ProcessRunSummary(
                ProcessRunStatus.Skipped,
                startedAt,
                Trim(timeProvider.GetUtcNow()),
                NoPositionsMessage,
                steps
            );
        }

        // Step 2 reads only the stored segments.
        (ProcessStepSummary Step, bool Stopped) second = await StepAsync(
            LifetimeStatsStep,
            deadline,
            cancellationToken,
            async stepToken =>
            {
                Result<LifetimeStatsRun> ran = await lifetimeStats.RunAsync(
                    new LifetimeStatsRunRequest(vesselId, request.Actor)
                    {
                        Apply = true,
                        WithFreshness = false,
                    },
                    stepToken
                );
                if (ran.IsFailure)
                {
                    return Failed(LifetimeStatsStep, ran.Error.Message);
                }

                IReadOnlyDictionary<string, int> counts = Counts(
                    ("legsRead", ran.Value.LegsRead),
                    ("written", 1),
                    ("changed", ran.Value.Changed ? 1 : 0)
                );
                return new ProcessStepSummary(
                    LifetimeStatsStep,
                    ProcessStepStatus.Done,
                    "Lifetime stats are up to date.",
                    counts
                );
            }
        );
        steps.Add(second.Step);
        return Finish(startedAt, steps, second.Stopped);
    }

    // Runs one step under the budget: no step starts after the deadline, and a
    // running step is cancelled when it passes.
    private async Task<(ProcessStepSummary Step, bool Stopped)> StepAsync(
        string name,
        DateTimeOffset deadline,
        CancellationToken cancellationToken,
        Func<CancellationToken, Task<ProcessStepSummary>> step
    )
    {
        TimeSpan remaining = deadline - timeProvider.GetUtcNow();
        if (remaining <= TimeSpan.Zero)
        {
            return (
                new ProcessStepSummary(
                    name,
                    ProcessStepStatus.NotRun,
                    "Not started: the time budget was used up.",
                    Counts()
                ),
                true
            );
        }

        using CancellationTokenSource timer = new(remaining, timeProvider);
        using CancellationTokenSource linked =
            CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                timer.Token
            );
        try
        {
            ProcessStepSummary summary = await step(linked.Token);

            // A step that reports NotRun by itself stopped at its own deadline.
            return (summary, summary.Status == ProcessStepStatus.NotRun);
        }
        catch (OperationCanceledException)
            when (!cancellationToken.IsCancellationRequested)
        {
            return (
                new ProcessStepSummary(
                    name,
                    ProcessStepStatus.NotRun,
                    "Stopped part way: the time budget ran out.",
                    Counts()
                ),
                true
            );
        }
    }

    private ProcessRunSummary Finish(
        DateTimeOffset startedAt,
        List<ProcessStepSummary> steps,
        bool stopped
    )
    {
        DateTimeOffset finishedAt = Trim(timeProvider.GetUtcNow());
        int failed = steps.FindIndex(step =>
            step.Status == ProcessStepStatus.Failed
        );
        if (failed >= 0)
        {
            return new ProcessRunSummary(
                ProcessRunStatus.Failed,
                startedAt,
                finishedAt,
                $"Failed at step {failed + 1} ({steps[failed].Name}): {steps[failed].Message}",
                steps
            );
        }

        if (stopped)
        {
            int done = steps.Count(step =>
                step.Status
                    is ProcessStepStatus.Done
                        or ProcessStepStatus.Skipped
            );
            return new ProcessRunSummary(
                ProcessRunStatus.Stopped,
                startedAt,
                finishedAt,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Stopped after step {done}: the time budget ran out; what is left is still to process."
                ),
                PadSteps(steps)
            );
        }

        ProcessStepSummary? skipped = steps.Find(step =>
            step.Status == ProcessStepStatus.Skipped
        );
        return new ProcessRunSummary(
            ProcessRunStatus.Done,
            startedAt,
            finishedAt,
            skipped is null
                ? "Both steps are done."
                : $"Done. {skipped.Name}: {skipped.Message}",
            steps
        );
    }

    private static List<ProcessStepSummary> PadSteps(
        List<ProcessStepSummary> steps
    )
    {
        string[] names = [PassageLogStep, LifetimeStatsStep];
        List<ProcessStepSummary> padded = new(steps);
        for (int stepIdx = padded.Count; stepIdx < names.Length; stepIdx++)
        {
            padded.Add(
                new ProcessStepSummary(
                    names[stepIdx],
                    ProcessStepStatus.NotRun,
                    "Not started.",
                    Counts()
                )
            );
        }

        return padded;
    }

    // A Rebuild that did not finish its passage log step: the run record says
    // so and the request is gone.
    public static bool RebuildAborted(ProcessRunSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);

        return summary.Rebuild
            && summary.Status
                is ProcessRunStatus.Failed
                    or ProcessRunStatus.Stopped
            && (
                summary.Steps.Count == 0
                || summary.Steps[0].Status
                    is not (ProcessStepStatus.Done or ProcessStepStatus.Skipped)
            );
    }

    // Plain words only: a step's name, never a position, a time in the log or a
    // stack trace.
    public static string FailureWords(ProcessRunSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);

        if (summary.Status == ProcessRunStatus.Stopped)
        {
            return "The rebuild ran out of time.";
        }

        return summary.FailedStep is { } step
                ? string.Create(
                    CultureInfo.InvariantCulture,
                    $"The rebuild failed at step {step} ({summary.Steps[step - 1].Name})."
                )
            : summary.Message is { Length: > 0 } message
            && summary.Steps.Count == 0
                ? message
            : "The rebuild did not finish.";
    }

    private ProcessRunSummary FailedSummary(
        DateTimeOffset startedAt,
        string message
    ) =>
        new(
            ProcessRunStatus.Failed,
            startedAt,
            Trim(timeProvider.GetUtcNow()),
            message,
            []
        );

    // Re-reads so a flag set by arriving GPS fixes during the run is kept; if
    // the lease was taken over meanwhile it isn't ours to release. A step the
    // run planned but did not finish stays owed: PositionsPending or
    // StatsPending is set again. A rebuild that finished clears the late
    // GPS fixes it counted at its start.
    private async Task ReleaseAsync(
        string vesselId,
        DateTimeOffset startedAt,
        ProcessRunSummary? summary,
        RunLease lease,
        ProcessSteps done,
        CancellationToken cancellationToken
    )
    {
        ProcessSteps planned = lease.Steps;
        for (int attemptIdx = 0; attemptIdx < LockAttempts; attemptIdx++)
        {
            Result<StoredRun?> read = await store.GetAsync(
                vesselId,
                cancellationToken
            );
            if (read.IsFailure || read.Value is not { } stored)
            {
                _logger.LogError(
                    "The run record of {Vessel} couldn't be read to release the lock",
                    vesselId
                );
                return;
            }

            if (
                stored.Run.State != ProcessRunState.Running
                || stored.Run.StartedAt != startedAt
            )
            {
                _logger.LogWarning(
                    "The lock of {Vessel} is no longer ours; leaving the record alone",
                    vesselId
                );
                return;
            }

            TrackingRun idle = stored.Run with
            {
                State = ProcessRunState.Idle,
                FinishedAt = Trim(timeProvider.GetUtcNow()),
                LeaseUntil = null,
                LastSummary = summary ?? stored.Run.LastSummary,
            };
            if (
                planned.HasFlag(ProcessSteps.PassageLog)
                && !done.HasFlag(ProcessSteps.PassageLog)
            )
            {
                idle = idle with { PositionsPending = true };
            }

            if (lease.Rebuild && done.HasFlag(ProcessSteps.PassageLog))
            {
                idle = idle with
                {
                    LateGpsFixes = Math.Max(
                        0,
                        stored.Run.LateGpsFixes - lease.LateAtStart
                    ),
                };
            }

            // The Rebuild request ends with the run: finished, or (a queue run
            // only, which has a summary) failed and aborted, never left owed.
            if (
                lease.Rebuild
                && (
                    done.HasFlag(ProcessSteps.PassageLog) || summary is not null
                )
            )
            {
                idle = idle with
                {
                    RebuildRequested = false,
                    RebuildConfirmHidden = false,
                    RequestedBy = null,
                };
                if (
                    !done.HasFlag(ProcessSteps.PassageLog)
                    && summary is not null
                )
                {
                    idle = idle with
                    {
                        RebuildFailure = new RebuildFailure(
                            FailureWords(summary),
                            stored.Run.RequestedBy ?? lease.Request.Actor,
                            Trim(timeProvider.GetUtcNow())
                        ),
                    };
                }
            }

            if (
                planned.HasFlag(ProcessSteps.Stats)
                && !done.HasFlag(ProcessSteps.Stats)
            )
            {
                idle = idle with { StatsPending = true };
            }

            Result<bool> written = await store.TryWriteAsync(
                vesselId,
                idle,
                stored.ETag,
                cancellationToken
            );
            if (written.IsSuccess && written.Value)
            {
                return;
            }
        }

        _logger.LogError(
            "The lock of {Vessel} couldn't be released; the lease will expire",
            vesselId
        );
    }

    private static ProcessStepSummary Failed(string name, string message) =>
        new(name, ProcessStepStatus.Failed, message, Counts());

    private static IReadOnlyDictionary<string, int> Counts(
        params (string Name, int Value)[] counts
    )
    {
        Dictionary<string, int> map = new(StringComparer.Ordinal);
        foreach ((string? name, int value) in counts)
        {
            map[name] = value;
        }

        return map;
    }

    private static DateTimeOffset Trim(DateTimeOffset value) =>
        StoredInstant.FromEpochMilliseconds(
            StoredInstant.ToEpochMilliseconds(value)
        );
}
