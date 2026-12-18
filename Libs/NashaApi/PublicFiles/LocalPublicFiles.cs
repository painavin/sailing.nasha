/*
 * Module Name
 *
 *      LocalPublicFiles.cs
 *
 * Reference
 *
 *      docs/architecture/site/public-files-api.md section 5
 *
 * Abstract
 *
 *      The Local answer: same-origin base URLs, an empty token, no Azure
 *      client. The basemap files and the site files are served by NashaWeb from
 *      the local folders.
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
using Microsoft.Extensions.Options;
using NashaLib.Mapping.Basemap;
using NashaLib.Mapping.GeoNames;

namespace NashaApi.Apis;

public sealed class LocalPublicFiles(
    IOptionsMonitor<PublicFilesOptions> options,
    IOptions<PlacesOptions> places,
    IOptions<BasemapOptions> basemapFiles,
    TimeProvider timeProvider
)
{
    // Where the local host serves the same files (BasemapFiles.Prefix), with no
    // token.
    public const string BasemapBaseUrl = "/basemap";

    public const string SiteBaseUrl = "/site-files";

    // The host serves the configured map file under this name; Azure answers
    // the Owner's chosen dated name.
    public const string TilesFile = "tiles.pmtiles";

    // The host serves the configured GeoNames file under this name when it
    // exists.
    public const string GeoNamesFile = "geonames.pmtiles";

    // The host serves the configured Seamap file under this name when it
    // exists.
    public const string SeamapFile = "seamap.pmtiles";

    public PublicFilesTokenResponse Answer(string container, string folder)
    {
        PublicContainerOptions settings = options.CurrentValue.Containers[
            container
        ];
        DateTimeOffset expiresAt =
            timeProvider.GetUtcNow() + settings.TokenLifetime;
        if (container == PublicFilesRoutes.BasemapContainer)
        {
            Dictionary<string, string> selected = new(StringComparer.Ordinal)
            {
                [PublicFilesSelections.Tiles] = TilesFile,
            };
            if (File.Exists(places.Value.ResolvedFile))
            {
                selected[PublicFilesSelections.GeoNames] = GeoNamesFile;
            }

            if (File.Exists(basemapFiles.Value.ResolvedLocalSeamapFile))
            {
                selected[PublicFilesSelections.Seamap] = SeamapFile;
            }

            return new PublicFilesTokenResponse(
                BasemapBaseUrl,
                string.Empty,
                expiresAt,
                [],
                selected
            );
        }

        return new PublicFilesTokenResponse(
            SiteBaseUrl,
            string.Empty,
            expiresAt,
            SiteNames(folder),
            new Dictionary<string, string>()
        );
    }

    // The direct children of the folder on disk, by name; none when the folder
    // is not there.
    private IReadOnlyList<string> SiteNames(string folder)
    {
        string? directory = SiteFolderPath(folder);
        return directory is null || !Directory.Exists(directory)
            ? []
            :
            [
                .. Directory
                    .EnumerateFiles(directory)
                    .Select(Path.GetFileName)
                    .OfType<string>()
                    .Order(StringComparer.Ordinal),
            ];
    }

    // The folder under the site files root; null for no folder, one that breaks
    // the folder rule or one that escapes the root.
    public string? SiteFolderPath(string folder)
    {
        if (folder.Length == 0 || !PublicFilesApi.IsValidFolder(folder))
        {
            return null;
        }

        string root =
            options.CurrentValue.ResolvedSiteFilesDirectory.TrimEnd(
                Path.DirectorySeparatorChar
            ) + Path.DirectorySeparatorChar;
        string path = Path.GetFullPath(Path.Combine(root, folder));
        return path.StartsWith(root, StringComparison.Ordinal) ? path : null;
    }
}
