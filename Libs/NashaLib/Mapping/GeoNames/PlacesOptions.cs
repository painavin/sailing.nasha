/*
 * Module Name
 *
 *      PlacesOptions.cs
 *
 * Reference
 *
 *      docs/architecture/mapping/basemap-and-places.md#index-format-and-the-country-lookup
 *
 * Abstract
 *
 *      The "Nasha:Places" section: where the GeoNames PMTiles file is read
 *      from. Azure reads the newest geonames-*.pmtiles in the basemap
 *      container; a local host reads File. Validated at startup.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Linq;
using Microsoft.Extensions.Options;
using NashaLib.Common;

namespace NashaLib.Mapping.GeoNames;

public sealed class PlacesOptions
{
    public const string SectionName = NashaOptions.SectionName + ":Places";

    public const string DefaultFile =
        NashaDataFolder.Name + "/geonames/allCountries.pmtiles";

    // Relative: under the repository root; a leading "~" is the home folder.
    public string File { get; set; } = DefaultFile;

    public string ContainerName { get; set; } = "basemap";

    public string ResolvedFile => NashaDataFolder.Resolve(File);
}

public sealed class PlacesOptionsValidator : IValidateOptions<PlacesOptions>
{
    public ValidateOptionsResult Validate(string? name, PlacesOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (string.IsNullOrWhiteSpace(options.File))
        {
            return ValidateOptionsResult.Fail(
                $"{PlacesOptions.SectionName}:File must not be empty."
            );
        }

        return
            options.ContainerName is { Length: >= 3 and <= 63 } container
            && container.All(letter =>
                letter is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-'
            )
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(
                $"{PlacesOptions.SectionName}:ContainerName must be a 3 to 63 character blob container name (lower case letters, digits, hyphens)."
            );
    }
}
