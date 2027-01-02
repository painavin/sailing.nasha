/*
 * Module Name
 *
 *      ExportArchiveFacts.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md sections 4 and 6
 *
 * Abstract
 *
 *      The export writes every part into one archive file through the
 *      writer, in the right order, with the manifest last, and leaves an
 *      unfinished file behind when a part fails. (The real file is tested
 *      by ExportImportRoundTripFacts and the archive file facts.)
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Export;
using Xunit;

namespace NashaLib.Tests;

public sealed class ExportArchiveFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static ExportHarness Seeded()
    {
        ExportHarness harness = new();
        harness.Doc("logbook", "task-b", "task");
        harness.Doc("logbook", "project-a", "project");
        harness.Doc("logbook", "settings:alerts", "setting");
        harness.Doc("telemetry", "gps-fix-1", "gpsFix");
        harness.Doc("content", "post-1", "post");
        harness.Doc("readings", "series-1", "series", ",\"ttl\":7776000");
        harness.Blobs.Add(
            "media",
            "nasha/posts/aaaaaaaa/bbbb",
            [1, 2, 3],
            "image/jpeg",
            new Dictionary<string, string> { ["kind"] = "photo" }
        );
        harness.Blobs.Add("raw", "raw/kml/2026/12/abc.kml.gz", [9]);
        return harness;
    }

    private static FakeArchive Made(ExportHarness harness, string path) =>
        harness.Files.Archives[Path.GetFullPath(path)];

    [Fact]
    public async Task WritesEveryPartAndSealsWithTheManifestLast()
    {
        using ExportHarness harness = Seeded();

        string path = await harness.ExportAllAsync();

        FakeArchive archive = Made(harness, path);
        Assert.True(File.Exists(path));
        Assert.False(File.Exists(path + ArchiveFileFormat.UnfinishedSuffix));
        Assert.NotNull(archive.Manifest);
        Assert.Equal(ArchiveFileFormat.Format, archive.Manifest.Format);
        Assert.Equal(ArchiveFileFormat.Version, archive.Manifest.Version);
        Assert.Equal("nasha", archive.Manifest.VesselId);
        Assert.Equal("local", archive.Manifest.ExportedFrom);
        Assert.NotEmpty(archive.Manifest.ArchiveId);
        Assert.Equal(ExportHarness.Start, archive.Manifest.StartedAt);
        Assert.Equal(1, archive.Manifest.Parts.Settings!.Count);
        Assert.Equal(0, archive.Manifest.Parts.Audit!.Count);
    }

    [Fact]
    public async Task DocumentsLeaveOutSettingsDocumentsAndCountByType()
    {
        using ExportHarness harness = Seeded();
        harness.Doc("logbook", "task-c", "task");

        string path = await harness.ExportAllAsync();

        FakeArchive archive = Made(harness, path);
        ArchiveDocumentsCount documents = archive.Manifest!.Parts.Documents!;
        ArchiveContainerCount logbook = documents.Containers["logbook"];
        Assert.Equal(3, logbook.Count);
        Assert.Equal(2, logbook.Types["task"]);
        Assert.Equal(1, logbook.Types["project"]);
        Assert.False(logbook.Types.ContainsKey("setting"));
        Assert.Equal(1, documents.LeftOut["setting"]);
        Assert.Equal(
            ["project-a", "task-b", "task-c"],
            archive
                .Documents.Where(row => row.Container == "logbook")
                .Select(row => row.Id)
                .Order()
        );
        Assert.All(archive.Documents, row =>
            Assert.Equal("nasha", row.VesselId)
        );
    }

    [Fact]
    public async Task FilesKeepTheirTypeMetadataSizeAndSha256()
    {
        using ExportHarness harness = Seeded();

        string path = await harness.ExportAllAsync();

        FakeArchive archive = Made(harness, path);
        ArchiveFilesCount files = archive.Manifest!.Parts.Files!;
        Assert.Equal(2, files.Count);
        Assert.Equal(4, files.Bytes);
        ArchiveFileInfo media = archive
            .Files[("media", "nasha/posts/aaaaaaaa/bbbb")]
            .Info;
        Assert.Equal("image/jpeg", media.ContentType);
        Assert.Equal("photo", media.Metadata["kind"]);
        ArchiveFileInfo raw = archive
            .Files[("raw", "raw/kml/2026/12/abc.kml.gz")]
            .Info;
        Assert.Null(raw.ContentType);
        Assert.Equal(
            System.Convert.ToHexStringLower(SHA256.HashData(new byte[] { 9 })),
            raw.Sha256
        );
    }

    [Fact]
    public async Task SystemPropertiesAreRemovedAndNothingElseChanges()
    {
        using ExportHarness harness = new();
        harness
            .Sources["logbook"]
            .Add(
                "nasha",
                "{\"vesselId\":\"nasha\",\"type\":\"task\",\"id\":\"t1\",\"_rid\":\"x\",\"_etag\":\"y\",\"_ts\":1,\"_self\":\"s\",\"_attachments\":\"a\",\"title\":\"Mend \\\"it\\\"\",\"cost\":12.50}"
            );

        string path = await harness.ExportAllAsync();

        Assert.Equal(
            "{\"cost\":12.50,\"id\":\"t1\",\"title\":\"Mend \\u0022it\\u0022\",\"type\":\"task\",\"vesselId\":\"nasha\"}",
            Assert.Single(Made(harness, path).Documents).Body
        );
    }

    [Fact]
    public async Task OtherVesselsDocumentsAreNotExported()
    {
        using ExportHarness harness = new();
        harness
            .Sources["logbook"]
            .Add(
                "sim",
                "{\"id\":\"s1\",\"type\":\"task\",\"vesselId\":\"sim\"}"
            );

        string path = await harness.ExportAllAsync();

        Assert.Empty(Made(harness, path).Documents);
    }

    [Fact]
    public async Task ThePartsAreWrittenInTheOrderDocumentsFilesSettings()
    {
        using ExportHarness harness = Seeded();

        await harness.ExportAllAsync();

        string text = harness.Console.OutWriter.ToString();
        Assert.True(
            text.IndexOf("Exporting documents", System.StringComparison.Ordinal)
                < text.IndexOf(
                    "Exporting files",
                    System.StringComparison.Ordinal
                )
                && text.IndexOf(
                    "Exporting files",
                    System.StringComparison.Ordinal
                )
                    < text.IndexOf(
                        "Exporting settings",
                        System.StringComparison.Ordinal
                    )
        );
    }

    [Fact]
    public async Task OnePartAloneMakesAnArchiveWithOnlyThatPart()
    {
        using ExportHarness harness = Seeded();

        Result result = await harness.ExportAsync("documents");

        ExportHarness.Succeeded(result);
        FakeArchive archive = Made(harness, harness.ArchivePath("archive"));
        Assert.NotNull(archive.Manifest!.Parts.Documents);
        Assert.Null(archive.Manifest.Parts.Files);
        Assert.Empty(archive.Files);
    }

    [Fact]
    public async Task AFailedPartLeavesAnUnfinishedFileWithNoManifestRow()
    {
        using ExportHarness harness = Seeded();
        harness.ExtraParts[0] = new FailingPart(ArchivePartNames.Settings);

        Result result = await harness.ExportAsync();

        Assert.True(result.IsFailure);
        string path = harness.ArchivePath("archive");
        Assert.False(File.Exists(path));
        Assert.True(File.Exists(path + ArchiveFileFormat.UnfinishedSuffix));
        Assert.Null(harness.Files.Unfinished!.Manifest);
        Assert.Contains(
            "no manifest row",
            harness.Console.OutWriter.ToString()
        );
        Assert.Empty(harness.Audit.Entries);
        Result verified = await harness
            .VerifyCommand()
            .RunAsync(
                new VerifyCommandOptions
                {
                    File = path + ArchiveFileFormat.UnfinishedSuffix,
                },
                None
            );
        Assert.True(verified.IsFailure);
    }

    [Fact]
    public async Task AnExistingFileOrALeftoverIsNeverWrittenInto()
    {
        using ExportHarness harness = Seeded();
        File.WriteAllText(harness.ArchivePath("archive"), "keep");

        Result result = await harness.ExportAsync();

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Equal("keep", File.ReadAllText(harness.ArchivePath("archive")));
        File.Delete(harness.ArchivePath("archive"));
        File.WriteAllText(
            harness.ArchivePath("archive") + ArchiveFileFormat.UnfinishedSuffix,
            "left"
        );
        Assert.True((await harness.ExportAsync()).IsFailure);
    }

    [Fact]
    public async Task TemplateIsForSettingsOnly()
    {
        using ExportHarness harness = Seeded();

        Result result = await harness
            .ExportCommand()
            .RunAsync(
                new ExportCommandOptions
                {
                    Out = harness.ArchivePath("archive"),
                    Template = true,
                },
                None
            );

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.False(File.Exists(harness.ArchivePath("archive")));
    }

    [Fact]
    public async Task ASettingsExportWritesOnlyThatFileAndNoArchive()
    {
        using ExportHarness harness = Seeded();

        Result result = await harness
            .ExportCommand()
            .RunAsync(
                new ExportCommandOptions
                {
                    Part = "settings",
                    Out = harness.Out("sub/settings.json"),
                    Template = true,
                },
                None
            );

        ExportHarness.Succeeded(result);
        Assert.True(File.Exists(harness.Out("sub/settings.json")));
        Assert.Single(Directory.GetFileSystemEntries(harness.Out("sub")));
        Assert.Empty(harness.Files.Archives);
        Assert.Empty(harness.Audit.Entries);
    }

    [Fact]
    public async Task AWholeExportFailsWhenAPartHasNoExporter()
    {
        using ExportHarness harness = Seeded();
        harness.ExtraParts.RemoveAt(0);

        Result result = await harness.ExportAsync();

        Assert.Contains("settings", result.Error!.Message);
    }

    [Fact]
    public async Task AnAuditExportAloneWritesTheVesselsEntriesOnly()
    {
        using ExportHarness harness = Seeded();
        await harness.Audit.AppendAsync(
            new AuditEntry(
                ExportHarness.Start,
                "local:tester",
                "nasha",
                AuditActions.ExportRun,
                "archive",
                "a",
                []
            ),
            None
        );
        await harness.Audit.AppendAsync(
            new AuditEntry(
                ExportHarness.Start,
                "local:tester",
                "sim",
                AuditActions.ExportRun,
                "archive",
                "b",
                []
            ),
            None
        );

        Result result = await harness.ExportAsync("audit");

        ExportHarness.Succeeded(result);
        FakeArchive archive = Made(harness, harness.ArchivePath("archive"));
        Assert.Equal(1, archive.Manifest!.Parts.Audit!.Count);
        Assert.Null(archive.Manifest.Parts.Documents);
    }

    [Fact]
    public async Task AuditEntryNamesCountsAndNeverContent()
    {
        using ExportHarness harness = Seeded();

        await harness.ExportAllAsync();

        AuditEntry entry = Assert.Single(harness.Audit.Entries);
        Assert.Equal(AuditActions.ExportRun, entry.Action);
        Assert.Equal("nasha", entry.VesselId);
        Assert.Equal("archive.sqlite", entry.TargetId);
        Assert.StartsWith("local:", entry.Actor);
        Assert.Contains("logbook=2", entry.ChangedFields);
        Assert.Contains("files=2", entry.ChangedFields);
        Assert.Contains("settings=1", entry.ChangedFields);
        Assert.Contains("part=all", entry.ChangedFields);
        Assert.DoesNotContain(entry.ChangedFields, field =>
            field.Contains("task")
        );
    }
}
