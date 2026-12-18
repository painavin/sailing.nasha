/*
 * Module Name
 *
 *      ChosenGeoNamesFile.cs
 *
 * Reference
 *
 *      docs/architecture/mapping/basemap-and-places.md#dated-map-files
 *
 * Abstract
 *
 *      Which GeoNames PMTiles file the country lookup reads: in Azure the one
 *      the Owner chose in Settings, in the basemap container, with no fallback;
 *      locally a fixed file. A changed choice gets a new reader, so no stale
 *      directory is used.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Azure.Storage.Blobs;
using NashaLib.Settings;

namespace NashaLib.Mapping.GeoNames;

public interface IPmTilesProvider
{
    // The reader to use now; throws FileNotFoundException or
    // InvalidDataException when there is no valid choice.
    Task<PmTilesReader> GetAsync(CancellationToken cancellationToken);
}

public sealed class FixedPmTilesProvider(PmTilesReader reader)
    : IPmTilesProvider
{
    public Task<PmTilesReader> GetAsync(CancellationToken cancellationToken) =>
        Task.FromResult(reader);
}

public sealed class ChosenGeoNamesFile(
    BlobContainerClient container,
    ISettingsReader settings
) : IPmTilesProvider
{
    private string? _name;

    private PmTilesReader? _reader;

    public async Task<PmTilesReader> GetAsync(
        CancellationToken cancellationToken
    )
    {
        string? chosen = (
            await settings.GetAsync(cancellationToken)
        ).Get<string>(SettingKeys.PlacesGeoNamesFile);
        if (string.IsNullOrEmpty(chosen))
        {
            throw new FileNotFoundException(
                "No GeoNames file is chosen in Settings."
            );
        }

        if (!DatedFiles.IsMatch(chosen, DatedFiles.GeoNamesPrefix))
        {
            throw new InvalidDataException(
                "The chosen GeoNames file name is not geonames-yyyymmdd.pmtiles."
            );
        }

        if (_reader is null || _name != chosen)
        {
            _reader = new PmTilesReader(new BlobRangeSource(container, chosen));
            _name = chosen;
        }

        return _reader;
    }
}
