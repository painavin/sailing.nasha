/*
 * Module Name
 *
 *      ExportArchiveFacts.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 12
 *
 * Abstract
 *
 *      The export verb: the archive's layout, its census, byte-identical re-exports, owner-only modes, the unfinished folder and the audit entry.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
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
            new System.Collections.Generic.Dictionary<string, string>
            {
                ["kind"] = "photo",
            }
        );
        harness.Blobs.Add("raw", "raw/kml/2026/12/abc.kml.gz", [9]);
        return harness;
    }

    [Fact]
    public async Task WritesEveryPartAndTheManifestLast()
    {
        using ExportHarness harness = Seeded();

        string folder = await harness.ExportAllAsync();

        Assert.True(File.Exists(Path.Combine(folder, "manifest.json")));
        Assert.True(File.Exists(Path.Combine(folder, "README.txt")));
        Assert.True(File.Exists(Path.Combine(folder, "settings.json")));
        Assert.True(File.Exists(Path.Combine(folder, "people/people.json")));
        Assert.True(File.Exists(Path.Combine(folder, "data/telemetry.ndjson")));
        Assert.True(
            File.Exists(
                Path.Combine(folder, "files/media/nasha/posts/aaaaaaaa/bbbb")
            )
        );
        Assert.False(Directory.Exists(folder + "-unfinished"));
        Assert.Contains(
            "SENSITIVE",
            File.ReadAllText(Path.Combine(folder, "README.txt"))
        );
    }

    [Fact]
    public async Task DocumentsAreSortedByIdAndLeaveOutSettingsDocuments()
    {
        using ExportHarness harness = Seeded();

        string folder = await harness.ExportAllAsync();

        string[] lines = File.ReadAllLines(
            Path.Combine(folder, "data/logbook.ndjson")
        );
        Assert.Equal(
            [
                "{\"id\":\"project-a\",\"type\":\"project\",\"vesselId\":\"nasha\"}",
                "{\"id\":\"task-b\",\"type\":\"task\",\"vesselId\":\"nasha\"}",
            ],
            lines
        );
    }

    [Fact]
    public async Task ManifestHoldsCountsHashesAndTheCensusByType()
    {
        using ExportHarness harness = Seeded();
        harness.Doc("logbook", "task-c", "task");

        string folder = await harness.ExportAllAsync();

        ArchiveManifest manifest = (
            await ArchiveFiles.ReadManifestAsync(folder, None)
        ).Value;
        ManifestContainer logbook = manifest.Containers["logbook"];
        Assert.Equal(3, logbook.Count);
        Assert.Equal(2, logbook.Types["task"]);
        Assert.Equal(1, logbook.Types["project"]);
        Assert.False(logbook.Types.ContainsKey("setting"));
        Assert.Equal(
            Convert.ToHexStringLower(
                SHA256.HashData(
                    File.ReadAllBytes(
                        Path.Combine(folder, "data/logbook.ndjson")
                    )
                )
            ),
            logbook.Sha256
        );
        Assert.Equal(4, manifest.Containers.Count);
        Assert.Equal(2, manifest.Files.Count);
        Assert.Equal(4, manifest.Files.Bytes);
        Assert.Equal("nasha", manifest.VesselId);
        Assert.Equal("local", manifest.ExportedFrom);
        Assert.Equal(ExportHarness.Start, manifest.StartedAt);
        Assert.Empty(manifest.ChangedDuringExport);
    }

    [Fact]
    public async Task FilesIndexRecordsContentTypeAndMetadata()
    {
        using ExportHarness harness = Seeded();

        string folder = await harness.ExportAllAsync();

        FilesIndexEntry[] index = JsonSerializer.Deserialize<FilesIndexEntry[]>(
            File.ReadAllText(Path.Combine(folder, "files-index.json")),
            ArchiveJson.Options
        )!;
        Assert.Equal(["media", "raw"], index.Select(entry => entry.Container));
        Assert.Equal("image/jpeg", index[0].ContentType);
        Assert.Equal("photo", index[0].Metadata["kind"]);
        Assert.Null(index[1].ContentType);
        Assert.Equal(
            Convert.ToHexStringLower(SHA256.HashData(new byte[] { 9 })),
            index[1].Sha256
        );
    }

    [Fact]
    public async Task TwoExportsOfUnchangedDataAreByteIdentical()
    {
        using ExportHarness harness = Seeded();

        string first = await harness.ExportAllAsync("one");
        string second = await harness.ExportAllAsync("two");

        foreach (
            string path in Directory.EnumerateFiles(
                first,
                "*",
                SearchOption.AllDirectories
            )
        )
        {
            string other = Path.Combine(
                second,
                Path.GetRelativePath(first, path)
            );
            Assert.Equal(File.ReadAllBytes(path), File.ReadAllBytes(other));
        }
    }

    [Fact]
    public async Task TheOrderTheStoreAnswersInDoesNotChangeTheFile()
    {
        using ExportHarness forward = new();
        forward.Doc("logbook", "a", "task");
        forward.Doc("logbook", "b", "task");
        using ExportHarness backward = new();
        backward.Doc("logbook", "b", "task");
        backward.Doc("logbook", "a", "task");

        string one = await forward.ExportAllAsync();
        string two = await backward.ExportAllAsync();

        Assert.Equal(
            File.ReadAllBytes(Path.Combine(one, "data/logbook.ndjson")),
            File.ReadAllBytes(Path.Combine(two, "data/logbook.ndjson"))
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

        string folder = await harness.ExportAllAsync();

        Assert.Equal(
            "{\"cost\":12.50,\"id\":\"t1\",\"title\":\"Mend \\u0022it\\u0022\",\"type\":\"task\",\"vesselId\":\"nasha\"}",
            File.ReadAllText(Path.Combine(folder, "data/logbook.ndjson")).Trim()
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

        string folder = await harness.ExportAllAsync();

        Assert.Empty(
            File.ReadAllText(Path.Combine(folder, "data/logbook.ndjson"))
        );
    }

    [Fact]
    public async Task FoldersAreOwnerOnly()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using ExportHarness harness = Seeded();

        string folder = await harness.ExportAllAsync();

        Assert.Equal(ArchiveFiles.FolderMode, File.GetUnixFileMode(folder));
        foreach (
            string path in Directory.EnumerateFileSystemEntries(
                folder,
                "*",
                SearchOption.AllDirectories
            )
        )
        {
            Assert.Equal(
                Directory.Exists(path)
                    ? ArchiveFiles.FolderMode
                    : ArchiveFiles.OwnerFileMode,
                File.GetUnixFileMode(path)
            );
        }
    }

    [Fact]
    public async Task AFailedPartLeavesAnUnfinishedFolderWithNoManifest()
    {
        using ExportHarness harness = Seeded();
        harness.ExtraParts[0] = new FailingPart(ArchivePartNames.Settings);

        Result result = await harness.ExportAsync();

        Assert.True(result.IsFailure);
        Assert.False(Directory.Exists(harness.Out("archive")));
        Assert.True(Directory.Exists(harness.Out("archive-unfinished")));
        Assert.False(
            File.Exists(harness.Out("archive-unfinished/manifest.json"))
        );
        Assert.Contains("unfinished", harness.Console.OutWriter.ToString());
        Assert.Empty(harness.Audit.Entries);
        Result verified = await harness
            .VerifyCommand()
            .RunAsync(harness.Out("archive-unfinished"), None);
        Assert.True(verified.IsFailure);
    }

    [Fact]
    public async Task AFolderThatIsNotEmptyIsNeverWrittenInto()
    {
        using ExportHarness harness = Seeded();
        Directory.CreateDirectory(harness.Out("archive"));
        File.WriteAllText(harness.Out("archive/keep.txt"), "x");

        Result result = await harness.ExportAsync();

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Equal("x", File.ReadAllText(harness.Out("archive/keep.txt")));
    }

    [Fact]
    public async Task AnEmptyFolderIsUsed()
    {
        using ExportHarness harness = Seeded();
        Directory.CreateDirectory(harness.Out("archive"));

        ExportHarness.Succeeded(await harness.ExportAsync());

        Assert.True(File.Exists(harness.Out("archive/manifest.json")));
    }

    [Fact]
    public async Task TemplateIsForSettingsOnly()
    {
        using ExportHarness harness = Seeded();

        Result result = await harness
            .ExportCommand()
            .RunAsync(null, harness.Out("archive"), true, None);

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.False(Directory.Exists(harness.Out("archive-unfinished")));
    }

    [Fact]
    public async Task ASettingsExportWritesOnlyThatFileAndNoManifest()
    {
        using ExportHarness harness = Seeded();

        Result result = await harness
            .ExportCommand()
            .RunAsync("settings", harness.Out("sub/settings.json"), true, None);

        ExportHarness.Succeeded(result);
        Assert.True(File.Exists(harness.Out("sub/settings.json")));
        Assert.Single(Directory.GetFileSystemEntries(harness.Out("sub")));
    }

    [Fact]
    public async Task AWholeExportFailsWhenAPartHasNoExporter()
    {
        using ExportHarness harness = Seeded();
        harness.ExtraParts.RemoveAt(1);

        Result result = await harness.ExportAsync();

        Assert.Contains("people", result.Error!.Message);
        Assert.True(Directory.Exists(harness.Out("archive-unfinished")));
    }

    [Fact]
    public async Task AuditEntryNamesCountsAndNeverContent()
    {
        using ExportHarness harness = Seeded();

        await harness.ExportAllAsync();

        AuditEntry entry = Assert.Single(harness.Audit.Entries);
        Assert.Equal(AuditActions.ExportRun, entry.Action);
        Assert.Equal("nasha", entry.VesselId);
        Assert.Equal("archive", entry.TargetId);
        Assert.StartsWith("local:", entry.Actor);
        Assert.Contains("logbook=2", entry.ChangedFields);
        Assert.Contains("files=2", entry.ChangedFields);
        Assert.Contains("part=all", entry.ChangedFields);
        Assert.DoesNotContain(entry.ChangedFields, field =>
            field.Contains("task")
        );
    }
}
