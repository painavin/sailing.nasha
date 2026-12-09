/*
 * Module Name
 *
 *      NashaCommandServices.cs
 *
 * Abstract
 *
 *      DI registration for NashaApp's verbs, the console and the production guard.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace NashaLib.Commands;

public static class NashaCommandServices
{
    public static IServiceCollection AddNashaCommands(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton<INashaConsole, SystemConsole>();
        services.AddOptions<ProductionGuardOptions>();
        // The host registers the TokenCredential (NashaApp: AzureCliCredential), the one the guard and the stores share.
        services.AddSingleton<ProductionGuard>();

        // Each verb's action resolves its verb class by type (NashaCli.SetVerbAction).
        services.AddTransient<VersionCommand>();
        services.AddTransient<ImportProjectsCommand>();
        services.AddTransient<CarryOverCostsCommand>();
        services.AddTransient<MigrateStatusesCommand>();
        services.AddTransient<VerifyCommand>();

        return services;
    }
}
