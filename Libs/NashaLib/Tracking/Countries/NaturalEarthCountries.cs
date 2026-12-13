/*
 * Module Name
 *
 *      NaturalEarthCountries.cs
 *
 * Abstract
 *
 *      The country of a position from the Natural Earth polygons (decision #120). The file is opened and parsed once per process,
 *      the first time a segment is built; if it cannot be read the answer is null and one warning is logged, and the run goes on.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.IO;
using System.Linq;
using System.Threading;

using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

using Microsoft.Extensions.Logging;

namespace NashaLib.Tracking;

// The countries file as a stream; the two sources below are the only places it is opened.
public interface ICountriesFile
{
    Stream Open();
}

public sealed class LocalCountriesFile(string path) : ICountriesFile
{
    public Stream Open() => File.OpenRead(path);
}

// The newest countries-<yyyymmdd>.geojson in the container, read with the host's managed identity.
public sealed class BlobCountriesFile(BlobContainerClient container) : ICountriesFile
{
    public const string Prefix = "countries-";

    public const string Suffix = ".geojson";

    public Stream Open()
    {
        string name = container.GetBlobs(BlobTraits.None, BlobStates.None, Prefix, CancellationToken.None)
            .Select(blob => blob.Name)
            .Where(blobName => blobName.EndsWith(Suffix, StringComparison.Ordinal) && !blobName.Contains('/', StringComparison.Ordinal))
            .OrderByDescending(blobName => blobName, StringComparer.Ordinal)
            .FirstOrDefault() ?? throw new FileNotFoundException($"No {Prefix}*{Suffix} file in the {container.Name} container.");
        return container.GetBlobClient(name).OpenRead();
    }
}

public sealed class NaturalEarthCountries(ICountriesFile file, ILogger<NaturalEarthCountries> logger) : IPositionCountries
{
    private readonly Lazy<CountryPolygons?> _polygons = new(() => Load(file, logger), LazyThreadSafetyMode.ExecutionAndPublication);

    public string? CountryAt(double latitude, double longitude) => _polygons.Value?.CountryAt(latitude, longitude);

    // A failure is kept for the life of the process (one warning); a restart tries again.
    private static CountryPolygons? Load(ICountriesFile file, ILogger logger)
    {
        try
        {
            using Stream stream = file.Open();
            return CountryPolygons.Parse(stream);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or Azure.RequestFailedException or System.Text.Json.JsonException or InvalidDataException)
        {
            logger.LogWarning(exception, "The countries file cannot be read, so segments get no country until a Rebuild with the file in place.");
            return null;
        }
    }
}
