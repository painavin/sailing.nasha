/*
 * Module Name
 *
 *      Program.cs
 *
 * Abstract
 *
 *      NashaApp entry point: builds the services factory and the command tree, then invokes it.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Collections.Generic;
using System.CommandLine;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using NashaLib;
using NashaLib.Commands;

namespace NashaApp;

internal static class Program
{
    // System.CommandLine turns Ctrl+C and SIGTERM into cancellation of the verb's token.
    private static Task<int> Main(string[] args) =>
        new NashaCli(BuildServices).InvokeAsync(args, new InvocationConfiguration(), CancellationToken.None);

    // --env is the only source of the environment, so nothing ambient can point a verb at production.
    private static ServiceProvider BuildServices(NashaEnvironment environment)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [NashaOptions.EnvironmentKey] = environment.ToString(),
            })
            .Build();

        return new ServiceCollection()
            .AddNashaLib(configuration)
            .AddNashaCommands()
            .AddSingleton(ServiceIdentity.FromAssembly(typeof(Program).Assembly))
            .BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }
}
