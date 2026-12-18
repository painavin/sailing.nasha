/*
 * Module Name
 *
 *      PublicFilesWarmUpService.cs
 *
 * Reference
 *
 *      docs/architecture/site/public-files-api.md section 2
 *
 * Abstract
 *
 *      Signs the public containers' first tokens in the background at host
 *      start (Azure only).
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

public sealed class PublicFilesWarmUpService(
    PublicFilesApi publicFilesApi,
    ILogger<PublicFilesWarmUpService> logger
) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Yield first so host start never waits on Entra or storage.
        await Task.Yield();
        try
        {
            await publicFilesApi.WarmUpAsync(stoppingToken);
        }
        catch (OperationCanceledException)
            when (stoppingToken.IsCancellationRequested) { }
        catch (Exception exception)
        {
            logger.LogError(
                exception,
                "Public files warm-up failed; the first token request will pay the cost and surface the fault."
            );
        }
    }
}
