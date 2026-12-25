/*
 * Module Name
 *
 *      ArchiveVerifyFacts.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 5
 *
 * Abstract
 *
 *      The verify verb: a changed byte, a missing or foreign manifest, an unknown version and a stray file are refused; a good archive prints its census.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Export;
using Xunit;

namespace NashaLib.Tests;

public sealed class ArchiveVerifyFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static async Task<(ExportHarness Harness, string Folder)> Archive()
    {
        ExportHarness harness = new();
        harness.Doc("logbook", "p1", "project");
        harness.Doc("logbook", "t1", "task");
        harness.Blobs.Add("media", "nasha/posts/aaaaaaaa/bbbb", [1, 2, 3]);
        return (harness, await harness.ExportAllAsync());
    }

    private static Task<Result> Verify(ExportHarness harness, string folder) =>
        harness.VerifyCommand().RunAsync(folder, None);

    [Fact]
    public async Task AGoodArchivePassesAndPrintsTheCensus()
    {
        (ExportHarness harness, string folder) = await Archive();
        using (harness)
        {
            Result result = await Verify(harness, folder);

            ExportHarness.Succeeded(result);
            string text = harness.Console.OutWriter.ToString();
            Assert.Contains("logbook: 2 documents (project 1, task 1)", text);
            Assert.Contains("files: 1 files, 3 bytes", text);
            Assert.Contains("0 problems.", text);
        }
    }

    [Fact]
    public async Task AChangedByteInADataFileIsRefused()
    {
        (ExportHarness harness, string folder) = await Archive();
        using (harness)
        {
            string path = Path.Combine(folder, "data/logbook.ndjson");
            File.WriteAllText(
                path,
                File.ReadAllText(path).Replace("task", "tusk")
            );

            Result result = await Verify(harness, folder);

            Assert.True(result.IsFailure);
            Assert.Contains(
                "documents: logbook: data/logbook.ndjson does not match",
                harness.Console.OutWriter.ToString()
            );
        }
    }

    [Fact]
    public async Task AChangedByteInAFileIsRefused()
    {
        (ExportHarness harness, string folder) = await Archive();
        using (harness)
        {
            File.WriteAllBytes(
                Path.Combine(folder, "files/media/nasha/posts/aaaaaaaa/bbbb"),
                [1, 2, 4]
            );

            Result result = await Verify(harness, folder);

            Assert.True(result.IsFailure);
            Assert.Contains(
                "does not match its SHA-256",
                harness.Console.OutWriter.ToString()
            );
        }
    }

    [Fact]
    public async Task AFileWithTheSameSizeButOtherContentAndAMissingFileAreRefused()
    {
        (ExportHarness harness, string folder) = await Archive();
        using (harness)
        {
            File.Delete(
                Path.Combine(folder, "files/media/nasha/posts/aaaaaaaa/bbbb")
            );

            Result result = await Verify(harness, folder);

            Assert.True(result.IsFailure);
            Assert.Contains("is missing", harness.Console.OutWriter.ToString());
        }
    }

    [Fact]
    public async Task AFileNotInTheIndexIsRefused()
    {
        (ExportHarness harness, string folder) = await Archive();
        using (harness)
        {
            File.WriteAllText(Path.Combine(folder, "files/media/stray"), "x");

            Result result = await Verify(harness, folder);

            Assert.True(result.IsFailure);
            Assert.Contains(
                "files/media/stray is not in files-index.json",
                harness.Console.OutWriter.ToString()
            );
        }
    }

    [Fact]
    public async Task AChangedIndexIsRefused()
    {
        (ExportHarness harness, string folder) = await Archive();
        using (harness)
        {
            File.AppendAllText(Path.Combine(folder, "files-index.json"), " ");

            Result result = await Verify(harness, folder);

            Assert.True(result.IsFailure);
        }
    }

    [Fact]
    public async Task AMissingManifestIsRefused()
    {
        (ExportHarness harness, string folder) = await Archive();
        using (harness)
        {
            File.Delete(Path.Combine(folder, "manifest.json"));

            Result result = await Verify(harness, folder);

            Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
            Assert.Contains("did not finish", result.Error!.Message);
        }
    }

    [Fact]
    public async Task AnUnknownVersionIsRefused()
    {
        (ExportHarness harness, string folder) = await Archive();
        using (harness)
        {
            string path = Path.Combine(folder, "manifest.json");
            File.WriteAllText(
                path,
                File.ReadAllText(path)
                    .Replace("\"version\": 1", "\"version\": 2")
            );

            Result result = await Verify(harness, folder);

            Assert.Contains("version 2", result.Error!.Message);
        }
    }

    [Fact]
    public async Task AForeignFormatIsRefused()
    {
        (ExportHarness harness, string folder) = await Archive();
        using (harness)
        {
            string path = Path.Combine(folder, "manifest.json");
            File.WriteAllText(
                path,
                File.ReadAllText(path).Replace("nasha-export", "other")
            );

            Result result = await Verify(harness, folder);

            Assert.Contains("not \"nasha-export\"", result.Error!.Message);
        }
    }

    [Fact]
    public async Task ACensusThatDiffersFromTheManifestIsRefused()
    {
        (ExportHarness harness, string folder) = await Archive();
        using (harness)
        {
            // Rewrites the file and the manifest's hash but not the census.
            string data = Path.Combine(folder, "data/logbook.ndjson");
            File.WriteAllText(
                data,
                File.ReadAllText(data).Replace("\"task\"", "\"note\"")
            );
            string manifestPath = Path.Combine(folder, "manifest.json");
            string hash = (await ArchiveFiles.HashFileAsync(data, None))!;
            ArchiveManifest manifest = (
                await ArchiveFiles.ReadManifestAsync(folder, None)
            ).Value;
            await ArchiveFiles.WriteManifestAsync(
                folder,
                manifest with
                {
                    Containers = new System.Collections.Generic.Dictionary<
                        string,
                        ManifestContainer
                    >(manifest.Containers)
                    {
                        ["logbook"] = manifest.Containers["logbook"] with
                        {
                            Sha256 = hash,
                        },
                    },
                },
                None
            );

            Result result = await Verify(harness, folder);

            Assert.True(result.IsFailure);
            Assert.Contains("census", harness.Console.OutWriter.ToString());
            Assert.True(File.Exists(manifestPath));
        }
    }

    [Fact]
    public async Task AFolderThatDoesNotExistIsNotFound()
    {
        using ExportHarness harness = new();

        Result result = await Verify(harness, harness.Out("nowhere"));

        Assert.Equal(ErrorKind.NotFound, result.Error!.Kind);
    }

    [Fact]
    public void TheManifestIsIndentedWithALineFeedAndATrailingNewline()
    {
        string text = ArchiveFiles.Serialize(
            new ManifestFile("settings.json", "ab")
        );

        Assert.Equal(
            "{\n  \"file\": \"settings.json\",\n  \"sha256\": \"ab\"\n}\n",
            text
        );
        Assert.DoesNotContain("\r", text);
        Assert.Equal(Encoding.UTF8.GetByteCount(text), text.Length);
    }
}
