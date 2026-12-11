/*
 * Module Name
 *
 *      BasemapTilesChoiceSource.cs
 *
 *      The choices for the basemap file setting: the dated tiles-*.pmtiles files in the basemap container (decision #88).
 *      Local has no container, so it lists none (the Local map always reads tiles.pmtiles).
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

using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

using Microsoft.Extensions.Options;

using NashaLib.Common;
using NashaLib.Settings;


namespace NashaApi.Apis;

public sealed class BasemapTilesChoiceSource(Lazy<BlobServiceClient> lazyService, IOptions<BasemapTokenOptions> options, IOptions<NashaOptions> nasha) : ISettingChoiceSource
{
    public const string FilePrefix = "tiles-";

    public const string FileSuffix = ".pmtiles";

    public string Name => SettingsCatalog.BasemapTilesChoiceSource;

    public async Task<IReadOnlyList<string>> ListAsync(CancellationToken cancellationToken)
    {
        List<string> files = new();
        if (nasha.Value.Environment == NashaEnvironment.Local)
        {
            return files;
        }

        BlobContainerClient container = lazyService.Value.GetBlobContainerClient(options.Value.ContainerName);

        // A listing failure is infrastructure: it throws, and the host answers 500 rather than showing an empty list.
        await foreach (BlobItem blob in container.GetBlobsAsync(BlobTraits.None, BlobStates.None, FilePrefix, cancellationToken))
        {
            if (blob.Name.EndsWith(FileSuffix, StringComparison.Ordinal) && !blob.Name.Contains('/', StringComparison.Ordinal))
            {
                files.Add(blob.Name);
            }
        }

        files.Sort(StringComparer.Ordinal);
        files.Reverse();
        return files;
    }
}
