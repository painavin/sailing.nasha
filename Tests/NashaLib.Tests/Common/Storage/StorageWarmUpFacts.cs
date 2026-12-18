/*
 * Module Name
 *
 *      StorageWarmUpFacts.cs
 *
 * Abstract
 *
 *      The warm-up runs once at host start, never blocks or stops the host, and
 *      a failure is logged as an error.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NashaApi;
using NashaLib.Common;
using Xunit;

namespace NashaLib.Tests;

public class StorageWarmUpFacts
{
    private sealed class FakeWarmUp(Func<CancellationToken, Task> run)
        : IStorageWarmUp
    {
        public int Runs;

        public Task RunAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Runs);
            return run(cancellationToken);
        }
    }

    private sealed class CapturingLogger : ILogger<StorageWarmUpService>
    {
        public List<(LogLevel Level, Exception? Exception)> Entries { get; } =
        [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        ) => Entries.Add((logLevel, exception));
    }

    [Fact]
    public async Task StartReturnsWhileTheWarmUpIsStillRunningAndItRunsOnce()
    {
        TaskCompletionSource release = new();
        FakeWarmUp warmUp = new(_ => release.Task);
        using StorageWarmUpService service = new StorageWarmUpService(
            warmUp,
            new CapturingLogger()
        );

        await service.StartAsync(CancellationToken.None);
        Assert.False(service.ExecuteTask!.IsCompleted);

        release.SetResult();
        await service.ExecuteTask;
        Assert.Equal(1, warmUp.Runs);
    }

    [Fact]
    public async Task AFailedWarmUpIsLoggedAsAnErrorAndNeverStopsTheHost()
    {
        CapturingLogger logger = new();
        InvalidOperationException boom = new("no token");
        using StorageWarmUpService service = new StorageWarmUpService(
            new FakeWarmUp(_ => Task.FromException(boom)),
            logger
        );

        await service.StartAsync(CancellationToken.None);
        await service.ExecuteTask!;

        Assert.Equal(
            (LogLevel.Error, (Exception?)boom),
            Assert.Single(logger.Entries)
        );
    }

    [Fact]
    public async Task StoppingTheHostMidWarmUpIsNotAnError()
    {
        CapturingLogger logger = new();
        using StorageWarmUpService service = new StorageWarmUpService(
            new FakeWarmUp(async token =>
                await Task.Delay(Timeout.Infinite, token)
            ),
            logger
        );

        await service.StartAsync(CancellationToken.None);
        await service.StopAsync(CancellationToken.None);

        Assert.Empty(logger.Entries);
    }

    [Fact]
    public void LocalGetsANoOpAndTheApiRegistersTheService()
    {
        IConfigurationRoot configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    [NashaOptions.EnvironmentKey] = "Local",
                }
            )
            .Build();
        IServiceCollection services = new ServiceCollection()
            .AddNashaLib(configuration)
            .AddNashaStorage(configuration);

        using ServiceProvider provider = services.BuildServiceProvider();

        Assert.Equal(
            "NoStorageWarmUp",
            provider.GetRequiredService<IStorageWarmUp>().GetType().Name
        );
    }

    [Fact]
    public void AddNashaApiRegistersTheWarmUpAsAHostedService()
    {
        ServiceCollection services = new();
        IConfigurationRoot configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    [NashaOptions.EnvironmentKey] = "Local",
                }
            )
            .Build();

        services.AddNashaApi(configuration, new ServiceIdentity("test", "1"));

        Assert.Contains(services, descriptor =>
            descriptor.ServiceType == typeof(IHostedService)
            && descriptor.ImplementationType == typeof(StorageWarmUpService)
        );
    }
}
