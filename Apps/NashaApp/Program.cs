/*
 * Module Name
 *
 *      Program.cs
 *
 * Abstract
 *
 *      NashaApp entry point: builds the services factory and the command tree,
 *      then invokes it.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.CommandLine;
using System.Threading;
using System.Threading.Tasks;
using Azure.Core;
using Azure.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NashaLib.Common;
using NashaLib.People;

namespace NashaApp;

internal static class Program
{
    // System.CommandLine turns Ctrl+C and SIGTERM into cancellation of the
    // verb's token; the wait lets a verb in the middle of a write finish it.
    private static Task<int> Main(string[] args) =>
        new NashaCli(BuildServices).InvokeAsync(
            args,
            new InvocationConfiguration
            {
                ProcessTerminationTimeout = TimeSpan.FromSeconds(90),
            },
            CancellationToken.None
        );

    // --env is the only source of the environment, so nothing ambient can point
    // a verb at production.
    private static ServiceProvider BuildServices(NashaEnvironment environment)
    {
        // Nasha__Storage__* settings for test and prod come from the
        // environment; --env, added last, still wins.
        IConfigurationRoot configuration = new ConfigurationBuilder()
            .AddEnvironmentVariables()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    [NashaOptions.EnvironmentKey] = environment.ToString(),
                }
            )
            .Build();

        return new ServiceCollection()
            .AddNashaLib(configuration)
            // Your own `az login`, not DefaultAzureCredential's probing chain;
            // registered first so the stores use it too.
            .AddSingleton<TokenCredential>(new AzureCliCredential())
            .AddNashaStorage(configuration)
            .AddNashaCommands()
            .Configure<ProductionGuardOptions>(options =>
                options.OwnerObjectId = configuration[
                    ProductionGuardOptions.OwnerObjectIdKey
                ]
            )
            .Configure<EntraOptions>(options =>
            {
                options.TenantId = configuration[EntraOptions.TenantIdKey];
                options.ConfigDir = configuration[EntraOptions.ConfigDirKey];
            })
            .AddSingleton(
                ServiceIdentity.FromAssembly(typeof(Program).Assembly)
            )
            .BuildServiceProvider(
                new ServiceProviderOptions
                {
                    ValidateOnBuild = true,
                    ValidateScopes = true,
                }
            );
    }
}
