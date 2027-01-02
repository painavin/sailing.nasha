/*
 * Module Name
 *
 *      ExportCoverageFacts.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 4.1
 *
 * Abstract
 *
 *      The coverage checks: a container the catalog does not know stops the export, counts either side of a read explain the lines (a value on each limit), and a change during the run is reported.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Export;
using Xunit;

namespace NashaLib.Tests;

public sealed class ExportCoverageFacts
{
    private static CancellationToken None => CancellationToken.None;

    [Fact]
    public async Task ACosmosContainerNotInTheCatalogStopsTheExport()
    {
        using ExportHarness harness = new();
        harness.Discovery = new FixedExportContainerDiscovery(
            [.. ExportCatalog.Included(CatalogStore.Cosmos), "alarms"],
            [.. ExportCatalog.Included(CatalogStore.Blob)]
        );

        Result result = await harness.ExportAsync();

        Assert.Equal(ErrorKind.Conflict, result.Error!.Kind);
        Assert.Contains("Cosmos container \"alarms\"", result.Error!.Message);
        Assert.False(Directory.Exists(harness.Out("archive-unfinished")));
    }

    [Fact]
    public async Task ABlobContainerNotInTheCatalogStopsTheExport()
    {
        using ExportHarness harness = new();
        harness.Discovery = new FixedExportContainerDiscovery(
            [.. ExportCatalog.Included(CatalogStore.Cosmos)],
            [.. ExportCatalog.Included(CatalogStore.Blob), "documents"]
        );

        Result result = await harness.ExportAsync();

        Assert.Contains("blob container \"documents\"", result.Error!.Message);
    }

    [Fact]
    public async Task ExcludedContainersThatExistAreFine()
    {
        using ExportHarness harness = new();
        harness.Discovery = new FixedExportContainerDiscovery(
            ["logbook", "content", "readings", "telemetry"],
            ["media", "raw", "site", "audit", "basemap", "app-package"]
        );

        ExportHarness.Succeeded(await harness.ExportAsync());
    }

    [Fact]
    public async Task AnIncludedContainerThatIsMissingIsAWarning()
    {
        using ExportHarness harness = new();
        harness.Discovery = new FixedExportContainerDiscovery(
            ["logbook", "content", "readings"],
            ["media", "raw", "site"]
        );

        ExportHarness.Succeeded(await harness.ExportAsync());

        Assert.Contains(
            "the Cosmos container \"telemetry\" is in the catalog but does not exist",
            harness.Console.OutWriter.ToString()
        );
    }

    [Fact]
    public async Task OnlyTheSettingsPartSkipsTheContainerCheck()
    {
        using ExportHarness harness = new();
        harness.Discovery = new FixedExportContainerDiscovery(["alarms"], []);

        Result result = await harness
            .ExportCommand()
            .RunAsync(
                new ExportCommandOptions
                {
                    Part = "settings",
                    Out = harness.Out("settings.json"),
                },
                None
            );

        ExportHarness.Succeeded(result);
    }

    [Theory]
    [InlineData(10, 10, 10, 0, true)]
    [InlineData(10, 12, 10, 0, true)]
    [InlineData(10, 12, 12, 0, true)]
    [InlineData(10, 12, 9, 0, false)]
    [InlineData(10, 12, 13, 0, false)]
    [InlineData(10, 10, 9, 1, true)]
    [InlineData(10, 10, 8, 1, false)]
    public void TheCountsMustExplainTheLines(
        int before,
        int after,
        int written,
        int leftOut,
        bool ok
    )
    {
        Result<string?> result = ExportCoverage.Reconcile(
            "logbook",
            before,
            after,
            written,
            leftOut
        );

        Assert.Equal(ok, result.IsSuccess);
        if (ok)
        {
            Assert.Equal(before != after, result.Value is not null);
        }
    }

    [Fact]
    public async Task ADocumentWrittenDuringTheRunIsNamedInTheManifest()
    {
        using ExportHarness harness = new();
        harness.Doc("logbook", "a", "task");
        // The count before sees 1; the read adds a second document.
        harness.Sources["logbook"].OnRead = _ =>
            harness.Doc("logbook", "b", "task");

        string path = await harness.ExportAllAsync();

        ArchiveFileManifest manifest = harness
            .Files
            .Archives[Path.GetFullPath(path)]
            .Manifest!;
        Assert.Equal(
            ["logbook: 1 documents before the export, 2 after, 2 read"],
            manifest.ChangedDuringExport
        );
        Assert.Contains(
            "changed during the export",
            harness.Console.OutWriter.ToString()
        );
    }

    [Fact]
    public async Task ABlobAddedDuringTheRunIsNamedAndNotInTheArchive()
    {
        using ExportHarness harness = new();
        harness.Blobs.Add("media", "nasha/posts/aaaaaaaa/one", [1]);
        ChangingBlobs blobs = new(harness.Blobs);
        FilesExporter exporter = new(blobs);
        ArchiveManifestBuilder builder = new(
            "nasha",
            "local",
            "archive-id",
            ExportHarness.Start
        );
        await using IArchiveWriter writer = (
            await harness.Files.CreateAsync(harness.ArchivePath("f"), None)
        ).Value;

        Result result = await exporter.ExportAsync(
            new ExportContext
            {
                Archive = writer,
                VesselId = "nasha",
                Environment = NashaEnvironment.Local,
                Clock = harness.Clock,
                Actor = "local:test",
                Out = TextWriter.Null,
            },
            builder,
            None
        );

        ExportHarness.Succeeded(result);
        ArchiveFileManifest manifest = builder.Build(ExportHarness.Start);
        Assert.Equal(1, manifest.Parts.Files!.Count);
        Assert.Equal(
            [
                "media/nasha/posts/aaaaaaaa/two was added during the export and is not in this archive",
            ],
            manifest.ChangedDuringExport
        );
    }

    [Fact]
    public async Task ABlobRemovedBetweenListingAndReadingIsNamed()
    {
        using ExportHarness harness = new();
        harness.Blobs.Add("media", "nasha/posts/aaaaaaaa/one", [1]);
        FileNotFoundBlobs blobs = new(harness.Blobs);
        FilesExporter exporter = new(blobs);
        ArchiveManifestBuilder builder = new(
            "nasha",
            "local",
            "archive-id",
            ExportHarness.Start
        );
        await using IArchiveWriter writer = (
            await harness.Files.CreateAsync(harness.ArchivePath("f"), None)
        ).Value;

        await exporter.ExportAsync(
            new ExportContext
            {
                Archive = writer,
                VesselId = "nasha",
                Environment = NashaEnvironment.Local,
                Clock = harness.Clock,
                Actor = "local:test",
                Out = TextWriter.Null,
            },
            builder,
            None
        );

        ArchiveFileManifest manifest = builder.Build(ExportHarness.Start);
        Assert.Equal(0, manifest.Parts.Files!.Count);
        Assert.Contains(
            "media/nasha/posts/aaaaaaaa/one was removed during the export",
            manifest.ChangedDuringExport
        );
        Assert.Empty(harness.Files.Unfinished!.Files);
    }

    [Theory]
    [InlineData("../x")]
    [InlineData("a/../b")]
    [InlineData("/abs")]
    [InlineData("a//b")]
    [InlineData("a\\b")]
    public async Task ABlobNameThatLeavesTheFolderStopsTheExport(string name)
    {
        using ExportHarness harness = new();
        harness.Blobs.Add("media", name, [1]);

        Result result = await harness.ExportAsync();

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.False(File.Exists(harness.Out("x")));
    }

    // Adds a blob once the first listing is done.
    private sealed class ChangingBlobs(InMemoryExportBlobs inner) : IExportBlobs
    {
        private int _lists;

        public async IAsyncEnumerable<ExportBlob> ListAsync(
            string container,
            [System.Runtime.CompilerServices.EnumeratorCancellation]
                CancellationToken cancellationToken
        )
        {
            if (container == "media" && _lists++ == 1)
            {
                inner.Add(container, "nasha/posts/aaaaaaaa/two", [2]);
            }

            await foreach (
                ExportBlob blob in inner.ListAsync(container, cancellationToken)
            )
            {
                yield return blob;
            }
        }

        public Task<Stream> OpenReadAsync(
            ExportBlob blob,
            CancellationToken token
        ) => inner.OpenReadAsync(blob, token);

        public Task<ExportBlob?> FindAsync(
            string container,
            string name,
            CancellationToken token
        ) => inner.FindAsync(container, name, token);

        public Task UploadAsync(
            ExportBlob blob,
            Stream content,
            CancellationToken token
        ) => inner.UploadAsync(blob, content, token);

        public Task<string> HashAsync(
            ExportBlob blob,
            CancellationToken token
        ) => inner.HashAsync(blob, token);
    }

    private sealed class FileNotFoundBlobs(InMemoryExportBlobs inner)
        : IExportBlobs
    {
        public IAsyncEnumerable<ExportBlob> ListAsync(
            string container,
            CancellationToken token
        ) => inner.ListAsync(container, token);

        public Task<Stream> OpenReadAsync(
            ExportBlob blob,
            CancellationToken token
        ) => throw new FileNotFoundException("gone");

        public Task<ExportBlob?> FindAsync(
            string container,
            string name,
            CancellationToken token
        ) => inner.FindAsync(container, name, token);

        public Task UploadAsync(
            ExportBlob blob,
            Stream content,
            CancellationToken token
        ) => inner.UploadAsync(blob, content, token);

        public Task<string> HashAsync(
            ExportBlob blob,
            CancellationToken token
        ) => inner.HashAsync(blob, token);
    }
}
