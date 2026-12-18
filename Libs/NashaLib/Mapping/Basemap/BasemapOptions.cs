/*
 * Module Name
 *
 *      BasemapOptions.cs
 *
 * Abstract
 *
 *      The "Nasha:Basemap" section: where the PMTiles file, glyphs and sprites
 *      live, and its startup validation.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.IO;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using NashaLib.Common;

namespace NashaLib.Mapping.Basemap;

public sealed class BasemapOptions
{
    public const string SectionName = "Nasha:Basemap";

    public const string DefaultDirectory = NashaDataFolder.BasemapRelative;

    public const string DefaultFile = "bvi-fll.pmtiles";

    public const string DefaultLocalSeamapFile = "seamap-bvi-fll.pmtiles";

    // Relative: under the repository root; a leading "~" is the home folder.
    public string Directory { get; set; } = DefaultDirectory;

    // A bare file name inside Directory.
    public string File { get; set; } = DefaultFile;

    // Local analyzer only: the Seamap seamark tiles, a bare file name inside
    // Directory.
    public string LocalSeamapFile { get; set; } = DefaultLocalSeamapFile;

    public string ResolvedDirectory => NashaDataFolder.Resolve(Directory);

    public string ResolvedLocalSeamapFile =>
        Path.Combine(ResolvedDirectory, LocalSeamapFile);
}

public sealed class BasemapOptionsValidator : IValidateOptions<BasemapOptions>
{
    public ValidateOptionsResult Validate(string? name, BasemapOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.Directory))
        {
            return ValidateOptionsResult.Fail(
                $"{BasemapOptions.SectionName}:Directory must not be empty."
            );
        }

        if (
            string.IsNullOrWhiteSpace(options.File)
            || options.File != Path.GetFileName(options.File)
            || !options.File.EndsWith(
                ".pmtiles",
                StringComparison.OrdinalIgnoreCase
            )
        )
        {
            return ValidateOptionsResult.Fail(
                $"{BasemapOptions.SectionName}:File must be a bare file name ending in .pmtiles."
            );
        }

        if (
            string.IsNullOrWhiteSpace(options.LocalSeamapFile)
            || options.LocalSeamapFile
                != Path.GetFileName(options.LocalSeamapFile)
            || !options.LocalSeamapFile.EndsWith(
                ".pmtiles",
                StringComparison.OrdinalIgnoreCase
            )
        )
        {
            return ValidateOptionsResult.Fail(
                $"{BasemapOptions.SectionName}:LocalSeamapFile must be a bare file name ending in .pmtiles."
            );
        }

        return ValidateOptionsResult.Success;
    }
}

public static class BasemapServices
{
    public static IServiceCollection AddNashaBasemap(
        this IServiceCollection services,
        IConfiguration configuration
    )
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services
            .AddOptions<BasemapOptions>()
            .Bind(configuration.GetSection(BasemapOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<
                IValidateOptions<BasemapOptions>,
                BasemapOptionsValidator
            >()
        );
        services.TryAddSingleton<BasemapFiles>();
        return services;
    }
}
