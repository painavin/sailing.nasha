/*
 * Module Name
 *
 *      NashaApiServices.cs
 *
 * Abstract
 *
 *      DI registration for the API operations, shared by every host.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using NashaApi.Apis;
using NashaLib;

namespace NashaApi;

public static class NashaApiServices
{
    public static IServiceCollection AddNashaApi(
        this IServiceCollection services, IConfiguration configuration, ServiceIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);

        services.AddNashaLib(configuration);
        services.AddSingleton(identity);
        services.AddSingleton<HealthApi>();

        return services;
    }
}
