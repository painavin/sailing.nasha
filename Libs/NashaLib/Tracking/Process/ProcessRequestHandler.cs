/*
 * Module Name
 *
 *      ProcessRequestHandler.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-processing.md section 3.5
 *
 * Abstract
 *
 *      What happens to a queue message: take the lock (clearing the requested
 *      flag in the same write), run the steps, release. The run is a Rebuild
 *      when the Owner's press left RebuildRequested on the run record (as that
 *      Owner), else an incremental run as "system". A held lock puts the
 *      message back after the delay setting and stops. A failed step throws so
 *      the queue retries it (3 tries) and then moves it to the poison queue; a
 *      log line names the vessel and step (counts only). A failed Rebuild is
 *      the exception: it is aborted at once (no retry) with the same alert
 *      line. No Functions types here: NashaFn's trigger and the local worker
 *      both call this.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NashaLib.Common;
using NashaLib.Settings;

namespace NashaLib.Tracking;

public enum ProcessHandling
{
    // The run finished (done, stopped or skipped): the message is finished
    // with.
    Handled = 1,

    // The lock was held: a fresh message was queued and this one is finished
    // with.
    Requeued = 2,
}

// A step failed: thrown so the queue retries, and after MaxAttempts moves the
// message to the poison queue.
public sealed class ProcessStepFailedException(
    string vesselId,
    int? step,
    string message
) : Exception(message)
{
    public string VesselId { get; } = vesselId;

    public int? Step { get; } = step;
}

public sealed class ProcessRequestHandler(
    ProcessRunner runner,
    IProcessQueue queue,
    IProcessRequests requests,
    IOptionsMonitor<ProcessOptions> options,
    ILogger<ProcessRequestHandler>? logger = null
)
{
    // Matches maxDequeueCount in Webs/NashaFn/host.json.
    [FixedLimit(
        FixedLimitArea.Processing,
        "Tries for one queued processing request (matches maxDequeueCount in host.json)",
        "attempts"
    )]
    public const int MaxAttempts = 3;

    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger.Instance;

    public async Task<ProcessHandling> HandleAsync(
        string vesselId,
        int dequeueCount,
        CancellationToken cancellationToken
    )
    {
        Result<ProcessRunSummary> ran;
        try
        {
            ran = await runner.RunAsync(
                vesselId,
                new ProcessRunRequest(
                    ProcessRunner.SystemActor,
                    ProcessRunSource.Queue
                )
                {
                    ClearRequested = true,
                    TakeRebuildFromRecord = true,
                },
                cancellationToken
            );
        }
        catch (Exception failure)
            when (failure is not OperationCanceledException
                && dequeueCount >= MaxAttempts
            )
        {
            // An error outside the steps (the audit log, the run record): the
            // same poison line, then the error goes on.
            _logger.LogError(
                failure,
                "ProcessRequestPoisoned: the request for {Vessel} failed and goes to the poison queue",
                vesselId
            );
            throw;
        }

        if (ran.IsFailure)
        {
            if (ran.Error.Kind == ErrorKind.Conflict)
            {
                // The flag stays set, so nothing else queues; the held run or
                // this message picks the work up.
                await queue.SendAsync(
                    vesselId,
                    options.CurrentValue.Delay,
                    cancellationToken
                );
                _logger.LogInformation(
                    "Processing is running for {Vessel}; the request was put back",
                    vesselId
                );
                return ProcessHandling.Requeued;
            }

            throw new ProcessStepFailedException(
                vesselId,
                null,
                ran.Error.Message
            );
        }

        ProcessRunSummary summary = ran.Value;
        if (ProcessRunner.RebuildAborted(summary))
        {
            // No retry. Returning normally deletes the message, so the queue
            // never runs the Rebuild again; the alert line is raised now and
            // the run record carries the failure for the Owner.
            _logger.LogError(
                "ProcessRequestPoisoned: the Rebuild for {Vessel} failed and is aborted, not retried: {Message}",
                vesselId,
                ProcessRunner.FailureWords(summary)
            );
            return ProcessHandling.Handled;
        }

        if (summary.Status == ProcessRunStatus.Failed)
        {
            int? step = summary.FailedStep;
            string stepText = step?.ToString(CultureInfo.InvariantCulture)
                ?? "unknown";
            _logger.LogError(
                "Processing failed for {Vessel} at step {Step} (attempt {Attempt} of {MaxAttempts})",
                vesselId,
                stepText,
                dequeueCount,
                MaxAttempts
            );
            if (dequeueCount >= MaxAttempts)
            {
                // The alert rule watches for this line
                // (Infra/modules/monitoring.bicep).
                _logger.LogError(
                    "ProcessRequestPoisoned: the request for {Vessel} failed at step {Step} and goes to the poison queue",
                    vesselId,
                    stepText
                );
            }

            throw new ProcessStepFailedException(
                vesselId,
                step,
                summary.Message
            );
        }

        if (summary.Status == ProcessRunStatus.Stopped)
        {
            // The run wrote what it finished and the rest is derived from the
            // data: queue it. If that fails the exception fails the message, so
            // the queue retries and in the end poisons it.
            _logger.LogWarning(
                "Processing for {Vessel} stopped at its time budget: {Message}",
                vesselId,
                summary.Message
            );
            try
            {
                await requests.RequeueAsync(vesselId, cancellationToken);
            }
            catch (Exception failure)
                when (failure is not OperationCanceledException
                    && dequeueCount >= MaxAttempts
                )
            {
                // The owed work stays marked (PositionsPending, StatsPending)
                // and the next new GPS fix queues it; until then the poison
                // alert is the signal.
                _logger.LogError(
                    failure,
                    "ProcessRequestPoisoned: the rest of the request for {Vessel} could not be queued and goes to the poison queue",
                    vesselId
                );
                throw;
            }
        }

        return ProcessHandling.Handled;
    }
}
