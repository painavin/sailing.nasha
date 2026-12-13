/*
 * Module Name
 *
 *      CountriesOptions.cs
 *
 * Abstract
 *
 *      The "Nasha:Countries" section: where the Natural Earth countries file is read from (decision #120). Azure reads the newest
 *      countries-*.geojson in the basemap container; a local host reads File. Validated at startup.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.IO;
using System.Linq;

using Microsoft.Extensions.Options;

using NashaLib.Basemap;
using NashaLib.Common;

namespace NashaLib.Tracking;

public sealed class CountriesOptions
{
    public const string SectionName = NashaOptions.SectionName + ":Countries";

    public const string DefaultFile = "~/.nasha-data/basemap/countries.geojson";

    // Local hosts only; a leading "~" is the user's home folder.
    public string File { get; set; } = DefaultFile;

    // Azure: the private container that also holds the basemap tiles.
    public string ContainerName { get; set; } = "basemap";

    public string ResolvedFile => Path.GetFullPath(BasemapOptions.ExpandHome(File));
}

public sealed class CountriesOptionsValidator : IValidateOptions<CountriesOptions>
{
    public ValidateOptionsResult Validate(string? name, CountriesOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (string.IsNullOrWhiteSpace(options.File))
        {
            return ValidateOptionsResult.Fail($"{CountriesOptions.SectionName}:File must not be empty.");
        }

        return options.ContainerName is { Length: >= 3 and <= 63 } container && container.All(letter => letter is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-')
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail($"{CountriesOptions.SectionName}:ContainerName must be a 3 to 63 character blob container name (lower case letters, digits, hyphens).");
    }
}
