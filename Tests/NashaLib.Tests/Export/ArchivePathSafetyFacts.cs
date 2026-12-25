/*
 * Module Name
 *
 *      ArchivePathSafetyFacts.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 5
 *
 * Abstract
 *
 *      The paths a manifest names, links in the folder, an empty files hash
 *      and blob names with two dots.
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
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Export;
using Xunit;

namespace NashaLib.Tests;

public sealed class ArchivePathSafetyFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static Dictionary<string, string[]> OneProject() =>
        new()
        {
            ["logbook"] =
            [
                """{"id":"project:p1","type":"project","vesselId":"nasha"}""",
            ],
        };

    private static void EditManifest(
        ImportTestArchive archive,
        string from,
        string to
    )
    {
        string path = Path.Combine(archive.Folder, "manifest.json");
        string text = File.ReadAllText(path);
        Assert.Contains(from, text);
        File.WriteAllText(path, text.Replace(from, to));
    }

    [Theory]
    [InlineData("data/logbook.ndjson", "../logbook.ndjson")]
    [InlineData("data/logbook.ndjson", "/tmp/logbook.ndjson")]
    [InlineData("data/logbook.ndjson", "data/../data/logbook.ndjson")]
    [InlineData("files-index.json", "../files-index.json")]
    public async Task AManifestPathOutsideTheArchiveIsRefused(
        string from,
        string to
    )
    {
        using ImportTestArchive archive = ImportTestArchive.Create(
            OneProject()
        );
        EditManifest(archive, $"\"{from}\"", $"\"{to}\"");

        Result<ArchiveManifest> result = await ArchiveFiles.ReadManifestAsync(
            archive.Folder,
            None
        );

        Assert.True(result.IsFailure);
        Assert.Contains("unexpected", result.Error.Message);
    }

    [Fact]
    public async Task ASettingsOrPeoplePathOutsideTheArchiveIsRefused()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(
            OneProject(),
            settingsText: "{}"
        );
        EditManifest(archive, "\"settings.json\"", "\"../settings.json\"");

        Result<ArchiveManifest> settings = await ArchiveFiles.ReadManifestAsync(
            archive.Folder,
            None
        );

        Assert.True(settings.IsFailure);
        Assert.Equal(
            "The manifest names an unexpected people file: ../x.",
            ArchiveFiles.CheckManifestPaths(
                archive.Manifest with
                {
                    People = new Dictionary<string, ManifestFile>
                    {
                        ["../x"] = new("../x", "a"),
                    },
                }
            )
        );
    }

    [Fact]
    public async Task ALinkInsideTheArchiveIsRefused()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using ImportTestArchive archive = ImportTestArchive.Create(
            OneProject()
        );
        File.CreateSymbolicLink(
            Path.Combine(archive.Folder, "data", "link.ndjson"),
            Path.Combine(archive.Folder, "data", "logbook.ndjson")
        );

        Result<ArchiveManifest> result = await ArchiveFiles.ReadManifestAsync(
            archive.Folder,
            None
        );

        Assert.True(result.IsFailure);
        Assert.Contains("is a link", result.Error.Message);
    }

    [Fact]
    public async Task AnEmptyFilesHashWithFilesListedIsRefusedByImportAndVerify()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(
            OneProject(),
            [new TestFile("media", "nasha/a", "photo")]
        );
        File.WriteAllText(
            Path.Combine(archive.Folder, "files/media/nasha/a"),
            "TAMPERED"
        );
        EditManifest(archive, archive.Manifest.Files.Sha256, string.Empty);
        ArchiveManifest manifest = (
            await ArchiveFiles.ReadManifestAsync(archive.Folder, None)
        ).Value;

        IReadOnlyList<string> problems = await ImportArchive.CheckAsync(
            archive.Folder,
            manifest,
            None
        );
        PartVerifyResult verified = await new FilesExporter(
            new InMemoryExportBlobs()
        ).VerifyAsync(
            new VerifyContext
            {
                Folder = archive.Folder,
                Manifest = manifest,
                Out = TextWriter.Null,
            },
            None
        );

        Assert.Contains(problems, problem => problem.Contains("no SHA-256"));
        Assert.False(verified.Ok);
        Assert.Contains("no SHA-256", verified.Problems.Single());
    }

    [Fact]
    public async Task ADocumentsOnlyArchiveHasNoFilesHashAndIsAccepted()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(
            OneProject()
        );
        File.Delete(Path.Combine(archive.Folder, "files-index.json"));
        EditManifest(archive, archive.Manifest.Files.Sha256, string.Empty);
        ArchiveManifest manifest = (
            await ArchiveFiles.ReadManifestAsync(archive.Folder, None)
        ).Value;

        Assert.Empty(
            await ImportArchive.CheckAsync(archive.Folder, manifest, None)
        );
    }

    [Theory]
    [InlineData("nasha/a..b.jpg", true)]
    [InlineData("a..b", true)]
    [InlineData("nasha/../b", false)]
    [InlineData("..", false)]
    [InlineData("a//b", false)]
    [InlineData("./a", false)]
    [InlineData("/a", false)]
    [InlineData("a\\b", false)]
    public void ABlobNameIsRefusedOnlyForAnUnsafeSegment(string name, bool safe)
    {
        Assert.Equal(safe, ArchiveFiles.UnsafeBlobName(name) is null);
    }

    [Fact]
    public async Task ABlobNamedWithTwoDotsInsideASegmentImportsWhole()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(
            OneProject(),
            [new TestFile("media", "nasha/a..b.jpg", "photo")]
        );
        ImportRig rig = new();

        Result result = await rig.RunAsync(archive, apply: true);

        Assert.True(result.IsSuccess, rig.Output);
        Assert.Equal("photo", rig.Blobs.TextOf("media", "nasha/a..b.jpg"));
    }
}
