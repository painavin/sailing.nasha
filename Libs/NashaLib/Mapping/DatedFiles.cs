/*
 * Module Name
 *
 *      DatedFiles.cs
 *
 * Abstract
 *
 *      The dated files the Owner chooses between in the basemap container:
 *      maptiles-yyyymmdd.pmtiles and geonames-yyyymmdd.pmtiles. One filter for
 *      the lists, the save check and the readers; nothing else in the container
 *      is ever offered or read.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace NashaLib.Mapping;

public static class DatedFiles
{
    public const string MapTilesPrefix = "maptiles-";

    public const string GeoNamesPrefix = "geonames-";

    public const string SeamapPrefix = "seamap-";

    public const string Suffix = ".pmtiles";

    private static readonly TimeSpan _matchTimeout = TimeSpan.FromMilliseconds(
        200
    );

    // Eight digits, not a checked calendar date; \z so a trailing newline
    // cannot slip in.
    public static string PatternFor(string prefix) =>
        $@"^{Regex.Escape(prefix)}[0-9]{{8}}{Regex.Escape(Suffix)}\z";

    public static bool IsMatch(string? name, string prefix) =>
        name is not null
        && Regex.IsMatch(
            name,
            PatternFor(prefix),
            RegexOptions.CultureInvariant,
            _matchTimeout
        );

    // Newest first. A listing failure is infrastructure and throws.
    public static async Task<IReadOnlyList<string>> ListAsync(
        BlobContainerClient container,
        string prefix,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(container);

        List<string> files = [];
        await foreach (
            BlobItem blob in container.GetBlobsAsync(
                BlobTraits.None,
                BlobStates.None,
                prefix,
                cancellationToken
            )
        )
        {
            if (IsMatch(blob.Name, prefix))
            {
                files.Add(blob.Name);
            }
        }

        files.Sort(StringComparer.Ordinal);
        files.Reverse();
        return files;
    }
}
