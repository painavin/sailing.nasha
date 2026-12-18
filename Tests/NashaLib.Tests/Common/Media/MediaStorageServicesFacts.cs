/*
 * Module Name
 *
 *      MediaStorageServicesFacts.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *
 * Abstract
 *
 *      Which media store each environment gets: Memory or Sqlite in Local, the
 *      blob store in Test and Prod, and the Local-only upload endpoint
 *      registered nowhere else; plus the Nasha:Media settings and their
 *      validation.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NashaLib.Common;
using NashaLib.Logbook;
using Xunit;

namespace NashaLib.Tests;

public class MediaStorageServicesFacts
{
    private static ServiceProvider Build(
        string environment,
        params (string Key, string Value)[] settings
    )
    {
        Dictionary<string, string?> values = new()
        {
            [NashaOptions.EnvironmentKey] = environment,
            [
                $"{StorageOptions.SectionName}:{nameof(StorageOptions.CosmosEndpoint)}"
            ] = "https://svnasha-cosmos-test.documents.azure.com:443/",
            [
                $"{StorageOptions.SectionName}:{nameof(StorageOptions.BlobEndpoint)}"
            ] = "https://svnashastoragetest.blob.core.windows.net/",
        };
        foreach ((string? key, string? value) in settings)
        {
            values[key] = value;
        }

        IConfigurationRoot configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(values)
            .Build();
        return new ServiceCollection()
            .AddNashaLib(configuration)
            .AddNashaStorage(configuration)
            .BuildServiceProvider(
                new ServiceProviderOptions { ValidateOnBuild = true }
            );
    }

    [Fact]
    public void LocalDefaultsToMemoryAndTheEndpointIsTheSameObject()
    {
        using ServiceProvider services = Build("Local");

        IMediaStore store = services.GetRequiredService<IMediaStore>();

        Assert.IsType<InMemoryMediaStore>(store);
        Assert.Same(store, services.GetRequiredService<ILocalMediaEndpoint>());
    }

    [Fact]
    public void LocalWithSqliteKeepsFilesInTheMediaFolder()
    {
        string folder = Path.Combine(
            Path.GetTempPath(),
            "nasha-media-" + Guid.NewGuid().ToString("N")
        );
        using ServiceProvider services = Build(
            "Local",
            (
                $"{StorageOptions.SectionName}:{nameof(StorageOptions.Provider)}",
                "Sqlite"
            ),
            (
                $"{StorageOptions.SectionName}:{nameof(StorageOptions.SqlitePath)}",
                Path.Combine(folder, "n.db")
            ),
            (
                $"{StorageOptions.SectionName}:{nameof(StorageOptions.MediaPath)}",
                folder
            )
        );

        Assert.IsType<LocalMediaStore>(
            services.GetRequiredService<IMediaStore>()
        );
    }

    [Theory]
    [InlineData("Test")]
    [InlineData("Prod")]
    public void TestAndProdUseTheBlobStoreAndHaveNoLocalEndpoint(
        string environment
    )
    {
        using ServiceProvider services = Build(environment);

        Assert.IsType<BlobMediaStore>(
            services.GetRequiredService<IMediaStore>()
        );
        Assert.Null(services.GetService<ILocalMediaEndpoint>());
        Assert.Null(services.GetService<LocalMediaStoreBase>());
    }

    [Fact]
    public void TheMediaContainerIsFixedAndPrivateByName() =>
        Assert.Equal("media", StorageOptions.MediaContainer);

    [Fact]
    public void TheMediaSettingsHaveSensibleDefaults()
    {
        MediaOptions options = new();

        Assert.Equal(TimeSpan.FromMinutes(30), options.UploadUrlLifetime);
        Assert.Equal(TimeSpan.FromMinutes(3), options.ReadUrlLifetime);
        Assert.Equal(4 * 1024 * 1024, options.BlockSizeBytes);
        Assert.Equal(TimeSpan.FromHours(24), options.StalePendingAge);
        Assert.True(
            new MediaOptionsValidator().Validate(null, options).Succeeded
        );
    }

    [Theory]
    [InlineData(nameof(MediaOptions.UploadUrlMinutes), 0)]
    [InlineData(nameof(MediaOptions.UploadUrlMinutes), 121)]
    [InlineData(nameof(MediaOptions.ReadUrlMinutes), 0)]
    [InlineData(nameof(MediaOptions.ReadUrlMinutes), 61)]
    [InlineData(nameof(MediaOptions.BlockSizeBytes), 1024)]
    [InlineData(nameof(MediaOptions.BlockSizeBytes), 17 * 1024 * 1024)]
    [InlineData(nameof(MediaOptions.StalePendingHours), 0)]
    public void ABadMediaSettingStopsStartup(string name, int value)
    {
        (string, string) settings = (
            $"{MediaOptions.SectionName}:{name}",
            value.ToString(System.Globalization.CultureInfo.InvariantCulture)
        );
        using ServiceProvider services = Build("Local", settings);

        OptionsValidationException failure =
            Assert.Throws<OptionsValidationException>(() =>
                services.GetRequiredService<IOptions<MediaOptions>>().Value
            );

        Assert.Contains(name, failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ABlankLocalMediaFolderIsRefusedForSqlite()
    {
        StorageOptions options = new() { Provider = "Sqlite", MediaPath = " " };

        ValidateOptionsResult result = new StorageOptionsValidator(
            NashaEnvironment.Local
        ).Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains(
            nameof(StorageOptions.MediaPath),
            string.Join(' ', result.Failures!),
            StringComparison.Ordinal
        );
    }
}
