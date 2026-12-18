/*
 * Module Name
 *
 *      ProcessRequestsFunction.cs
 *
 * Abstract
 *
 *      Queue trigger on `process-requests` (D8): new positions were stored, the
 *      delay has passed, process them. Thin: the lock, the steps, the retry
 *      rule and the log lines are in ProcessRequestHandler. A message that
 *      can't be read is an error, so it ends in the poison queue.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Threading;
using System.Threading.Tasks;
using Azure.Storage.Queues.Models;
using Microsoft.Azure.Functions.Worker;
using NashaLib.Tracking;

namespace NashaFn.Apis.Queue;

public sealed class ProcessRequestsFunction(ProcessRequestHandler handler)
{
    // The queue connection is the identity-based NashaQueue__queueServiceUri
    // app setting (Infra/modules/functionApp.bicep).
    [Function(nameof(ProcessRequestsFunction))]
    public async Task Run(
        [QueueTrigger(AzureQueueNames.Requests, Connection = "NashaQueue")]
            QueueMessage message,
        CancellationToken cancellationToken
    )
    {
        ProcessMessage parsed = ProcessMessage.Parse(message.Body.ToString())
            ?? throw new InvalidOperationException(
                "A processing request had no readable vessel."
            );
        await handler.HandleAsync(
            parsed.Vessel,
            (int)message.DequeueCount,
            cancellationToken
        );
    }
}

// A constant for the attribute; AzureProcessQueue (internal to NashaLib) uses
// the same text.
public static class AzureQueueNames
{
    public const string Requests = "process-requests";
}
