/*
 * Module Name
 *
 *      DatedFileChoiceSource.cs
 *
 * Abstract
 *
 *      Lists the dated files of one kind in the basemap container for the
 *      Owner's pick, newest first, and says in words what is wrong when nothing
 *      valid is chosen. Used for the map file and the GeoNames file; Local has
 *      no container, so the list is empty.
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
using Azure.Storage.Blobs;
using Microsoft.Extensions.Options;
using NashaLib.Common;
using NashaLib.Mapping;
using NashaLib.Settings;

namespace NashaApi.Apis;

// What one kind of file is called, where it lives and what the row says;
// required values are set by the caller.
public sealed class DatedFileKind
{
    public required string SourceName { get; init; }

    public required string Prefix { get; init; }

    public required string ContainerName { get; init; }

    public required string Noun { get; init; }

    public required string LocalText { get; init; }

    public string NotChosenText { get; init; } = string.Empty;

    public string MissingText { get; init; } = string.Empty;

    public static DatedFileKind MapTiles(string containerName) =>
        new()
        {
            SourceName = SettingsCatalog.BasemapTilesChoiceSource,
            Prefix = DatedFiles.MapTilesPrefix,
            ContainerName = containerName,
            Noun = "map",
            LocalText = "Local reads the file in the Nasha:Basemap folder.",
            NotChosenText =
                "No basemap file is chosen. The map is not set up until one is.",
            MissingText =
                "The chosen basemap file is not in the container. The map is not set up until another is chosen.",
        };

    public static DatedFileKind Seamap(string containerName) =>
        new()
        {
            SourceName = SettingsCatalog.SeamapChoiceSource,
            Prefix = DatedFiles.SeamapPrefix,
            ContainerName = containerName,
            Noun = "Seamap",
            LocalText =
                "Local reads the file set in Nasha:Basemap:LocalSeamapFile.",
            NotChosenText =
                "No Seamap file is chosen. The seamarks are not available until one is.",
            MissingText =
                "The chosen Seamap file is not in the container. The seamarks are not available until another is chosen.",
        };

    public static DatedFileKind GeoNames(string containerName) =>
        new()
        {
            SourceName = SettingsCatalog.GeoNamesChoiceSource,
            Prefix = DatedFiles.GeoNamesPrefix,
            ContainerName = containerName,
            Noun = "GeoNames",
            LocalText = "Local reads the file set in Nasha:Places.",
            NotChosenText =
                "No GeoNames file is chosen; segments get no country until one is and a Reprocess runs.",
            MissingText =
                "The chosen GeoNames file is not in the container; segments get no country until another is chosen and a Reprocess runs.",
        };
}

public sealed class DatedFileChoiceSource(
    DatedFileKind kind,
    Lazy<BlobServiceClient> lazyService,
    IOptions<NashaOptions> nasha
) : ISettingChoiceSource
{
    public string Name => kind.SourceName;

    public async Task<IReadOnlyList<string>> ListAsync(
        CancellationToken cancellationToken
    )
    {
        if (nasha.Value.Environment == NashaEnvironment.Local)
        {
            return [];
        }

        // A listing failure is infrastructure: it throws, and the host answers
        // 500 rather than showing an empty list.
        return await DatedFiles.ListAsync(
            lazyService.Value.GetBlobContainerClient(kind.ContainerName),
            kind.Prefix,
            cancellationToken
        );
    }

    public Task<SettingNotice?> NoticeAsync(
        string? chosen,
        IReadOnlyList<string> listed,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(listed);

        if (nasha.Value.Environment == NashaEnvironment.Local)
        {
            return Task.FromResult<SettingNotice?>(
                new SettingNotice(kind.LocalText, Warning: false, Locked: true)
            );
        }

        SettingNotice? notice = string.IsNullOrEmpty(chosen)
            ? listed.Count == 0
                ? new SettingNotice(
                    $"No {kind.Noun} files in the basemap container yet. Copy one in first (runbook: basemap refresh).",
                    Warning: false,
                    Locked: true
                )
                : new SettingNotice(
                    kind.NotChosenText,
                    Warning: true,
                    Locked: false
                )
            : listed.Contains(chosen, StringComparer.Ordinal)
                ? null
                : new SettingNotice(
                    kind.MissingText,
                    Warning: true,
                    Locked: false
                );
        return Task.FromResult<SettingNotice?>(notice);
    }
}
