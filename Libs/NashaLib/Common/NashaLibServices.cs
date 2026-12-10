/*
 * Module Name
 *
 *      NashaLibServices.cs
 *
 * Abstract
 *
 *      DI registration for the shared basics every host needs: options and the clock.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

using NashaLib.Logbook;
using NashaLib.Tracking;

namespace NashaLib.Common;

public static class NashaLibServices
{
    public static IServiceCollection AddNashaLib(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<NashaOptions>()
            .Bind(configuration.GetSection(NashaOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<NashaOptions>, NashaOptionsValidator>());

        // Decision #37: categories and assignees for project tracking.
        services.AddOptions<LogbookOptions>()
            .Bind(configuration.GetSection(LogbookOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<LogbookOptions>, LogbookOptionsValidator>());

        // S3 and L9: the public delay and where lifetime starts (docs/guides/lifetime-stats.md).
        services.AddOptions<PublicTrackingOptions>()
            .Bind(configuration.GetSection(PublicTrackingOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<PublicTrackingOptions>, PublicTrackingOptionsValidator>());
        services.AddOptions<LifetimeStatsOptions>()
            .Bind(configuration.GetSection(LifetimeStatsOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<LifetimeStatsOptions>, LifetimeStatsOptionsValidator>());

        // Logic takes TimeProvider so tests can drive time (safety-critical code, CLAUDE.md).
        services.TryAddSingleton(TimeProvider.System);

        return services;
    }
}
