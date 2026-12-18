/*
 * Module Name
 *
 *      VisitServices.cs
 *
 * Reference
 *
 *      docs/architecture/common/visit-telemetry.md section 8
 *
 * Abstract
 *
 *      Registers the visit options, the query source (none in Local), the
 *      lifetime totals store and the nightly roll-up. The hosts call it
 *      after the storage services.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using Azure.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace NashaLib.Common.Visits;

public static class VisitServices
{
    public static IServiceCollection AddNashaVisits(
        this IServiceCollection services,
        IConfiguration configuration
    )
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services
            .AddOptions<VisitsOptions>()
            .Bind(configuration.GetSection(VisitsOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<
                IValidateOptions<VisitsOptions>,
                VisitsOptionsValidator
            >()
        );
        services.TryAddSingleton<IVisitLogs>(provider =>
            provider
                .GetRequiredService<IOptions<NashaOptions>>()
                .Value.Environment == NashaEnvironment.Local
                ? new UnavailableVisitLogs()
                : new AzureVisitLogs(
                    provider.GetRequiredService<IOptions<VisitsOptions>>(),
                    provider.GetRequiredService<TokenCredential>()
                )
        );
        services.TryAddSingleton<VisitTotalsStore>();
        services.TryAddSingleton<VisitRollupService>();
        return services;
    }
}
