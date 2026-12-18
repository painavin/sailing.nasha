/*
 * Module Name
 *
 *      LocalProcessWorker.cs
 *
 * Abstract
 *
 *      NashaWeb's stand-in for the queue trigger (Local only): takes each
 *      message from the in-process queue when it is due and runs the same
 *      ProcessRequestHandler the Functions trigger runs. A failure is logged
 *      and the next message goes on.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NashaLib.Tracking;

namespace NashaApi.Apis;

public sealed class LocalProcessWorker(
    InProcessProcessQueue queue,
    ProcessRequestHandler handler,
    TimeProvider timeProvider,
    ILogger<LocalProcessWorker> logger
) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (
                DueProcessMessage message in queue.Reader.ReadAllAsync(
                    stoppingToken
                )
            )
            {
                TimeSpan wait = message.DueAt - timeProvider.GetUtcNow();
                if (wait > TimeSpan.Zero)
                {
                    await Task.Delay(wait, timeProvider, stoppingToken);
                }

                try
                {
                    await handler.HandleAsync(
                        message.VesselId,
                        1,
                        stoppingToken
                    );
                }
                catch (Exception failure)
                    when (failure is not OperationCanceledException)
                {
                    logger.LogError(
                        failure,
                        "Local processing failed for {Vessel}; run tracking process by hand",
                        message.VesselId
                    );
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The host is stopping.
        }
    }
}
