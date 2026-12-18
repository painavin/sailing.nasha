/*
 * Module Name
 *
 *      HostStartLogger.cs
 *
 * Abstract
 *
 *      One structured line at host start (process start time and instance id),
 *      so KQL can count cold starts and restarts per day.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NashaLib.Common;

namespace NashaApi.Helpers;

public sealed class HostStartLogger(
    ProcessInfo process,
    ServiceIdentity identity,
    ILogger<HostStartLogger> logger
) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        logger.LogInformation(
            "HostStart {ServiceName} {ServiceVersion} instance {InstanceId} process started {ProcessStartedAt:o}, {ProcessAgeMs} ms ago",
            identity.Name,
            identity.Version,
            process.InstanceId,
            process.StartedAt,
            (long)process.Age.TotalMilliseconds
        );
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) =>
        Task.CompletedTask;
}
