/*
 * Module Name
 *
 *      ProcessRunner.cs
 *
 * Abstract
 *
 *      Runs the three processing steps for a vessel in order: the passage log, the public passages, the lifetime stats. One
 *      run at a time per vessel (a lock with a lease in the run record), a time budget checked between steps and through
 *      the steps' cancellation token, one audit entry written before anything else, and a summary of counts and plain
 *      words (never a position, a time in the log or a zone). The queue handler and the Process button both call this.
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
    PublicPassagesProcessor publicPassages,
    LifetimeStatsProcessor lifetimeStats,
    ISettingsReader settings,
    IAuditLog auditLog,
    IOptionsMonitor<ProcessOptions> options,
    IOptionsMonitor<PublicTrackingOptions> publicOptions,
    TimeProvider timeProvider,
    ILogger<ProcessRunner>? logger = null)
{
    public const string SystemActor = "system";

    public const string PassageLogStep = "Passage log";

    public const string PublicPassagesStep = "Public passages";

    public const string LifetimeStatsStep = "Lifetime stats";

    public const string NoZonesMessage = "Skipped: no privacy zone is set, so nothing is published. Add a zone in the settings and process again.";

    public const string NoPositionsMessage = "There are no stored positions yet, so there is nothing to process.";

    // The attempts to take the lock when the record keeps changing under us (GPS fixes arriving set the flag).
    [FixedLimit(FixedLimitArea.Processing, "Tries to take the run lock when the record keeps changing", "attempts")]
    private const int LockAttempts = 3;

    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger.Instance;

    public async Task<Result<ProcessRunSummary>> RunAsync(string vesselId, ProcessRunRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Vessels.IsKnown(vesselId))
        {
            return Error.NotFound("There is no such vessel.");
        }

        // Only the Process button may rebuild; a queue message never asks for it.
        if (request.Rebuild && request.Source == ProcessRunSource.Queue)
        {
            return Error.Validation("A rebuild can't be requested from the queue.");
        }

        ProcessOptions settingsOptions = options.CurrentValue;
        DateTimeOffset startedAt = Trim(timeProvider.GetUtcNow());
        Result lease = await AcquireAsync(vesselId, request, settingsOptions, startedAt, cancellationToken);
        if (lease.IsFailure)
        {
            return lease.Error;
        }

        ProcessRunSummary summary;
        try
        {
            // X4: the audit entry comes first. If it can't be written nothing has been processed, and the lock is released below.
            await AppendAuditAsync(vesselId, request, startedAt, cancellationToken);
            summary = await RunStepsAsync(vesselId, request, startedAt, settingsOptions.RunBudget, cancellationToken);
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            _logger.LogError(failure, "A processing run failed for {Vessel}", vesselId);
            await ReleaseAsync(vesselId, startedAt, FailedSummary(startedAt, "The run stopped on an error; see the log."), CancellationToken.None);
            throw;
        }
        catch (OperationCanceledException)
        {
            await ReleaseAsync(vesselId, startedAt, FailedSummary(startedAt, "The run was cancelled."), CancellationToken.None);
            throw;
        }

        await ReleaseAsync(vesselId, startedAt, summary, cancellationToken);
        _logger.LogInformation(
            "Processing run for {Vessel}: {Status} (source {Source}, failed step {FailedStep})",
            vesselId,
            summary.Status,
            request.Source,
            summary.FailedStep);
        return summary;
    }

    // S5: how many hidden passages a rebuild would make visible again (their Leg id is gone). A dry run: nothing is read for write or stored.
    public async Task<Result<int>> PreviewHiddenLossAsync(string vesselId, CancellationToken cancellationToken)
    {
        Result<SegmentsRun> dry = await passageLog.RunAsync(new SegmentRunRequest(vesselId) { Rebuild = true }, cancellationToken);
        return dry.IsFailure ? dry.Error : dry.Value.HiddenLost;
    }

    // A hand run of one step (NashaApp tracking process, public, stats --apply): the same lock and lease as a full run, held for that step only.
    public async Task<Result<T>> RunHandStepAsync<T>(HandStep<T> step, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(step);
        if (!Vessels.IsKnown(step.VesselId))
        {
            return Error.NotFound("There is no such vessel.");
        }

        DateTimeOffset startedAt = Trim(timeProvider.GetUtcNow());
        Result lease = await AcquireAsync(step.VesselId, step.Request, options.CurrentValue, startedAt, cancellationToken);
        if (lease.IsFailure)
        {
            // Same words and kind as the Process button's refusal.
            return lease.Error.Kind == ErrorKind.Conflict ? Error.Busy(lease.Error.Message) : lease.Error;
        }

        try
        {
            // X4: the audit entry comes first, as in a full run.
            await AppendAuditAsync(step.VesselId, step.Request, startedAt, [step.Field], cancellationToken);
            return await step.Run(cancellationToken);
        }
        finally
        {
            // Every path, including a failure and a cancellation; the last summary of a full run stays as it was.
            await ReleaseAsync(step.VesselId, startedAt, null, CancellationToken.None);
        }
    }

    private async Task<Result> AcquireAsync(
        string vesselId, ProcessRunRequest request, ProcessOptions settingsOptions, DateTimeOffset now, CancellationToken cancellationToken)
    {
        for (int attemptIdx = 0; attemptIdx < LockAttempts; attemptIdx++)
        {
            Result<StoredRun?> read = await store.GetAsync(vesselId, cancellationToken);
            if (read.IsFailure)
            {
                return read.Error;
            }

            TrackingRun run = read.Value?.Run ?? new TrackingRun(vesselId, ProcessRunState.Idle);
            if (run.State == ProcessRunState.Running && run.LeaseUntil is { } until && until > now)
            {
                return Error.Conflict("Processing is already running for this vessel. Try again in a few minutes.");
            }

            bool takeover = run.State == ProcessRunState.Running;
            TrackingRun taken = run with
            {
                State = ProcessRunState.Running,
                StartedAt = now,
                FinishedAt = null,
                LeaseUntil = now + settingsOptions.RunLease,
                Actor = request.Actor,
                Source = request.Source,
                Requested = !request.ClearRequested && run.Requested,
                RequestedAt = request.ClearRequested ? null : run.RequestedAt,
            };
            Result<bool> written = await store.TryWriteAsync(vesselId, taken, read.Value?.ETag, cancellationToken);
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
                _logger.LogWarning("A processing run for {Vessel} took over an expired lease", vesselId);
                await auditLog.AppendAsync(
                    new AuditEntry(now, request.Actor, vesselId, AuditActions.TrackingProcessTakeover, TrackingRun.DocumentType, TrackingRun.IdOf(vesselId), ["lease"]),
                    cancellationToken);
            }

            return Result.Success();
        }

        return Error.Conflict("Processing is busy for this vessel. Try again in a few minutes.");
    }

    private Task AppendAuditAsync(string vesselId, ProcessRunRequest request, DateTimeOffset now, CancellationToken cancellationToken) =>
        AppendAuditAsync(vesselId, request, now, ["passageLog", "publicPassages", "lifetimeStats"], cancellationToken);

    private async Task AppendAuditAsync(string vesselId, ProcessRunRequest request, DateTimeOffset now, string[] stepFields, CancellationToken cancellationToken)
    {
        List<string> fields = [$"source:{request.Source.ToString().ToLowerInvariant()}", .. stepFields];
        if (request.Rebuild)
        {
            await auditLog.AppendAsync(
                new AuditEntry(now, request.Actor, vesselId, AuditActions.TrackingProcessRebuild, TrackingRun.DocumentType, TrackingRun.IdOf(vesselId), ["rebuild", .. fields]),
                cancellationToken);
        }

        await auditLog.AppendAsync(
            new AuditEntry(now, request.Actor, vesselId, AuditActions.TrackingProcessRun, TrackingRun.DocumentType, TrackingRun.IdOf(vesselId), fields),
            cancellationToken);
    }

    private async Task<ProcessRunSummary> RunStepsAsync(
        string vesselId, ProcessRunRequest request, DateTimeOffset startedAt, TimeSpan budget, CancellationToken cancellationToken)
    {
        DateTimeOffset deadline = startedAt + budget;
        List<ProcessStepSummary> steps = new();

        // Step 1
        (ProcessStepSummary Step, bool Stopped) first = await StepAsync(
            PassageLogStep,
            deadline,
            cancellationToken,
            async stepToken =>
            {
                Result<SegmentsRun> ran = await passageLog.RunAsync(new SegmentRunRequest(vesselId) { Apply = true, Rebuild = request.Rebuild, ConfirmHiddenLoss = request.ConfirmHiddenLoss }, stepToken);
                if (ran.IsFailure)
                {
                    return Failed(PassageLogStep, ran.Error.Message);
                }

                LegStaySplit split = ran.Value.Split;
                IReadOnlyDictionary<string, int> counts = Counts(
                    ("gpsFixesRead", split.GpsFixesRead), ("legs", split.Legs), ("stays", split.Stays), ("gaps", split.Gaps),
                    ("created", ran.Value.Written.Created), ("updated", ran.Value.Written.Updated), ("removed", ran.Value.Removed),
                    ("hiddenKept", ran.Value.HiddenKept), ("hiddenLost", ran.Value.HiddenLost));
                return new ProcessStepSummary(PassageLogStep, ProcessStepStatus.Done, "Legs and stays are up to date.", counts);
            });
        steps.Add(first.Step);
        if (first.Stopped)
        {
            return Finish(startedAt, steps, stopped: true);
        }

        if (first.Step.Status == ProcessStepStatus.Failed)
        {
            return Finish(startedAt, steps, stopped: false);
        }

        if (first.Step.Counts.GetValueOrDefault("gpsFixesRead") == 0)
        {
            steps.Add(new ProcessStepSummary(PublicPassagesStep, ProcessStepStatus.NotRun, NoPositionsMessage, Counts()));
            steps.Add(new ProcessStepSummary(LifetimeStatsStep, ProcessStepStatus.NotRun, NoPositionsMessage, Counts()));
            return new ProcessRunSummary(ProcessRunStatus.Skipped, startedAt, Trim(timeProvider.GetUtcNow()), NoPositionsMessage, steps);
        }

        // Step 2
        (ProcessStepSummary Step, bool Stopped) second = await StepAsync(
            PublicPassagesStep,
            deadline,
            cancellationToken,
            async stepToken =>
            {
                // The zones and delay come from the stored settings, so reload them first; a store that can't be read stops the run. Rules off (delay 0) needs no zone.
                await settings.RefreshAsync(stepToken);
                if (!publicOptions.CurrentValue.RulesOff && publicOptions.CurrentValue.PrivacyZones.Count == 0)
                {
                    return new ProcessStepSummary(PublicPassagesStep, ProcessStepStatus.Skipped, NoZonesMessage, Counts());
                }

                Result<PublicPassagesRun> ran = await publicPassages.RunAsync(vesselId, new PublicPassagesRunOptions { Apply = true, AllowNoZones = false }, stepToken);
                if (ran.IsFailure)
                {
                    return Failed(PublicPassagesStep, ran.Error.Message);
                }

                PublicPassagesResult found = ran.Value.Counts;
                IReadOnlyDictionary<string, int> counts = Counts(
                    ("gpsFixesRead", ran.Value.GpsFixesRead),
                    ("published", found.Passages.Count),
                    ("withheld", found.WithheldTooRecent + found.WithheldLatest + found.WithheldNearLatestGpsFix),
                    ("hiddenByOwner", found.HiddenByOwner));
                return new ProcessStepSummary(PublicPassagesStep, ProcessStepStatus.Done, "Public passages are up to date.", counts);
            });
        steps.Add(second.Step);
        if (second.Stopped)
        {
            return Finish(startedAt, steps, stopped: true);
        }

        // Step 3 reads only the stored segments, so a skipped or failed public step does not stop it; Finish still reports the failure.
        (ProcessStepSummary Step, bool Stopped) third = await StepAsync(
            LifetimeStatsStep,
            deadline,
            cancellationToken,
            async stepToken =>
            {
                Result<LifetimeStatsRun> ran = await lifetimeStats.RunAsync(vesselId, apply: true, request.Actor, stepToken);
                if (ran.IsFailure)
                {
                    return Failed(LifetimeStatsStep, ran.Error.Message);
                }

                IReadOnlyDictionary<string, int> counts = Counts(("legsRead", ran.Value.LegsRead), ("written", 1), ("changed", ran.Value.Changed ? 1 : 0));
                return new ProcessStepSummary(LifetimeStatsStep, ProcessStepStatus.Done, "Lifetime stats are up to date.", counts);
            });
        steps.Add(third.Step);
        return Finish(startedAt, steps, third.Stopped);
    }

    // Runs one step under the budget: no step starts after the deadline, and a running step is cancelled when it passes.
    private async Task<(ProcessStepSummary Step, bool Stopped)> StepAsync(
        string name, DateTimeOffset deadline, CancellationToken cancellationToken, Func<CancellationToken, Task<ProcessStepSummary>> step)
    {
        TimeSpan remaining = deadline - timeProvider.GetUtcNow();
        if (remaining <= TimeSpan.Zero)
        {
            return (new ProcessStepSummary(name, ProcessStepStatus.NotRun, "Not started: the time budget was used up.", Counts()), true);
        }

        using CancellationTokenSource timer = new(remaining, timeProvider);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timer.Token);
        try
        {
            return (await step(linked.Token), false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return (new ProcessStepSummary(name, ProcessStepStatus.NotRun, "Stopped part way: the time budget ran out.", Counts()), true);
        }
    }

    private ProcessRunSummary Finish(DateTimeOffset startedAt, List<ProcessStepSummary> steps, bool stopped)
    {
        DateTimeOffset finishedAt = Trim(timeProvider.GetUtcNow());
        int failed = steps.FindIndex(step => step.Status == ProcessStepStatus.Failed);
        if (failed >= 0)
        {
            return new ProcessRunSummary(
                ProcessRunStatus.Failed, startedAt, finishedAt, $"Failed at step {failed + 1} ({steps[failed].Name}): {steps[failed].Message}", steps);
        }

        if (stopped)
        {
            int done = steps.Count(step => step.Status is ProcessStepStatus.Done or ProcessStepStatus.Skipped);
            return new ProcessRunSummary(
                ProcessRunStatus.Stopped,
                startedAt,
                finishedAt,
                string.Create(CultureInfo.InvariantCulture, $"Stopped after step {done}; run the rest with NashaApp tracking process, tracking public and tracking stats."),
                PadSteps(steps));
        }

        ProcessStepSummary? skipped = steps.Find(step => step.Status == ProcessStepStatus.Skipped);
        return new ProcessRunSummary(
            ProcessRunStatus.Done, startedAt, finishedAt, skipped is null ? "All three steps are done." : $"Done. {skipped.Name}: {skipped.Message}", steps);
    }

    private static List<ProcessStepSummary> PadSteps(List<ProcessStepSummary> steps)
    {
        string[] names = [PassageLogStep, PublicPassagesStep, LifetimeStatsStep];
        List<ProcessStepSummary> padded = new(steps);
        for (int stepIdx = padded.Count; stepIdx < names.Length; stepIdx++)
        {
            padded.Add(new ProcessStepSummary(names[stepIdx], ProcessStepStatus.NotRun, "Not started.", Counts()));
        }

        return padded;
    }

    private ProcessRunSummary FailedSummary(DateTimeOffset startedAt, string message) =>
        new(ProcessRunStatus.Failed, startedAt, Trim(timeProvider.GetUtcNow()), message, []);

    // Re-reads so a flag set by arriving GPS fixes during the run is kept; if the lease was taken over meanwhile it isn't ours to release.
    private async Task ReleaseAsync(string vesselId, DateTimeOffset startedAt, ProcessRunSummary? summary, CancellationToken cancellationToken)
    {
        for (int attemptIdx = 0; attemptIdx < LockAttempts; attemptIdx++)
        {
            Result<StoredRun?> read = await store.GetAsync(vesselId, cancellationToken);
            if (read.IsFailure || read.Value is not { } stored)
            {
                _logger.LogError("The run record of {Vessel} couldn't be read to release the lock", vesselId);
                return;
            }

            if (stored.Run.State != ProcessRunState.Running || stored.Run.StartedAt != startedAt)
            {
                _logger.LogWarning("The lock of {Vessel} is no longer ours; leaving the record alone", vesselId);
                return;
            }

            TrackingRun idle = stored.Run with
            {
                State = ProcessRunState.Idle,
                FinishedAt = Trim(timeProvider.GetUtcNow()),
                LeaseUntil = null,
                LastSummary = summary ?? stored.Run.LastSummary,
            };
            Result<bool> written = await store.TryWriteAsync(vesselId, idle, stored.ETag, cancellationToken);
            if (written.IsSuccess && written.Value)
            {
                return;
            }
        }

        _logger.LogError("The lock of {Vessel} couldn't be released; the lease will expire", vesselId);
    }

    private static ProcessStepSummary Failed(string name, string message) => new(name, ProcessStepStatus.Failed, message, Counts());

    private static IReadOnlyDictionary<string, int> Counts(params (string Name, int Value)[] counts)
    {
        Dictionary<string, int> map = new(StringComparer.Ordinal);
        foreach ((string? name, int value) in counts)
        {
            map[name] = value;
        }

        return map;
    }

    private static DateTimeOffset Trim(DateTimeOffset value) => StoredInstant.FromEpochMilliseconds(StoredInstant.ToEpochMilliseconds(value));
}
