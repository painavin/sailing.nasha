/*
 * Module Name
 *
 *      BasemapOptions.cs
 *
 * Abstract
 *
 *      The "Nasha:Basemap" section: where the PMTiles file, glyphs and sprites live, and its startup validation.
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

namespace NashaLib.Basemap;

public sealed class BasemapOptions
{
    public const string SectionName = "Nasha:Basemap";

    public const string DefaultDirectory = "~/.nasha-data/basemap";

    public const string DefaultFile = "bvi-fll.pmtiles";

    // A leading "~" is the user's home folder.
    public string Directory { get; set; } = DefaultDirectory;

    // A bare file name inside Directory.
    public string File { get; set; } = DefaultFile;

    public string ResolvedDirectory => Path.GetFullPath(ExpandHome(Directory));

    public static string ExpandHome(string path)
    {
        if (path == "~" || path.StartsWith("~/", StringComparison.Ordinal) || path.StartsWith("~\\", StringComparison.Ordinal))
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), path.Length > 2 ? path[2..] : "");
        }

        return path;
    }
}

public sealed class BasemapOptionsValidator : IValidateOptions<BasemapOptions>
{
    public ValidateOptionsResult Validate(string? name, BasemapOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.Directory))
        {
            return ValidateOptionsResult.Fail($"{BasemapOptions.SectionName}:Directory must not be empty.");
        }

        if (string.IsNullOrWhiteSpace(options.File)
            || options.File != Path.GetFileName(options.File)
            || !options.File.EndsWith(".pmtiles", StringComparison.OrdinalIgnoreCase))
        {
            return ValidateOptionsResult.Fail($"{BasemapOptions.SectionName}:File must be a bare file name ending in .pmtiles.");
        }

        return ValidateOptionsResult.Success;
    }
}

public static class BasemapServices
{
    public static IServiceCollection AddNashaBasemap(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<BasemapOptions>()
            .Bind(configuration.GetSection(BasemapOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<BasemapOptions>, BasemapOptionsValidator>());
        services.TryAddSingleton<BasemapFiles>();
        return services;
    }
}
