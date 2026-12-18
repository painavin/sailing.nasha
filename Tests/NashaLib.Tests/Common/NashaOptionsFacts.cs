/*
 * Module Name
 *
 *      NashaOptionsFacts.cs
 *
 * Abstract
 *
 *      The "Nasha" section is validated at startup; a missing Environment fails
 *      rather than defaulting.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NashaLib.Common;
using Xunit;

namespace NashaLib.Tests;

public class NashaOptionsFacts
{
    private static ServiceProvider BuildServices(
        IDictionary<string, string?> settings
    )
    {
        IConfigurationRoot configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings)
            .Build();
        return new ServiceCollection()
            .AddNashaLib(configuration)
            .BuildServiceProvider();
    }

    [Fact]
    public async Task BindsEnvironmentAndSiteRoot()
    {
        using ServiceProvider services = BuildServices(
            new Dictionary<string, string?>
            {
                [NashaOptions.EnvironmentKey] = "Test",
                ["Nasha:SiteRoot"] = "/tmp/site",
            }
        );

        await services
            .GetRequiredService<IAsyncStartupValidator>()
            .ValidateAsync(CancellationToken.None);
        NashaOptions options = services
            .GetRequiredService<IOptions<NashaOptions>>()
            .Value;

        Assert.Equal(NashaEnvironment.Test, options.Environment);
        Assert.Equal("/tmp/site", options.SiteRoot);
    }

    [Fact]
    public async Task MissingEnvironmentFailsStartupValidation()
    {
        using ServiceProvider services = BuildServices(
            new Dictionary<string, string?>()
        );

        OptionsValidationException exception =
            await Assert.ThrowsAsync<OptionsValidationException>(() =>
                services
                    .GetRequiredService<IAsyncStartupValidator>()
                    .ValidateAsync(CancellationToken.None)
            );
        Assert.Contains(NashaOptions.EnvironmentKey, exception.Message);
    }

    [Fact]
    public async Task UnknownEnvironmentFailsStartup()
    {
        using ServiceProvider services = BuildServices(
            new Dictionary<string, string?>
            {
                [NashaOptions.EnvironmentKey] = "Production",
            }
        );

        await Assert.ThrowsAnyAsync<Exception>(() =>
            services
                .GetRequiredService<IAsyncStartupValidator>()
                .ValidateAsync(CancellationToken.None)
        );
    }

    [Fact]
    public void RegistersTheSystemClock()
    {
        using ServiceProvider services = BuildServices(
            new Dictionary<string, string?>
            {
                [NashaOptions.EnvironmentKey] = "Local",
            }
        );

        Assert.Same(
            TimeProvider.System,
            services.GetRequiredService<TimeProvider>()
        );
    }
}
