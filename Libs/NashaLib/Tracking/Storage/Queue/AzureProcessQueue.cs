/*
 * Module Name
 *
 *      AzureProcessQueue.cs
 *
 * Abstract
 *
 *      The `process-requests` storage queue (Infra/modules/storage.bicep). The
 *      message is base64 JSON `{ "vessel": ... }`, as the Functions queue
 *      trigger expects, and carries the delay as its visibility delay. Reached
 *      by managed identity.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Threading;
using System.Threading.Tasks;
using Azure.Storage.Queues;

namespace NashaLib.Tracking;

internal sealed class AzureProcessQueue(QueueServiceClient service)
    : IProcessQueue
{
    public const string QueueName = "process-requests";

    public const string PoisonQueueName = "process-requests-poison";

    public async Task SendAsync(
        string vesselId,
        TimeSpan delay,
        CancellationToken cancellationToken
    )
    {
        // The queue is declared in Bicep, never created here: a missing one
        // fails loudly.
        await service
            .GetQueueClient(QueueName)
            .SendMessageAsync(
                new ProcessMessage(vesselId).ToJson(),
                delay,
                null,
                cancellationToken
            );
    }
}
