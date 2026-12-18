/*
 * Module Name
 *
 *      ApiHarness.cs
 *
 * Abstract
 *
 *      NashaApi's real services, configured as each host does, for the API
 *      facts.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NashaApi;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.People;

namespace NashaLib.Tests;

internal sealed class ApiHarness : IDisposable
{
    public static readonly Guid OwnerId = new(
        "aaaaaaaa-0000-4000-8000-000000000001"
    );
    public static readonly Guid CrewId = new(
        "aaaaaaaa-0000-4000-8000-000000000002"
    );

    private readonly ServiceProvider _services;

    public ApiHarness(NashaEnvironment environment = NashaEnvironment.Local)
    {
        IConfigurationRoot configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    [NashaOptions.EnvironmentKey] = environment.ToString(),
                }
            )
            .Build();

        _services = new ServiceCollection()
            .AddLogging()
            // Prod would otherwise want Cosmos for the people list; these facts
            // never reach a store.
            .AddSingleton<IPeopleRecorder>(
                new InMemoryPeopleStore(TimeProvider.System)
            )
            .AddNashaApi(configuration, new ServiceIdentity("NashaTests", "1"))
            .BuildServiceProvider(
                new ServiceProviderOptions
                {
                    ValidateOnBuild = true,
                    ValidateScopes = true,
                }
            );
    }

    public static IdentityKey Key(Guid objectId) =>
        IdentityKey.ForObjectId(objectId);

    // Any JSON as Static Web Apps would send it: base64 of UTF-8.
    public static string EncodeHeader(object principal) =>
        Convert.ToBase64String(
            Encoding.UTF8.GetBytes(JsonSerializer.Serialize(principal))
        );

    public T Get<T>()
        where T : notnull => _services.GetRequiredService<T>();

    // A principal as Static Web Apps would present it, with these app roles
    // from sign-in.
    public static NashaPrincipal SignedIn(Guid objectId, params Role[] roles) =>
        new()
        {
            User = Key(objectId),
            IdentityProvider = SignInProviders.Entra,
            Roles =
                roles.Length == 0
                    ? new HashSet<Role> { Role.Guest }
                    : roles.ToHashSet(),
        };

    public void Dispose() => _services.Dispose();
}
