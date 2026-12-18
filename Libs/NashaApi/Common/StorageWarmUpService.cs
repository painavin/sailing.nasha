/*
 * Module Name
 *
 *      StorageWarmUpService.cs
 *
 * Abstract
 *
 *      Runs IStorageWarmUp once in the background at host start. A failure is
 *      logged as an error and never stops the host: the first real call hits
 *      the same fault and fails loudly itself.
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
using NashaLib.Common;

namespace NashaApi;

public sealed class StorageWarmUpService(
    IStorageWarmUp warmUp,
    ILogger<StorageWarmUpService> logger
) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Yield first so host start never waits on storage.
        await Task.Yield();
        try
        {
            await warmUp.RunAsync(stoppingToken);
        }
        catch (OperationCanceledException)
            when (stoppingToken.IsCancellationRequested) { }
        catch (Exception exception)
        {
            logger.LogError(
                exception,
                "Storage warm-up failed; the first request will pay the cost and surface the fault."
            );
        }
    }
}
