/*
 * Module Name
 *
 *      BlobNameFacts.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 12
 *
 * Abstract
 *
 *      A blob name with an empty, . or .. segment is refused on export and
 *      on import; two dots inside a segment are fine.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Collections.Generic;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Export;
using Xunit;

namespace NashaLib.Tests;

public sealed class BlobNameFacts
{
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
        Assert.Equal(safe, ArchiveBlobNames.Unsafe(name) is null);
    }

    [Fact]
    public async Task ABlobNamedWithTwoDotsInsideASegmentImportsWhole()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(
            new Dictionary<string, string[]>
            {
                ["logbook"] =
                [
                    """{"id":"project:p1","type":"project","vesselId":"nasha"}""",
                ],
            },
            [new TestFile("media", "nasha/a..b.jpg", "photo")]
        );
        ImportRig rig = new();

        Result result = await rig.RunAsync(archive, apply: true);

        Assert.True(result.IsSuccess, rig.Output);
        Assert.Equal("photo", rig.Blobs.TextOf("media", "nasha/a..b.jpg"));
    }

    [Fact]
    public async Task AnArchiveNamingAnUnsafeFileIsRefusedByTheImport()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(
            new Dictionary<string, string[]>
            {
                ["logbook"] =
                [
                    """{"id":"project:p1","type":"project","vesselId":"nasha"}""",
                ],
            },
            [new TestFile("media", "nasha/../x", "photo")]
        );
        ImportRig rig = new();

        Result result = await rig.RunAsync(archive, apply: true);

        Assert.True(result.IsFailure);
        Assert.Contains("unsafe file", result.Error!.Message);
        Assert.Equal(0, rig.Blobs.Count);
    }

    [Fact]
    public async Task TheExportRefusesABlobWithAnUnsafeName()
    {
        using ExportHarness harness = new();
        harness.Blobs.Add("media", "nasha/../x", [1]);

        Result result = await harness.ExportAsync();

        Assert.True(result.IsFailure);
        Assert.Contains(
            "cannot be written to an archive",
            result.Error!.Message
        );
    }
}
