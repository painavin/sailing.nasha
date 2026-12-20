/*
 * Module Name
 *
 *      BasemapProfile.cs
 *
 * Reference
 *
 *      docs/architecture/site/public-files-api.md section 4
 *      docs/architecture/mapping/basemap-and-places.md#dated-map-files
 *
 * Abstract
 *
 *      The basemap container's choices: the Owner's dated tiles, GeoNames and
 *      Seamap files, each checked against the container.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NashaLib.Common;
using NashaLib.Mapping;
using NashaLib.Settings;

namespace NashaApi.Apis;

public sealed class BasemapProfile(
    ISettingsReader ownerSettings,
    IOptionsMonitor<PublicFilesOptions> options,
    ILogger<BasemapProfile> logger
) : IPublicContainerProfile
{
    private DateTimeOffset _warnedAt;

    public string ContainerName => PublicFilesRoutes.BasemapContainer;

    // The cached listing first; a miss lists once more before refusing, so a
    // file chosen just after its upload is not refused until the cache ends.
    private static async Task<bool> InContainerAsync(
        IPublicContainerListing listing,
        string prefix,
        string name,
        CancellationToken cancellationToken
    ) =>
        (await listing.ListAsync(prefix, cancellationToken)).Contains(
            name,
            StringComparer.Ordinal
        )
        || (await listing.ListAgainAsync(prefix, cancellationToken)).Contains(
            name,
            StringComparer.Ordinal
        );

    public async Task<Result<IReadOnlyDictionary<string, string>>> SelectAsync(
        IPublicContainerListing listing,
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(listing);

        SettingsSnapshot snapshot = await ownerSettings.GetAsync(
            cancellationToken
        );

        // The Owner's choice and nothing else; with none, or one that is gone,
        // there is no map.
        string? tiles = snapshot.Get<string>(SettingKeys.BasemapTilesFile);
        string? problem = null;
        if (string.IsNullOrEmpty(tiles))
        {
            problem = "No basemap file is chosen.";
        }
        else if (!DatedFiles.IsMatch(tiles, DatedFiles.MapTilesPrefix))
        {
            problem =
                "The chosen basemap file name is not maptiles-yyyymmdd.pmtiles.";
        }
        else if (
            !await InContainerAsync(
                listing,
                DatedFiles.MapTilesPrefix,
                tiles,
                cancellationToken
            )
        )
        {
            problem = "The chosen basemap file is not in the container.";
        }

        if (problem is not null)
        {
            // One warning per cache lifetime, not one per map load.
            if (
                now < _warnedAt
                || now - _warnedAt >= options.CurrentValue.ListingCacheLifetime
            )
            {
                _warnedAt = now;
                logger.LogWarning(
                    "Basemap: {Problem} The map is not set up until the Owner chooses a file in Settings.",
                    problem
                );
            }

            return Error.NotFound(problem);
        }

        Dictionary<string, string> selected = new(StringComparer.Ordinal)
        {
            [PublicFilesSelections.Tiles] = tiles!,
        };

        // A chosen file the map does not need is left out when none is chosen,
        // it is misnamed or it is not in the container.
        async Task AddOptionalAsync(string key, string? chosen, string prefix)
        {
            if (
                !string.IsNullOrEmpty(chosen)
                && DatedFiles.IsMatch(chosen, prefix)
                && await InContainerAsync(
                    listing,
                    prefix,
                    chosen,
                    cancellationToken
                )
            )
            {
                selected[key] = chosen;
            }
        }

        await AddOptionalAsync(
            PublicFilesSelections.GeoNames,
            snapshot.Get<string>(SettingKeys.PlacesGeoNamesFile),
            DatedFiles.GeoNamesPrefix
        );
        await AddOptionalAsync(
            PublicFilesSelections.Seamap,
            snapshot.Get<string>(SettingKeys.BasemapSeamapFile),
            DatedFiles.SeamapPrefix
        );
        return selected;
    }
}
