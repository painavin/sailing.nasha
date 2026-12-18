/*
 * Module Name
 *
 *      BoatAuthOptionsFacts.cs
 *
 * Abstract
 *
 *      The "Nasha:Boat" section is checked at startup: a malformed tenant,
 *      audience or client ID stops the host; an empty section starts with every
 *      boat refused.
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
using NashaLib.Common;
using Xunit;

namespace NashaLib.Tests;

public class BoatAuthOptionsFacts
{
    private static ServiceProvider BuildServices(
        IDictionary<string, string?> boatSettings
    )
    {
        Dictionary<string, string?> settings = new()
        {
            [NashaOptions.EnvironmentKey] = "Test",
            // Test starts only with its storage endpoints (StorageOptions);
            // nothing here connects to them.
            [
                $"{StorageOptions.SectionName}:{nameof(StorageOptions.CosmosEndpoint)}"
            ] = "https://svnasha-cosmos-test.documents.azure.com/",
            [
                $"{SecretStoreOptions.SectionName}:{nameof(SecretStoreOptions.VaultName)}"
            ] = "svnasha-kv",
            [
                $"{StorageOptions.SectionName}:{nameof(StorageOptions.BlobEndpoint)}"
            ] = "https://svnashastoragetest.blob.core.windows.net/",
        };
        foreach ((string? key, string? value) in boatSettings)
        {
            settings[$"{BoatAuthOptions.SectionName}:{key}"] = value;
        }

        IConfigurationRoot configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings)
            .Build();
        return new ServiceCollection()
            .AddNashaApi(
                configuration,
                new ServiceIdentity("NashaFn", "0.26.1207.1530")
            )
            .BuildServiceProvider();
    }

    private static Task ValidateAsync(ServiceProvider services) =>
        services
            .GetRequiredService<IAsyncStartupValidator>()
            .ValidateAsync(CancellationToken.None);

    [Fact]
    public async Task AnEmptySectionStartsWithEveryBoatRefused()
    {
        using ServiceProvider services = BuildServices(
            new Dictionary<string, string?>()
        );

        await ValidateAsync(services);

        Assert.False(
            services.GetRequiredService<BoatTokenValidator>().IsConfigured
        );
    }

    [Fact]
    public async Task BindsTheTenantAudienceAndDevices()
    {
        using ServiceProvider services = BuildServices(
            new Dictionary<string, string?>
            {
                ["TenantId"] = TestBoatTokens.TenantId,
                ["Audience"] = TestBoatTokens.ApiClientId,
                ["AllowedClientIds:0"] = TestBoatTokens.DeviceClientId,
            }
        );

        await ValidateAsync(services);
        BoatAuthOptions options = services
            .GetRequiredService<IOptions<BoatAuthOptions>>()
            .Value;

        Assert.Equal(TestBoatTokens.Issuer(), options.Issuer);
        Assert.Equal(
            TestBoatTokens.Issuer() + "/.well-known/openid-configuration",
            options.MetadataAddress
        );
        Assert.Equal([TestBoatTokens.DeviceClientId], options.AllowedClientIds);
        Assert.True(
            services.GetRequiredService<BoatTokenValidator>().IsConfigured
        );
    }

    [Theory]
    [InlineData("TenantId", "contoso.onmicrosoft.com", "TenantId")]
    [InlineData("Audience", "api://svnasha-api", "Audience")]
    [InlineData("AllowedClientIds:0", "gateway", "AllowedClientIds")]
    [InlineData("Instance", "http://login.microsoftonline.com/", "Instance")]
    public async Task AMalformedValueStopsStartup(
        string key,
        string value,
        string named
    )
    {
        Dictionary<string, string?> settings = new()
        {
            ["TenantId"] = TestBoatTokens.TenantId,
            ["Audience"] = TestBoatTokens.ApiClientId,
            [key] = value,
        };
        using ServiceProvider services = BuildServices(settings);

        OptionsValidationException exception =
            await Assert.ThrowsAsync<OptionsValidationException>(() =>
                ValidateAsync(services)
            );
        Assert.Contains(named, exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Audience")]
    [InlineData("AllowedClientIds:0")]
    public async Task APartlySetSectionStopsStartup(string key)
    {
        string value =
            key == "Audience"
                ? TestBoatTokens.ApiClientId
                : TestBoatTokens.DeviceClientId;
        using ServiceProvider services = BuildServices(
            new Dictionary<string, string?> { [key] = value }
        );

        OptionsValidationException exception =
            await Assert.ThrowsAsync<OptionsValidationException>(() =>
                ValidateAsync(services)
            );
        Assert.Contains(
            "partly set",
            exception.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ATenantWithNoDevicesStopsStartup()
    {
        using ServiceProvider services = BuildServices(
            new Dictionary<string, string?>
            {
                ["TenantId"] = TestBoatTokens.TenantId,
                ["Audience"] = TestBoatTokens.ApiClientId,
            }
        );

        OptionsValidationException exception =
            await Assert.ThrowsAsync<OptionsValidationException>(() =>
                ValidateAsync(services)
            );
        Assert.Contains(
            "AllowedClientIds is empty",
            exception.Message,
            StringComparison.Ordinal
        );
    }
}
