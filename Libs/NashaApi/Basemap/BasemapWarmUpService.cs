/*
 * Module Name
 *
 *      BasemapWarmUpService.cs
 *
 * Abstract
 *
 *      Primes the BasemapApi cache once at host start (Azure only) so the first map token is a cache hit. A failure
 *      is logged as an error and never stops the host: the first real call hits the same fault and fails itself.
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


namespace NashaApi.Apis;

public sealed class BasemapWarmUpService(BasemapApi basemapApi, ILogger<BasemapWarmUpService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Yield first so host start never waits on Entra or storage.
        await Task.Yield();
        try
        {
            await basemapApi.WarmUpAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Basemap warm-up failed; the first map token request will pay the cost and surface the fault.");
        }
    }
}
