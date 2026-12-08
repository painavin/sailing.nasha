/*
 * Module Name
 *
 *      BoatAuthOptionsFacts.cs
 *
 * Abstract
 *
 *      The "Nasha:Boat" section is checked at startup: a malformed tenant, audience or client ID
 *      stops the host; an empty section starts with every boat refused.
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

using NashaApi;
using NashaApi.Helpers;

using NashaLib.Storage;

using Xunit;

namespace NashaLib.Tests;

public class BoatAuthOptionsFacts
{
    private static ServiceProvider BuildServices(IDictionary<string, string?> boatSettings)
    {
        var settings = new Dictionary<string, string?>
        {
            [NashaOptions.EnvironmentKey] = "Test",
            // Test starts only with its storage endpoints (StorageOptions); nothing here connects to them.
            [$"{StorageOptions.SectionName}:{nameof(StorageOptions.CosmosEndpoint)}"] = "https://svnasha-cosmos-test.documents.azure.com/",
            [$"{StorageOptions.SectionName}:{nameof(StorageOptions.BlobEndpoint)}"] = "https://svnashastoragetest.blob.core.windows.net/",
        };
        foreach (var (key, value) in boatSettings)
        {
            settings[$"{BoatAuthOptions.SectionName}:{key}"] = value;
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        return new ServiceCollection()
            .AddNashaApi(configuration, new ServiceIdentity("NashaFn", "0.26.1207.1530"))
            .BuildServiceProvider();
    }

    private static Task ValidateAsync(ServiceProvider services) =>
        services.GetRequiredService<IAsyncStartupValidator>().ValidateAsync(CancellationToken.None);

    [Fact]
    public async Task AnEmptySectionStartsWithEveryBoatRefused()
    {
        using var services = BuildServices(new Dictionary<string, string?>());

        await ValidateAsync(services);

        Assert.False(services.GetRequiredService<BoatTokenValidator>().IsConfigured);
    }

    [Fact]
    public async Task BindsTheTenantAudienceAndDevices()
    {
        using var services = BuildServices(new Dictionary<string, string?>
        {
            ["TenantId"] = TestBoatTokens.TenantId,
            ["Audience"] = TestBoatTokens.ApiClientId,
            ["AllowedClientIds:0"] = TestBoatTokens.DeviceClientId,
        });

        await ValidateAsync(services);
        var options = services.GetRequiredService<IOptions<BoatAuthOptions>>().Value;

        Assert.Equal(TestBoatTokens.Issuer(), options.Issuer);
        Assert.Equal(TestBoatTokens.Issuer() + "/.well-known/openid-configuration", options.MetadataAddress);
        Assert.Equal([TestBoatTokens.DeviceClientId], options.AllowedClientIds);
        Assert.True(services.GetRequiredService<BoatTokenValidator>().IsConfigured);
    }

    [Theory]
    [InlineData("TenantId", "contoso.onmicrosoft.com", "TenantId")]
    [InlineData("Audience", "api://svnasha-api", "Audience")]
    [InlineData("AllowedClientIds:0", "gateway", "AllowedClientIds")]
    [InlineData("Instance", "http://login.microsoftonline.com/", "Instance")]
    public async Task AMalformedValueStopsStartup(string key, string value, string named)
    {
        var settings = new Dictionary<string, string?>
        {
            ["TenantId"] = TestBoatTokens.TenantId,
            ["Audience"] = TestBoatTokens.ApiClientId,
            [key] = value,
        };
        using var services = BuildServices(settings);

        var exception = await Assert.ThrowsAsync<OptionsValidationException>(() => ValidateAsync(services));
        Assert.Contains(named, exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Audience")]
    [InlineData("AllowedClientIds:0")]
    public async Task APartlySetSectionStopsStartup(string key)
    {
        var value = key == "Audience" ? TestBoatTokens.ApiClientId : TestBoatTokens.DeviceClientId;
        using var services = BuildServices(new Dictionary<string, string?> { [key] = value });

        var exception = await Assert.ThrowsAsync<OptionsValidationException>(() => ValidateAsync(services));
        Assert.Contains("partly set", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ATenantWithNoDevicesStopsStartup()
    {
        using var services = BuildServices(new Dictionary<string, string?>
        {
            ["TenantId"] = TestBoatTokens.TenantId,
            ["Audience"] = TestBoatTokens.ApiClientId,
        });

        var exception = await Assert.ThrowsAsync<OptionsValidationException>(() => ValidateAsync(services));
        Assert.Contains("AllowedClientIds is empty", exception.Message, StringComparison.Ordinal);
    }
}
