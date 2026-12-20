/*
 * Module Name
 *
 *      DatedFilesFacts.cs
 *
 * Reference
 *
 *      docs/architecture/mapping/basemap-and-places.md#dated-map-files
 *
 * Abstract
 *
 *      The dated files the Owner chooses between: the one filter, the lists,
 *      the notices, and the GeoNames file choice.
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
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using NashaApi.Apis;
using NashaLib.Common;
using NashaLib.Mapping;
using NashaLib.Mapping.GeoNames;
using NashaLib.Settings;
using Xunit;

namespace NashaLib.Tests;

public sealed class DatedFilesFacts
{
    private sealed class FakeService(IEnumerable<string> files)
        : BlobServiceClient(
            new Uri("https://svnashatest.blob.core.windows.net/")
        )
    {
        public int Listings { get; set; }

        public int Downloads { get; set; }

        public override BlobContainerClient GetBlobContainerClient(
            string blobContainerName
        ) => new FakeContainer(this, blobContainerName, [.. files]);
    }

    private sealed class FakeContainer(
        FakeService owner,
        string name,
        List<string> files
    )
        : BlobContainerClient(
            new Uri($"https://svnashatest.blob.core.windows.net/{name}")
        )
    {
        public override AsyncPageable<BlobItem> GetBlobsAsync(
            BlobTraits traits = BlobTraits.None,
            BlobStates states = BlobStates.None,
            string? prefix = null,
            CancellationToken cancellationToken = default
        )
        {
            owner.Listings++;
            return new Listing([
                .. files
                    .Where(file =>
                        prefix is null
                        || file.StartsWith(prefix, StringComparison.Ordinal)
                    )
                    .Select(file => BlobsModelFactory.BlobItem(file)),
            ]);
        }

        public override BlobClient GetBlobClient(string blobName) =>
            new MissingBlob(owner, Uri, blobName);
    }

    private sealed class MissingBlob(
        FakeService owner,
        Uri container,
        string name
    ) : BlobClient(new Uri($"{container.AbsoluteUri.TrimEnd('/')}/{name}"))
    {
        public override Task<Response<BlobDownloadResult>> DownloadContentAsync(
            BlobDownloadOptions options,
            CancellationToken cancellationToken = default
        )
        {
            owner.Downloads++;
            throw new RequestFailedException(
                404,
                "missing",
                "BlobNotFound",
                null
            );
        }
    }

    private sealed class Listing(IReadOnlyList<BlobItem> items)
        : AsyncPageable<BlobItem>
    {
        public override async IAsyncEnumerable<Page<BlobItem>> AsPages(
            string? continuationToken = null,
            int? pageSizeHint = null
        )
        {
            await Task.CompletedTask;
            yield return Page<BlobItem>.FromValues(items, null, null!);
        }
    }

    private static DatedFileChoiceSource Source(
        DatedFileKind kind,
        FakeService service,
        NashaEnvironment environment = NashaEnvironment.Prod
    ) =>
        new(
            kind,
            new Lazy<BlobServiceClient>(service),
            Options.Create(new NashaOptions { Environment = environment })
        );

    [Theory]
    [InlineData("maptiles-20261209.pmtiles", true)]
    [InlineData("maptiles-99999999.pmtiles", true)]
    [InlineData("maptiles-2026120.pmtiles", false)]
    [InlineData("maptiles-202612090.pmtiles", false)]
    [InlineData("maptiles-2026120a.pmtiles", false)]
    [InlineData("tiles-20261209.pmtiles", false)]
    [InlineData("maptiles-20261209.pmtiles.bak", false)]
    [InlineData("maptiles-20261209.pmtiles\n", false)]
    [InlineData("sub/maptiles-20261209.pmtiles", false)]
    [InlineData("Maptiles-20261209.pmtiles", false)]
    [InlineData("geonames-20261209.pmtiles", false)]
    public void TheMapFileNameIsExactlyMaptilesAndEightDigits(
        string name,
        bool expected
    ) =>
        Assert.Equal(
            expected,
            DatedFiles.IsMatch(name, DatedFiles.MapTilesPrefix)
        );

    [Theory]
    [InlineData("geonames-20261214.pmtiles", true)]
    [InlineData("geonames-20261214.zip", false)]
    [InlineData("maptiles-20261214.pmtiles", false)]
    public void TheGeoNamesFileNameIsExactlyGeonamesAndEightDigitsWithThePmtilesSuffix(
        string name,
        bool expected
    ) =>
        Assert.Equal(
            expected,
            DatedFiles.IsMatch(name, DatedFiles.GeoNamesPrefix)
        );

    [Fact]
    public async Task TheListHoldsOnlyTheMatchingFilesNewestFirst()
    {
        FakeService service = new([
            "tiles-20261209.pmtiles",
            "maptiles-20261101.pmtiles",
            "maptiles-20261209.pmtiles",
            "maptiles-2026.pmtiles",
            "tiles.pmtiles",
            "current.json",
            "geonames-20261214.pmtiles",
        ]);

        IReadOnlyList<string> listed = await Source(
                DatedFileKind.MapTiles("basemap"),
                service
            )
            .ListAsync(CancellationToken.None);

        Assert.Equal(
            ["maptiles-20261209.pmtiles", "maptiles-20261101.pmtiles"],
            listed
        );
        Assert.Equal(
            ["geonames-20261214.pmtiles"],
            await Source(DatedFileKind.GeoNames("basemap"), service)
                .ListAsync(CancellationToken.None)
        );
    }

    [Fact]
    public async Task LocalListsNothingTouchesNoContainerAndSaysSoWithoutAWarning()
    {
        FakeService service = new(["maptiles-20261209.pmtiles"]);
        DatedFileChoiceSource local = Source(
            DatedFileKind.MapTiles("basemap"),
            service,
            NashaEnvironment.Local
        );

        Assert.Empty(await local.ListAsync(CancellationToken.None));
        SettingNotice? notice = await local.NoticeAsync(
            null,
            [],
            CancellationToken.None
        );

        Assert.Equal(
            new SettingNotice(
                "Local reads the file in the Nasha:Basemap folder.",
                Warning: false,
                Locked: true
            ),
            notice
        );
        Assert.Equal(0, service.Listings);
    }

    [Fact]
    public async Task TheNoticesSayWhatIsWrongInPlainWords()
    {
        DatedFileChoiceSource map = Source(
            DatedFileKind.MapTiles("basemap"),
            new FakeService([])
        );
        DatedFileChoiceSource places = Source(
            DatedFileKind.GeoNames("basemap"),
            new FakeService([])
        );

        SettingNotice? empty = await map.NoticeAsync(
            string.Empty,
            [],
            CancellationToken.None
        );
        SettingNotice? oneNoneChosen = await map.NoticeAsync(
            string.Empty,
            ["maptiles-20261209.pmtiles"],
            CancellationToken.None
        );
        SettingNotice? gone = await map.NoticeAsync(
            "maptiles-20261101.pmtiles",
            ["maptiles-20261209.pmtiles"],
            CancellationToken.None
        );
        SettingNotice? fine = await map.NoticeAsync(
            "maptiles-20261209.pmtiles",
            ["maptiles-20261209.pmtiles"],
            CancellationToken.None
        );
        SettingNotice? noPlaces = await places.NoticeAsync(
            null,
            ["geonames-20261214.pmtiles"],
            CancellationToken.None
        );

        Assert.Equal(
            new SettingNotice(
                "No map files in the basemap container yet. Copy one in first (runbook: basemap refresh).",
                Warning: false,
                Locked: true
            ),
            empty
        );
        Assert.Equal(
            new SettingNotice(
                "No basemap file is chosen. The map is not set up until one is.",
                Warning: true,
                Locked: false
            ),
            oneNoneChosen
        );
        Assert.StartsWith(
            "The chosen basemap file is not in the container.",
            gone!.Text,
            StringComparison.Ordinal
        );
        Assert.True(gone.Warning);
        Assert.Null(fine);
        Assert.Equal(
            "No GeoNames file is chosen; segments get no country until one is and a Reprocess runs.",
            noPlaces!.Text
        );
    }

    [Fact]
    public void TheCatalogHasNoRefreshRowAndTheGeoNamesRowRightUnderTheBasemapRow()
    {
        List<SettingDefinition> all = [.. SettingsCatalog.All];
        int basemap = all.FindIndex(setting =>
            setting.Key == SettingKeys.BasemapTilesFile
        );

        Assert.DoesNotContain(all, setting =>
            setting.Key == "Nasha:Basemap:Refresh"
            || setting.Label == "Refresh basemap"
        );
        Assert.Equal(SettingKeys.PlacesGeoNamesFile, all[basemap + 1].Key);
        Assert.Equal("GeoNames file in use", all[basemap + 1].Label);
        Assert.Equal(
            (
                "Basemap file in use",
                SettingType.Choice,
                SettingsCatalog.BasemapTilesChoiceSource
            ),
            (all[basemap].Label, all[basemap].Type, all[basemap].ChoiceSource)
        );
        Assert.Equal(
            ("Basemap", SettingsCatalog.GeoNamesChoiceSource),
            (all[basemap + 1].Section, all[basemap + 1].ChoiceSource)
        );
        Assert.Equal(
            "The dated map file the map loads. Pick one of the maptiles files in the basemap container.",
            all[basemap].Help
        );
    }

    [Theory]
    [InlineData("seamap-20261214.pmtiles", true)]
    [InlineData("seamap-20261214.zip", false)]
    [InlineData("seamap-2026121.pmtiles", false)]
    [InlineData("seamap-bvi-fll.pmtiles", false)]
    [InlineData("geonames-20261214.pmtiles", false)]
    public void TheSeamapFileNameIsExactlySeamapAndEightDigitsWithThePmtilesSuffix(
        string name,
        bool expected
    ) =>
        Assert.Equal(
            expected,
            DatedFiles.IsMatch(name, DatedFiles.SeamapPrefix)
        );

    [Fact]
    public async Task TheSeamapChoiceListsOnlyDatedSeamapFilesNewestFirstAndSaysWhatIsWrongInPlainWords()
    {
        FakeService service = new([
            "seamap-20261101.pmtiles",
            "seamap-20261214.pmtiles",
            "seamap-latest.pmtiles",
            "geonames-20261214.pmtiles",
            "seamap-20261214.pmtiles.bak",
        ]);
        DatedFileChoiceSource seamap = Source(
            DatedFileKind.Seamap("basemap"),
            service
        );

        Assert.Equal(
            ["seamap-20261214.pmtiles", "seamap-20261101.pmtiles"],
            await seamap.ListAsync(CancellationToken.None)
        );
        Assert.Equal(SettingsCatalog.SeamapChoiceSource, seamap.Name);
        Assert.Equal(
            new SettingNotice(
                "No Seamap files in the basemap container yet. Copy one in first (runbook: basemap refresh).",
                Warning: false,
                Locked: true
            ),
            await seamap.NoticeAsync(string.Empty, [], CancellationToken.None)
        );
        Assert.Equal(
            "No Seamap file is chosen. The seamarks are not available until one is.",
            (
                await seamap.NoticeAsync(
                    null,
                    ["seamap-20261214.pmtiles"],
                    CancellationToken.None
                )
            )!.Text
        );
        SettingNotice? gone = await seamap.NoticeAsync(
            "seamap-20261101.pmtiles",
            ["seamap-20261214.pmtiles"],
            CancellationToken.None
        );
        Assert.True(gone!.Warning);
        Assert.StartsWith(
            "The chosen Seamap file is not in the container.",
            gone.Text,
            StringComparison.Ordinal
        );
        Assert.Null(
            await seamap.NoticeAsync(
                "seamap-20261214.pmtiles",
                ["seamap-20261214.pmtiles"],
                CancellationToken.None
            )
        );
        Assert.Equal(
            new SettingNotice(
                "Local reads the file set in Nasha:Basemap:LocalSeamapFile.",
                Warning: false,
                Locked: true
            ),
            await Source(
                    DatedFileKind.Seamap("basemap"),
                    service,
                    NashaEnvironment.Local
                )
                .NoticeAsync(null, [], CancellationToken.None)
        );
    }

    [Fact]
    public void TheSeamapRowFollowsTheGeoNamesRowThenTheFourSwitchesAndDefaultMapViewIsGone()
    {
        List<SettingDefinition> all = [.. SettingsCatalog.All];
        int geoNames = all.FindIndex(setting =>
            setting.Key == SettingKeys.PlacesGeoNamesFile
        );

        Assert.Equal(
            (
                SettingKeys.BasemapSeamapFile,
                "Seamap file in use",
                SettingType.Choice,
                SettingsCatalog.SeamapChoiceSource,
                "Basemap"
            ),
            (
                all[geoNames + 1].Key,
                all[geoNames + 1].Label,
                all[geoNames + 1].Type,
                all[geoNames + 1].ChoiceSource,
                all[geoNames + 1].Section
            )
        );
        Assert.Equal(
            DatedFiles.PatternFor(DatedFiles.SeamapPrefix),
            all[geoNames + 1].Pattern
        );
        Assert.Equal(
            [
                SettingKeys.BasemapGeoNamesPublic,
                SettingKeys.BasemapGeoNamesPrivate,
                SettingKeys.BasemapSeamapPublic,
                SettingKeys.BasemapSeamapPrivate,
            ],
            all.Skip(geoNames + 2).Take(4).Select(setting => setting.Key)
        );
        Assert.DoesNotContain(all, setting =>
            setting.Key == "Nasha:Map:DefaultView"
            || setting.Label == "Default map view"
        );
        Assert.True(all[geoNames + 1].Wired);
    }

    private static async Task<ISettingsReader> ReaderWithAsync(string? chosen)
    {
        InMemorySettingsStore store = new();
        await DatedFileSettingsStore.SetAsync(
            store,
            SettingKeys.PlacesGeoNamesFile,
            chosen
        );
        return new SettingsReader(
            store,
            new FixedTimeProvider(
                new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeSpan.Zero)
            )
        );
    }

    [Fact]
    public async Task NoChoiceGivesNullForEveryPointOneWarningAndTheRunGoesOn()
    {
        FakeService service = new([]);
        FakeLogger<GeoNamesCountries> log = new();
        GeoNamesCountries lookup = new(
            new ChosenGeoNamesFile(
                service.GetBlobContainerClient("basemap"),
                await ReaderWithAsync(null)
            ),
            log
        );

        Assert.Null(
            await lookup.CountryAtAsync(1.0, 1.0, CancellationToken.None)
        );
        Assert.Null(
            await lookup.CountryAtAsync(2.0, 2.0, CancellationToken.None)
        );

        Assert.Equal(
            LogLevel.Warning,
            Assert.Single(log.Collector.GetSnapshot()).Level
        );
        Assert.Equal(0, service.Downloads);
    }

    [Fact]
    public async Task AChosenBlobThatIsNotThereGivesNullAndOneWarningAndAnInvalidNameIsNeverRead()
    {
        FakeService service = new([]);
        FakeLogger<GeoNamesCountries> log = new();
        GeoNamesCountries missing = new(
            new ChosenGeoNamesFile(
                service.GetBlobContainerClient("basemap"),
                await ReaderWithAsync("geonames-20261214.pmtiles")
            ),
            log
        );

        Assert.Null(
            await missing.CountryAtAsync(1.0, 1.0, CancellationToken.None)
        );
        Assert.Null(
            await missing.CountryAtAsync(1.0, 1.0, CancellationToken.None)
        );
        Assert.Equal(
            LogLevel.Warning,
            Assert.Single(log.Collector.GetSnapshot()).Level
        );
        Assert.True(service.Downloads > 0);

        FakeService other = new([]);
        GeoNamesCountries invalid = new(
            new ChosenGeoNamesFile(
                other.GetBlobContainerClient("basemap"),
                await ReaderWithAsync("tiles-20261214.pmtiles")
            ),
            new FakeLogger<GeoNamesCountries>()
        );
        Assert.Null(
            await invalid.CountryAtAsync(1.0, 1.0, CancellationToken.None)
        );
        Assert.Equal(0, other.Downloads);
    }

    [Fact]
    public async Task TheChosenFileIsTheOnlyOneReadAndAChangedChoiceGetsAFreshReader()
    {
        FakeService service = new([
            "geonames-20261101.pmtiles",
            "geonames-20261214.pmtiles",
        ]);
        InMemorySettingsStore store = new();
        await DatedFileSettingsStore.SetAsync(
            store,
            SettingKeys.PlacesGeoNamesFile,
            "geonames-20261101.pmtiles"
        );
        ChosenGeoNamesFile chosen = new(
            service.GetBlobContainerClient("basemap"),
            new SettingsReader(store, TimeProvider.System)
        );

        PmTilesReader first = await chosen.GetAsync(CancellationToken.None);
        Assert.Same(first, await chosen.GetAsync(CancellationToken.None));
        Assert.Equal(0, service.Listings);

        await DatedFileSettingsStore.SetAsync(
            store,
            SettingKeys.PlacesGeoNamesFile,
            "geonames-20261214.pmtiles"
        );
        PmTilesReader reader = await new ChosenGeoNamesFile(
            service.GetBlobContainerClient("basemap"),
            new SettingsReader(store, TimeProvider.System)
        ).GetAsync(CancellationToken.None);
        Assert.NotSame(first, reader);
    }

    [Fact]
    public async Task TheGeoNamesWarmUpSkipsCleanlyWithNoChoiceAndIsQuietInLocal()
    {
        FakeService service = new([]);
        FakeLogger<GeoNamesCountries> log = new();
        GeoNamesCountries lookup = new(
            new ChosenGeoNamesFile(
                service.GetBlobContainerClient("basemap"),
                await ReaderWithAsync(null)
            ),
            log
        );
        using GeoNamesWarmUpService warm = new(
            lookup,
            Options.Create(
                new NashaOptions { Environment = NashaEnvironment.Prod }
            ),
            new FakeLogger<GeoNamesWarmUpService>()
        );

        await warm.StartAsync(CancellationToken.None);
        await warm.ExecuteTask!;

        Assert.Equal(
            LogLevel.Warning,
            Assert.Single(log.Collector.GetSnapshot()).Level
        );

        FakeLogger<GeoNamesCountries> localLog = new();
        GeoNamesCountries localLookup = new(
            new ChosenGeoNamesFile(
                service.GetBlobContainerClient("basemap"),
                await ReaderWithAsync(null)
            ),
            localLog
        );
        using GeoNamesWarmUpService local = new(
            localLookup,
            Options.Create(
                new NashaOptions { Environment = NashaEnvironment.Local }
            ),
            new FakeLogger<GeoNamesWarmUpService>()
        );
        await local.StartAsync(CancellationToken.None);
        await local.ExecuteTask!;
        Assert.Empty(localLog.Collector.GetSnapshot());
    }

    [Fact]
    public async Task TheGeoNamesWarmUpDoesNotThrowWhenTheChosenBlobIsMissingAndRespectsCancellation()
    {
        FakeService service = new([]);
        GeoNamesCountries lookup = new(
            new ChosenGeoNamesFile(
                service.GetBlobContainerClient("basemap"),
                await ReaderWithAsync("geonames-20261214.pmtiles")
            ),
            new FakeLogger<GeoNamesCountries>()
        );

        await lookup.WarmUpAsync(CancellationToken.None);

        using CancellationTokenSource cancelled = new();
        await cancelled.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            lookup.WarmUpAsync(cancelled.Token)
        );
    }

    [Fact]
    public async Task TheGeoNamesWarmUpReadsTheHeaderOnceSoALaterLookupMakesNoSecondOpeningRead()
    {
        CountingRangeSource source = new(
            TinyPmTiles.Build([new FakePlace(1, 1.0, 1.0, "AA")])
        );
        GeoNamesCountries lookup = new(
            new FixedPmTilesProvider(new PmTilesReader(source)),
            new FakeLogger<GeoNamesCountries>()
        );

        await lookup.WarmUpAsync(CancellationToken.None);
        Assert.Single(source.Reads);
        Assert.Equal(
            "AA",
            await lookup.CountryAtAsync(1.0, 1.0, CancellationToken.None)
        );

        Assert.Equal(2, source.Reads.Count);
        Assert.Equal(1, source.Reads.Count(read => read.Offset == 0));
    }
}

internal static class DatedFileSettingsStore
{
    public static Task SetAsync(
        ISettingsStore store,
        string key,
        string? value
    ) =>
        store.UpdateAsync(
            Vessels.Nasha,
            SettingDocuments.IdOf("map"),
            body =>
            {
                body["values"] = new JsonObject { [key] = value };
                return Result.Success();
            },
            CancellationToken.None
        );
}
