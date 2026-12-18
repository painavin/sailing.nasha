/*
 * Module Name
 *
 *      SettingsRefreshService.cs
 *
 *      Loads the owner's settings as a host starts and then every 30 seconds,
 *      so a change made by another instance reaches IOptionsMonitor consumers
 *      here within about that long. A failed load is logged as an error and
 *      retried; until one succeeds the catalog defaults (today's behaviour)
 *      apply.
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
using NashaLib.Settings;

namespace NashaApi.Apis;

public sealed class SettingsRefreshService(
    ISettingsReader reader,
    TimeProvider timeProvider,
    ILogger<SettingsRefreshService> logger
) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Yield first, so a slow store never delays the host from starting.
        await Task.Yield();
        using PeriodicTimer timer = new(
            SettingsReader.CacheLifetime,
            timeProvider
        );
        try
        {
            do
            {
                await TryRefreshAsync(stoppingToken);
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
            // The host is stopping.
        }
    }

    private async Task TryRefreshAsync(CancellationToken cancellationToken)
    {
        try
        {
            await reader.RefreshAsync(cancellationToken);
        }
        catch (Exception failure)
            when (failure is not OperationCanceledException)
        {
            // Loud, never silent: the error reaches the logs and alerts; the
            // last good values (or the defaults) stay in use.
            logger.LogError(
                failure,
                "Loading the owner's settings failed; the last loaded values, or the defaults, stay in use."
            );
            if (!reader.Current.HasLoaded)
            {
                // A fixed line to alert on: the snapshot is only the catalog
                // defaults, so anything that publishes must refuse (settings
                // guide).
                logger.LogCritical(
                    "The owner's settings have never loaded. The catalog defaults are in use and publishing code refuses to run."
                );
            }
        }
    }
}
