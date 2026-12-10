/*
 * Module Name
 *
 *      HealthApiFacts.cs
 *
 * Abstract
 *
 *      The /api/health contract: field names, camelCase JSON and values.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Linq;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NashaApi;
using NashaApi.Apis;
using NashaLib.Common;
using Xunit;

namespace NashaLib.Tests;

public class HealthApiFacts
{
    private static HealthApi CreateHealthApi(string environment, ServiceIdentity identity)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection([new(NashaOptions.EnvironmentKey, environment)])
            .Build();

        return new ServiceCollection()
            .AddNashaApi(configuration, identity)
            .BuildServiceProvider()
            .GetRequiredService<HealthApi>();
    }

    [Theory]
    [InlineData("Local", "NashaWeb")]
    [InlineData("Test", "NashaFn")]
    [InlineData("Prod", "NashaFn")]
    public void ReportsServiceVersionAndEnvironment(string environment, string service)
    {
        var response = CreateHealthApi(environment, new ServiceIdentity(service, "0.26.1207.1530")).Get();

        Assert.Equal(new HealthResponse("ok", service, "0.26.1207.1530", environment), response);
    }

    [Fact]
    public void SerialisesToTheContractShape()
    {
        // The build date stays out: the endpoint is anonymous, so it gets no more than it already has.
        var identity = new ServiceIdentity("NashaWeb", "0.26.1207.1530") { BuildDate = DateTimeOffset.UnixEpoch };
        var response = CreateHealthApi("Local", identity).Get();

        // Both hosts use ASP.NET Core's web JSON defaults.
        var json = JsonSerializer.Serialize(response, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        Assert.Equal(["status", "service", "version", "environment"], root.EnumerateObject().Select(property => property.Name));
        Assert.Equal("ok", root.GetProperty("status").GetString());
        Assert.Equal("NashaWeb", root.GetProperty("service").GetString());
        Assert.Equal("0.26.1207.1530", root.GetProperty("version").GetString());
        Assert.Equal("Local", root.GetProperty("environment").GetString());
    }
}
