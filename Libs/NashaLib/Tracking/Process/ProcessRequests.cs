/*
 * Module Name
 *
 *      ProcessRequests.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-privacy.md section 9
 *
 * Abstract
 *
 *      "New positions arrived": sets the vessel's requested flag with a checked
 *      write and sends ONE queue message with the delay setting as its
 *      visibility delay. Only the writer that wins the ETag sends, so two
 *      writes in a row, or two at once, send one message. A failed send fails
 *      loudly (log, audit entry, exception) after un-setting the flag.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NashaLib.Common;
using NashaLib.Settings;

namespace NashaLib.Tracking;

public interface IProcessRequests
{
    // New GPS fixes were written; lateGpsFixes of them are at or before the end
    // of the newest stored segment (only a Rebuild reprocesses those). What is
    // unprocessed is derived from the data.
    Task RequestAsync(
        string vesselId,
        int lateGpsFixes,
        CancellationToken cancellationToken
    );

    // For an Owner's own change (a Stay kind): only the stats recount is owed,
    // queued at once and not after the batching wait for new GPS fixes.
    Task RequestNowAsync(string vesselId, CancellationToken cancellationToken);

    // A run stopped before it finished: queue the rest at once. Throws if it
    // cannot, so the failure is never silent.
    Task RequeueAsync(string vesselId, CancellationToken cancellationToken);

    // An Owner pressed Process positions or Rebuild: record the request on the
    // run record and queue ONE message, visible at once. The run happens in the
    // queue handler.
    Task RequestPressAsync(
        string vesselId,
        ProcessPress press,
        CancellationToken cancellationToken
    );
}

// What the Owner's button press leaves on the run record. Rebuild is the
// Rebuild button; ConfirmHiddenLoss is the answer to the gps-fix-privacy
// section 9 warning.
public sealed class ProcessPress(string actor)
{
    public string Actor { get; } =
        actor ?? throw new ArgumentNullException(nameof(actor));

    public bool Rebuild { get; init; }

    public bool ConfirmHiddenLoss { get; init; }
}

// The queue the messages go to: Azure Storage in Azure, an in-process one in
// Local (NashaWeb runs the worker).
public interface IProcessQueue
{
    Task SendAsync(
        string vesselId,
        TimeSpan delay,
        CancellationToken cancellationToken
    );
}

// The message body: only the vessel id, so nothing private rides on the queue.
public sealed record ProcessMessage(string Vessel)
{
    public string ToJson() =>
        JsonSerializer.Serialize(this, JsonSerializerOptions.Web);

    public static ProcessMessage? Parse(string? json)
    {
        try
        {
            return string.IsNullOrWhiteSpace(json)
                ? null
                : JsonSerializer.Deserialize<ProcessMessage>(
                    json,
                    JsonSerializerOptions.Web
                );
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

// The command line: nothing is queued, the importer tells the person to run the
// steps.
public sealed class ManualProcessRequests(IProcessRunStore? store = null)
    : IProcessRequests
{
    // Nothing is queued, but the late count still goes onto the run record, so
    // the Process card says it.
    public async Task RequestAsync(
        string vesselId,
        int lateGpsFixes,
        CancellationToken cancellationToken
    )
    {
        if (store is null || lateGpsFixes <= 0)
        {
            return;
        }

        for (int attemptIdx = 0; attemptIdx < 5; attemptIdx++)
        {
            Result<StoredRun?> read = await store.GetAsync(
                vesselId,
                cancellationToken
            );
            if (read.IsFailure)
            {
                throw new InvalidOperationException(
                    $"The run record couldn't be read: {read.Error.Message}"
                );
            }

            TrackingRun before = read.Value?.Run
                ?? new TrackingRun(vesselId, ProcessRunState.Idle);
            Result<bool> written = await store.TryWriteAsync(
                vesselId,
                before with
                {
                    PositionsPending = true,
                    LateGpsFixes = before.LateGpsFixes + lateGpsFixes,
                },
                read.Value?.ETag,
                cancellationToken
            );
            if (written.IsFailure)
            {
                throw new InvalidOperationException(
                    $"The run record couldn't be written: {written.Error.Message}"
                );
            }

            if (written.Value)
            {
                return;
            }
        }

        throw new InvalidOperationException(
            "The run record kept changing; the late GPS fixes could not be recorded."
        );
    }

    public Task RequestNowAsync(
        string vesselId,
        CancellationToken cancellationToken
    ) => Task.CompletedTask;

    public Task RequeueAsync(
        string vesselId,
        CancellationToken cancellationToken
    ) => Task.CompletedTask;

    // The command line runs its steps itself; a button press never reaches this
    // implementation.
    public Task RequestPressAsync(
        string vesselId,
        ProcessPress press,
        CancellationToken cancellationToken
    ) =>
        throw new NotSupportedException(
            "The command line runs the processing itself; there is no queue to press."
        );
}

public sealed class ProcessRequests(
    IProcessRunStore store,
    IProcessQueue queue,
    IAuditLog auditLog,
    IOptionsMonitor<ProcessOptions> options,
    TimeProvider timeProvider,
    ILogger<ProcessRequests>? logger = null
) : IProcessRequests
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger.Instance;

    // The tries to merge a request into a record that keeps changing under us.
    [FixedLimit(
        FixedLimitArea.Processing,
        "Tries to merge a processing request into the run record when it keeps changing",
        "attempts"
    )]
    private const int MergeAttempts = 5;

    public Task RequestAsync(
        string vesselId,
        int lateGpsFixes,
        CancellationToken cancellationToken
    ) =>
        MergeAsync(
            vesselId,
            options.CurrentValue.Delay,
            press: false,
            run =>
                run with
                {
                    PositionsPending = true,
                    LateGpsFixes = run.LateGpsFixes + lateGpsFixes,
                },
            cancellationToken
        );

    public Task RequestNowAsync(
        string vesselId,
        CancellationToken cancellationToken
    ) =>
        MergeAsync(
            vesselId,
            TimeSpan.Zero,
            press: false,
            run => run with { StatsPending = true },
            cancellationToken
        );

    public Task RequeueAsync(
        string vesselId,
        CancellationToken cancellationToken
    ) =>
        MergeAsync(
            vesselId,
            TimeSpan.Zero,
            press: false,
            run => run,
            cancellationToken
        );

    // A later plain press never clears an earlier Rebuild press; a later
    // Rebuild press brings its own hidden-loss answer.
    public Task RequestPressAsync(
        string vesselId,
        ProcessPress press,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(press);

        return MergeAsync(
            vesselId,
            TimeSpan.Zero,
            press: true,
            run =>
                run with
                {
                    PositionsPending = true,
                    StatsPending = true,
                    RequestedBy = press.Actor,
                    RebuildRequested = run.RebuildRequested || press.Rebuild,
                    RebuildConfirmHidden = press.Rebuild
                        ? press.ConfirmHiddenLoss
                        : run.RebuildConfirmHidden,
                },
            cancellationToken
        );
    }

    private async Task MergeAsync(
        string vesselId,
        TimeSpan delay,
        bool press,
        Func<TrackingRun, TrackingRun> change,
        CancellationToken cancellationToken
    )
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        bool sendMessage = false;
        for (int attemptIdx = 0; attemptIdx < MergeAttempts; attemptIdx++)
        {
            Result<StoredRun?> read = await store.GetAsync(
                vesselId,
                cancellationToken
            );
            if (read.IsFailure)
            {
                throw new InvalidOperationException(
                    $"The run record couldn't be read: {read.Error.Message}"
                );
            }

            StoredRun? current = read.Value;
            TrackingRun before = current?.Run
                ?? new TrackingRun(vesselId, ProcessRunState.Idle);

            // The wish is merged even when a message is already queued, so a
            // second kind of work is never lost.
            TrackingRun merged = change(before);
            // A press has its own message (it runs at once); everything else
            // shares the one batching message behind the delay.
            sendMessage = press ? !before.PressRequested : !before.Requested;
            if (sendMessage)
            {
                merged = press
                    ? merged with
                    {
                        PressRequested = true,
                    }
                    : merged with
                    {
                        Requested = true,
                        RequestedAt = now,
                    };
            }

            if (merged == before && current is not null)
            {
                return;
            }

            Result<bool> written = await store.TryWriteAsync(
                vesselId,
                merged,
                current?.ETag,
                cancellationToken
            );
            if (written.IsFailure)
            {
                throw new InvalidOperationException(
                    $"The run record couldn't be written: {written.Error.Message}"
                );
            }

            if (written.Value)
            {
                break;
            }

            // Lost the race: read again, so the merge is never dropped.
            sendMessage = false;
            if (attemptIdx == MergeAttempts - 1)
            {
                throw new InvalidOperationException(
                    "The run record kept changing; the processing request could not be recorded."
                );
            }
        }

        if (!sendMessage)
        {
            return;
        }

        try
        {
            await queue.SendAsync(vesselId, delay, cancellationToken);
        }
        catch (Exception failure)
        {
            _logger.LogError(
                failure,
                "Queueing the processing request failed for {Vessel}",
                vesselId
            );
            await ClearFlagAsync(vesselId, press, cancellationToken);
            await auditLog.AppendAsync(
                new AuditEntry(
                    now,
                    ProcessRunner.SystemActor,
                    vesselId,
                    AuditActions.TrackingProcessRequestFailed,
                    TrackingRun.DocumentType,
                    TrackingRun.IdOf(vesselId),
                    ["requested"]
                ),
                cancellationToken
            );
            throw;
        }
    }

    // Best effort: a stuck flag would block every later request (and a stuck
    // Rebuild request would rebuild on the next new GPS fix), so un-set them;
    // if that fails too the audit entry and the log say so.
    private async Task ClearFlagAsync(
        string vesselId,
        bool press,
        CancellationToken cancellationToken
    )
    {
        try
        {
            Result<StoredRun?> read = await store.GetAsync(
                vesselId,
                cancellationToken
            );
            if (
                read.IsSuccess
                && read.Value is { } stored
                && (press ? stored.Run.PressRequested : stored.Run.Requested)
            )
            {
                TrackingRun cleared = press
                    ? stored.Run with
                    {
                        PressRequested = false,
                        RebuildRequested = false,
                        RebuildConfirmHidden = false,
                        RequestedBy = null,
                    }
                    : stored.Run with
                    {
                        Requested = false,
                        RequestedAt = null,
                    };
                await store.TryWriteAsync(
                    vesselId,
                    cleared,
                    stored.ETag,
                    cancellationToken
                );
            }
        }
        catch (Exception failure)
            when (failure is not OperationCanceledException)
        {
            _logger.LogError(
                failure,
                "Clearing the processing flag failed for {Vessel}",
                vesselId
            );
        }
    }
}
