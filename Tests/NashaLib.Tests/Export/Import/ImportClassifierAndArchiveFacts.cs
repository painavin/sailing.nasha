/*
 * Module Name
 *
 *      ImportClassifierAndArchiveFacts.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md sections 4 and 5
 *
 * Abstract
 *
 *      The classifier and the archive reader: new, same and different; a changed byte, a missing manifest and an unknown version are refused.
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

public sealed class ImportClassifierAndArchiveFacts
{
    private const string Project =
        """{"id":"project:p1","type":"project","vesselId":"nasha","title":"Winch"}""";

    private static Dictionary<string, string[]> OneProject() =>
        new() { ["logbook"] = [Project] };

    [Fact]
    public void A_document_not_in_the_target_is_new()
    {
        Assert.Equal(ImportClass.New, ImportClassifier.Classify(Project, null));
    }

    [Fact]
    public void Key_order_and_system_properties_do_not_make_a_document_different()
    {
        string stored =
            """{"title":"Winch","_etag":"\"x\"","_ts":5,"vesselId":"nasha","type":"project","id":"project:p1"}""";

        Assert.Equal(
            ImportClass.Same,
            ImportClassifier.Classify(Project, stored)
        );
    }

    [Fact]
    public void One_changed_value_makes_a_document_different()
    {
        string stored =
            """{"id":"project:p1","type":"project","vesselId":"nasha","title":"Winches"}""";

        Assert.Equal(
            ImportClass.Different,
            ImportClassifier.Classify(Project, stored)
        );
    }

    [Fact]
    public void A_file_is_the_same_only_with_equal_size_and_hash()
    {
        FilesIndexEntry entry = new(
            "media",
            "nasha/a",
            3,
            "abc",
            null,
            new Dictionary<string, string>()
        );

        Assert.Equal(
            ImportClass.New,
            ImportClassifier.Classify(entry, null, null)
        );
        Assert.Equal(
            ImportClass.Same,
            ImportClassifier.Classify(entry, 3, "ABC")
        );
        Assert.Equal(
            ImportClass.Different,
            ImportClassifier.Classify(entry, 4, "abc")
        );
        Assert.Equal(
            ImportClass.Different,
            ImportClassifier.Classify(entry, 3, "abd")
        );
    }

    [Fact]
    public async Task A_whole_archive_has_no_problems()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(
            OneProject(),
            [new TestFile("media", "nasha/a", "photo")]
        );

        IReadOnlyList<string> problems = await ImportArchive.CheckAsync(
            archive.Folder,
            archive.Manifest,
            CancellationToken.None
        );

        Assert.Empty(problems);
    }

    [Fact]
    public async Task A_changed_byte_in_a_data_file_is_a_problem()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(
            OneProject()
        );
        string path = Path.Combine(archive.Folder, "data", "logbook.ndjson");
        File.WriteAllText(
            path,
            File.ReadAllText(path).Replace("Winch", "Winci")
        );

        IReadOnlyList<string> problems = await ImportArchive.CheckAsync(
            archive.Folder,
            archive.Manifest,
            CancellationToken.None
        );

        Assert.Equal(
            ["data/logbook.ndjson does not match its SHA-256 in the manifest"],
            problems
        );
    }

    [Fact]
    public async Task A_changed_byte_in_a_file_is_a_problem()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(
            OneProject(),
            [new TestFile("media", "nasha/a", "photo")]
        );
        File.WriteAllText(
            Path.Combine(archive.Folder, "files", "media", "nasha", "a"),
            "phot0"
        );

        IReadOnlyList<string> problems = await ImportArchive.CheckAsync(
            archive.Folder,
            archive.Manifest,
            CancellationToken.None
        );

        Assert.Equal(
            ["files/media/nasha/a does not match its SHA-256 in the manifest"],
            problems
        );
    }

    [Fact]
    public async Task A_missing_file_and_a_wrong_count_are_problems()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(
            OneProject(),
            [new TestFile("media", "nasha/a", "photo")]
        );
        File.Delete(
            Path.Combine(archive.Folder, "files", "media", "nasha", "a")
        );
        ArchiveManifest wrongCount = archive.Manifest with
        {
            Containers = new Dictionary<string, ManifestContainer>
            {
                ["logbook"] = archive.Manifest.Containers["logbook"] with
                {
                    Count = 2,
                },
            },
        };

        IReadOnlyList<string> problems = await ImportArchive.CheckAsync(
            archive.Folder,
            wrongCount,
            CancellationToken.None
        );

        Assert.Equal(
            [
                "data/logbook.ndjson has 1 documents, the manifest says 2",
                "files/media/nasha/a is missing",
            ],
            problems
        );
    }

    [Fact]
    public async Task A_folder_with_no_manifest_is_refused()
    {
        string folder = Path.Combine(
            Path.GetTempPath(),
            $"nasha-empty-{System.Guid.NewGuid():N}"
        );
        Directory.CreateDirectory(folder);
        try
        {
            Result<ArchiveManifest> result =
                await ArchiveFiles.ReadManifestAsync(
                    folder,
                    CancellationToken.None
                );

            Assert.True(result.IsFailure);
            Assert.Contains("did not finish", result.Error.Message);
        }
        finally
        {
            Directory.Delete(folder);
        }
    }

    [Theory]
    [InlineData("\"version\": 1", "\"version\": 2", "version 2")]
    [InlineData("nasha-export", "something-else", "something-else")]
    public async Task An_unknown_version_or_format_is_refused(
        string from,
        string to,
        string expected
    )
    {
        using ImportTestArchive archive = ImportTestArchive.Create(
            OneProject()
        );
        string path = Path.Combine(archive.Folder, "manifest.json");
        File.WriteAllText(path, File.ReadAllText(path).Replace(from, to));

        Result<ArchiveManifest> result = await ArchiveFiles.ReadManifestAsync(
            archive.Folder,
            CancellationToken.None
        );

        Assert.True(result.IsFailure);
        Assert.Contains(expected, result.Error.Message);
    }

    [Fact]
    public async Task The_manifest_the_contract_writes_reads_back_whole()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(
            OneProject(),
            settingsText: "{}"
        );

        Result<ArchiveManifest> result = await ArchiveFiles.ReadManifestAsync(
            archive.Folder,
            CancellationToken.None
        );

        Assert.True(result.IsSuccess);
        Assert.Equal("nasha", result.Value.VesselId);
        Assert.Equal(1, result.Value.Containers["logbook"].Count);
        Assert.Equal(1, result.Value.Containers["logbook"].Types["project"]);
        Assert.NotNull(result.Value.Settings);
        Assert.Equal(archive.Manifest.FinishedAt, result.Value.FinishedAt);
    }

    [Fact]
    public async Task A_files_index_naming_a_path_outside_the_folder_is_refused()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(
            OneProject()
        );
        File.WriteAllText(
            Path.Combine(archive.Folder, "files-index.json"),
            """[{"container":"media","name":"../x","size":1,"sha256":"a","contentType":null,"metadata":{}}]"""
        );

        Result<IReadOnlyList<FilesIndexEntry>> result =
            await ImportArchive.ReadFilesIndexAsync(
                archive.Folder,
                archive.Manifest,
                CancellationToken.None
            );

        Assert.True(result.IsFailure);
        Assert.Contains("unsafe path", result.Error.Message);
    }

    [Fact]
    public async Task Documents_are_read_back_with_their_id_and_type()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(
            OneProject()
        );

        List<ExportDocument> read = [];
        await foreach (
            ExportDocument document in ImportArchive.ReadDocumentsAsync(
                archive.Folder,
                archive.Manifest.Containers["logbook"],
                CancellationToken.None
            )
        )
        {
            read.Add(document);
        }

        Assert.Equal("project:p1", Assert.Single(read).Id);
        Assert.Equal("project", read.Single().Type);
    }
}
