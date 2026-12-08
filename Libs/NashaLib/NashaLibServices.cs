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

using NashaLib.Storage;

namespace NashaLib;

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
        services.AddNashaStorage(configuration);

        // Logic takes TimeProvider so tests can drive time (safety-critical code, CLAUDE.md).
        services.TryAddSingleton(TimeProvider.System);

        return services;
    }
}
