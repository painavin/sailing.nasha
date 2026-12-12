/*
 * Module Name
 *
 *      ProcessRequests.cs
 *
 * Abstract
 *
 *      "New positions arrived": sets the vessel's requested flag with a checked write and sends ONE queue message with the
 *      delay setting as its visibility delay. Only the writer that wins the ETag sends, so two writes in a row, or two at
 *      once, send one message. A failed send fails loudly (log, audit entry, exception) after un-setting the flag.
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


namespace NashaLib.Tracking;

public interface IProcessRequests
{
    Task RequestAsync(string vesselId, CancellationToken cancellationToken);

    // For an Owner's own change (a Stay kind): the run is queued at once, not after the batching wait for new GPS fixes.
    Task RequestNowAsync(string vesselId, CancellationToken cancellationToken);
}

// The queue the messages go to: Azure Storage in Azure, an in-process one in Local (NashaWeb runs the worker).
public interface IProcessQueue
{
    Task SendAsync(string vesselId, TimeSpan delay, CancellationToken cancellationToken);
}

// The message body: only the vessel id, so nothing private rides on the queue.
public sealed record ProcessMessage(string Vessel)
{
    public string ToJson() => JsonSerializer.Serialize(this, JsonSerializerOptions.Web);

    public static ProcessMessage? Parse(string? json)
    {
        try
        {
            return string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<ProcessMessage>(json, JsonSerializerOptions.Web);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

// The command line: nothing is queued, the importer tells the person to run the steps.
public sealed class ManualProcessRequests : IProcessRequests
{
    public Task RequestAsync(string vesselId, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task RequestNowAsync(string vesselId, CancellationToken cancellationToken) => Task.CompletedTask;
}

public sealed class ProcessRequests(
    IProcessRunStore store,
    IProcessQueue queue,
    IAuditLog auditLog,
    IOptionsMonitor<ProcessOptions> options,
    TimeProvider timeProvider,
    ILogger<ProcessRequests>? logger = null) : IProcessRequests
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger.Instance;

    public Task RequestAsync(string vesselId, CancellationToken cancellationToken) => RequestAfterAsync(vesselId, options.CurrentValue.Delay, cancellationToken);

    public Task RequestNowAsync(string vesselId, CancellationToken cancellationToken) => RequestAfterAsync(vesselId, TimeSpan.Zero, cancellationToken);

    private async Task RequestAfterAsync(string vesselId, TimeSpan delay, CancellationToken cancellationToken)
    {
        Result<StoredRun?> read = await store.GetAsync(vesselId, cancellationToken);
        if (read.IsFailure)
        {
            throw new InvalidOperationException($"The run record couldn't be read: {read.Error.Message}");
        }

        StoredRun? current = read.Value;
        if (current?.Run.Requested == true)
        {
            return;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        TrackingRun flagged = (current?.Run ?? new TrackingRun(vesselId, ProcessRunState.Idle)) with { Requested = true, RequestedAt = now };
        Result<bool> written = await store.TryWriteAsync(vesselId, flagged, current?.ETag, cancellationToken);
        if (written.IsFailure)
        {
            throw new InvalidOperationException($"The run record couldn't be written: {written.Error.Message}");
        }

        // Lost the race: someone else set the flag, and they send the message.
        if (!written.Value)
        {
            return;
        }

        try
        {
            await queue.SendAsync(vesselId, delay, cancellationToken);
        }
        catch (Exception failure)
        {
            _logger.LogError(failure, "Queueing the processing request failed for {Vessel}", vesselId);
            await ClearFlagAsync(vesselId, cancellationToken);
            await auditLog.AppendAsync(
                new AuditEntry(now, ProcessRunner.SystemActor, vesselId, AuditActions.TrackingProcessRequestFailed, TrackingRun.DocumentType, TrackingRun.IdOf(vesselId), ["requested"]),
                cancellationToken);
            throw;
        }
    }

    // Best effort: a stuck flag would block every later request, so un-set it; if that fails too the audit entry and the log say so.
    private async Task ClearFlagAsync(string vesselId, CancellationToken cancellationToken)
    {
        try
        {
            Result<StoredRun?> read = await store.GetAsync(vesselId, cancellationToken);
            if (read.IsSuccess && read.Value is { } stored && stored.Run.Requested)
            {
                await store.TryWriteAsync(vesselId, stored.Run with { Requested = false, RequestedAt = null }, stored.ETag, cancellationToken);
            }
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            _logger.LogError(failure, "Clearing the processing flag failed for {Vessel}", vesselId);
        }
    }
}
