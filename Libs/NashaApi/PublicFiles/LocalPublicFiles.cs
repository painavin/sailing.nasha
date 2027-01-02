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
 *      client. The basemap files are served by NashaWeb from the local folders,
 *      the site files from the database.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using NashaLib.Common;
using NashaLib.Mapping.Basemap;
using NashaLib.Mapping.GeoNames;

namespace NashaApi.Apis;

public sealed class LocalPublicFiles(
    IOptionsMonitor<PublicFilesOptions> options,
    IOptions<PlacesOptions> places,
    IOptions<BasemapOptions> basemapFiles,
    TimeProvider timeProvider,
    ILocalSiteFiles? siteFiles = null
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

    public async Task<PublicFilesTokenResponse> AnswerAsync(
        string container,
        string folder,
        CancellationToken cancellationToken
    )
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
            await SiteNamesAsync(folder, cancellationToken),
            new Dictionary<string, string>()
        );
    }

    // The direct children of the folder in the database, by name; none when
    // the folder is not there or the folder rule is broken.
    private async Task<IReadOnlyList<string>> SiteNamesAsync(
        string folder,
        CancellationToken cancellationToken
    ) =>
        siteFiles is null
        || folder.Length == 0
        || !PublicFilesApi.IsValidFolder(folder)
            ? []
            : await siteFiles.ListAsync(folder, cancellationToken);
}
