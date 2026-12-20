/*
 * Module Name
 *
 *      GeoNamesWarmUpService.cs
 *
 * Abstract
 *
 *      Host start (Azure only): reads the header and root directory of the
 *      chosen GeoNames file in the background, so the first Process or Reprocess
 *      lookup is not cold. It never fails or slows the host; no choice or an
 *      unreadable file is one log line.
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
using Microsoft.Extensions.Options;
using NashaLib.Common;
using NashaLib.Mapping.GeoNames;

namespace NashaApi.Apis;

public sealed class GeoNamesWarmUpService(
    GeoNamesCountries countries,
    IOptions<NashaOptions> nasha,
    ILogger<GeoNamesWarmUpService> logger
) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (nasha.Value.Environment == NashaEnvironment.Local)
        {
            return;
        }

        // Yield first so host start never waits on settings or storage.
        await Task.Yield();
        try
        {
            await countries.WarmUpAsync(stoppingToken);
        }
        catch (OperationCanceledException)
            when (stoppingToken.IsCancellationRequested) { }
        catch (Exception exception)
        {
            logger.LogWarning(
                exception,
                "GeoNames warm-up failed; the first lookup will pay the cost."
            );
        }
    }
}
