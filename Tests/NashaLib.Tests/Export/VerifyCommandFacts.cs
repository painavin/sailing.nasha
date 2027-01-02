/*
 * Module Name
 *
 *      VerifyCommandFacts.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 6.1
 *
 * Abstract
 *
 *      The verify verb: census and counts printed, and a changed count, a
 *      missing manifest row, a damaged file and a file of another format
 *      refused, with no network.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Export;
using Xunit;

namespace NashaLib.Tests;

public sealed class VerifyCommandFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static async Task<(ExportHarness Harness, string Path)> Archive()
    {
        ExportHarness harness = new();
        harness.Doc("logbook", "p1", "project");
        harness.Doc("logbook", "t1", "task");
        harness.Blobs.Add("media", "nasha/posts/aaaaaaaa/bbbb", [1, 2, 3]);
        return (harness, await harness.ExportAllAsync());
    }

    private static Task<Result> Verify(ExportHarness harness, string path) =>
        harness
            .VerifyCommand()
            .RunAsync(new VerifyCommandOptions { File = path }, None);

    [Fact]
    public async Task AGoodArchivePassesAndPrintsTheCensus()
    {
        (ExportHarness harness, string path) = await Archive();
        using (harness)
        {
            Result result = await Verify(harness, path);

            ExportHarness.Succeeded(result);
            string text = harness.Console.OutWriter.ToString();
            Assert.Contains("logbook: 2 documents", text);
            Assert.Contains("project       1", text);
            Assert.Contains("task          1", text);
            Assert.Contains("files: 1 files, 3 bytes", text);
            Assert.Contains("0 problems.", text);
        }
    }

    [Fact]
    public async Task ARowAddedAfterTheExportIsRefused()
    {
        (ExportHarness harness, string path) = await Archive();
        using (harness)
        {
            harness
                .Files.Archives[System.IO.Path.GetFullPath(path)]
                .Documents.Add(
                    new ArchiveDocument("logbook", "nasha", "t2", "task", "{}")
                );

            Result result = await Verify(harness, path);

            Assert.True(result.IsFailure);
            Assert.Contains(
                "problem  documents in logbook: the manifest says 2, the file holds 3",
                harness.Console.OutWriter.ToString()
            );
        }
    }

    [Fact]
    public async Task AFileWithNoManifestRowIsRefused()
    {
        (ExportHarness harness, string path) = await Archive();
        using (harness)
        {
            harness.Files.Archives[System.IO.Path.GetFullPath(path)].Manifest =
                null;

            Result result = await Verify(harness, path);

            Assert.True(result.IsFailure);
            Assert.Contains(
                "unfinished export",
                harness.Console.OutWriter.ToString()
            );
        }
    }

    [Fact]
    public async Task ADamagedFileIsRefused()
    {
        (ExportHarness harness, string path) = await Archive();
        using (harness)
        {
            harness.Files.Archives[System.IO.Path.GetFullPath(path)].Integrity =
                "row 3 missing from index";

            Result result = await Verify(harness, path);

            Assert.True(result.IsFailure);
            Assert.Contains(
                "integrity check",
                harness.Console.OutWriter.ToString()
            );
        }
    }

    [Fact]
    public async Task AMissingFileOrAFileTheReaderRefusesFails()
    {
        using ExportHarness harness = new();
        string missing = harness.ArchivePath("nothing");
        string foreign = harness.ArchivePath("foreign");
        await System.IO.File.WriteAllTextAsync(foreign, "not an archive");

        Result absent = await Verify(harness, missing);
        Result refused = await Verify(harness, foreign);

        Assert.Equal(ErrorKind.NotFound, absent.Error!.Kind);
        Assert.True(refused.IsFailure);
    }
}
