/*
 * Module Name
 *
 *      ImportArchiveCheckFacts.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 4.2
 *
 * Abstract
 *
 *      The check an import (and verify) runs before anything is read: a
 *      manifest row, this format and version, counts that match, a clean
 *      integrity check.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Export;
using Xunit;

namespace NashaLib.Tests;

public sealed class ImportArchiveCheckFacts
{
    private const string Project =
        """{"id":"project:p1","type":"project","vesselId":"nasha","title":"Winch"}""";

    private static Dictionary<string, string[]> OneProject() =>
        new() { ["logbook"] = [Project] };

    private static async Task<ArchiveVerification> CheckAsync(
        ImportTestArchive archive
    )
    {
        Result<IArchiveReader> opened =
            await InMemoryArchiveFiles.Shared.OpenAsync(
                archive.Path,
                CancellationToken.None
            );
        await using IArchiveReader reader = opened.Value;
        return await new ArchiveVerifier().VerifyAsync(
            reader,
            CancellationToken.None
        );
    }

    [Fact]
    public async Task A_whole_archive_has_no_problems()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(
            OneProject(),
            [new TestFile("media", "nasha/a", "photo")]
        );

        ArchiveVerification found = await CheckAsync(archive);

        Assert.Empty(found.Problems);
        Assert.Equal("nasha", found.Manifest!.VesselId);
        Assert.Equal(
            1,
            found.Manifest.Parts.Documents!.Containers["logbook"].Types[
                "project"
            ]
        );
    }

    [Fact]
    public async Task A_row_added_after_the_manifest_is_a_wrong_count()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(
            OneProject()
        );
        archive.Archive.Documents.Add(
            new ArchiveDocument(
                "logbook",
                "nasha",
                "project:p2",
                "project",
                """{"id":"project:p2","type":"project"}"""
            )
        );

        ArchiveVerification found = await CheckAsync(archive);

        Assert.Contains(
            "documents in logbook: the manifest says 1, the file holds 2",
            found.Problems
        );
    }

    [Fact]
    public async Task A_changed_census_by_type_is_a_problem()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(
            OneProject()
        );
        archive.Archive.Documents[0] = archive.Archive.Documents[0] with
        {
            Type = "task",
        };

        ArchiveVerification found = await CheckAsync(archive);

        Assert.Contains(
            "logbook project documents: the manifest says 1, the file holds 0",
            found.Problems
        );
    }

    [Fact]
    public async Task A_missing_file_and_a_container_the_manifest_lacks_are_problems()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(
            OneProject(),
            [new TestFile("media", "nasha/a", "photo")]
        );
        archive.Archive.Files.Clear();
        archive.Archive.Documents.Add(
            new ArchiveDocument("content", "nasha", "post:1", "post", "{}")
        );

        ArchiveVerification found = await CheckAsync(archive);

        Assert.Contains(
            "documents in content: the manifest says 0, the file holds 1",
            found.Problems
        );
        Assert.Contains(
            "files: the manifest says 1, the file holds 0",
            found.Problems
        );
    }

    [Fact]
    public async Task A_file_with_no_manifest_row_is_an_unfinished_export()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(
            OneProject()
        );
        archive.Archive.Manifest = null;

        ArchiveVerification found = await CheckAsync(archive);

        Assert.Null(found.Manifest);
        Assert.Contains("unfinished export", found.Problems.Single());
    }

    [Theory]
    [InlineData(2, "nasha-archive", "version 2")]
    [InlineData(1, "something-else", "something-else")]
    public async Task An_unknown_version_or_format_is_refused(
        int version,
        string format,
        string expected
    )
    {
        using ImportTestArchive archive = ImportTestArchive.Create(
            OneProject()
        );
        archive.Archive.Manifest = archive.Manifest with
        {
            Version = version,
            Format = format,
        };

        ArchiveVerification found = await CheckAsync(archive);

        Assert.Contains(expected, found.Problems.Single());
    }

    [Fact]
    public async Task A_damaged_file_is_refused()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(
            OneProject()
        );
        archive.Archive.Integrity = "database disk image is malformed";

        ArchiveVerification found = await CheckAsync(archive);

        Assert.Contains("integrity check", found.Problems.Single());
    }

    [Fact]
    public async Task The_runner_refuses_a_damaged_archive_and_writes_nothing()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(
            OneProject()
        );
        archive.Archive.Integrity = "oops";
        ImportRig rig = new();

        Result result = await rig.RunAsync(archive, apply: true);

        Assert.True(result.IsFailure);
        Assert.Contains("integrity check", rig.Output);
        Assert.Equal(0, rig.Targets["logbook"].Count);
    }

    [Fact]
    public async Task The_runner_refuses_an_unfinished_file_by_its_name()
    {
        ImportRig rig = new();

        Result result = await rig.Runner.RunAsync(
            new ImportRequest(
                "/tmp/x.sqlite-unfinished",
                NashaEnvironment.Local
            )
            {
                Actor = "local:tester",
            },
            CancellationToken.None
        );

        Assert.True(result.IsFailure);
    }
}
