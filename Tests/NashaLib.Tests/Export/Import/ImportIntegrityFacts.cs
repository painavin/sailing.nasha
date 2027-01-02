/*
 * Module Name
 *
 *      ImportIntegrityFacts.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 7
 *
 * Abstract
 *
 *      An archive that disagrees with itself is refused at plan time, before
 *      any write: a document row against its own body and the manifest, file
 *      bytes against their SHA-256, size and content type, and the smaller
 *      checks of the archive review.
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
using NashaLib.People;
using Xunit;

namespace NashaLib.Tests;

public sealed class ImportIntegrityFacts
{
    private const string Project =
        """{"id":"project:p1","type":"project","vesselId":"nasha","projectId":"p1","title":"Winch","stamp":{"createdBy":"u","updatedBy":"u","createdAt":1,"updatedAt":2}}""";

    private static ImportTestArchive Archive() =>
        ImportTestArchive.Create(
            new Dictionary<string, string[]> { ["logbook"] = [Project] }
        );

    private static async Task<(Result Result, ImportRig Rig)> RunAsync(
        ImportTestArchive archive
    )
    {
        ImportRig rig = new(true, "yes");
        Result result = await rig.RunAsync(
            archive,
            apply: true,
            environment: NashaEnvironment.Local
        );
        return (result, rig);
    }

    [Theory]
    [InlineData("vessel")]
    [InlineData("id")]
    [InlineData("type")]
    [InlineData("bodyVessel")]
    [InlineData("notAnObject")]
    public async Task ARowThatDisagreesWithItsBodyOrTheManifestWritesNothing(
        string broken
    )
    {
        using ImportTestArchive archive = Archive();
        ArchiveDocument row = archive.Archive.Documents[0];
        archive.Archive.Documents[0] = broken switch
        {
            "vessel" => row with { VesselId = "sim" },
            "id" => row with
            {
                Body = row.Body.Replace("project:p1", "project:other"),
            },
            "type" => row with
            {
                Body = row.Body.Replace(
                    "\"type\":\"project\"",
                    "\"type\":\"task\""
                ),
            },
            "bodyVessel" => row with
            {
                Body = row.Body.Replace(
                    "\"vesselId\":\"nasha\"",
                    "\"vesselId\":\"sim\""
                ),
            },
            _ => row with { Body = "[1,2]" },
        };

        (Result result, ImportRig rig) = await RunAsync(archive);

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
        Assert.Contains("nothing was written", result.Error!.Message);
        Assert.Null(
            await rig.Targets["logbook"]
                .FindAsync("nasha", "project:p1", CancellationToken.None)
        );
        Assert.Null(
            await rig.Targets["logbook"]
                .FindAsync("nasha", "project:other", CancellationToken.None)
        );
    }

    [Fact]
    public async Task AConsistentRowIsImported()
    {
        using ImportTestArchive archive = Archive();

        (Result result, ImportRig rig) = await RunAsync(archive);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.NotNull(
            await rig.Targets["logbook"]
                .FindAsync("nasha", "project:p1", CancellationToken.None)
        );
    }

    private static ImportTestArchive WithFile()
    {
        ImportTestArchive archive = ImportTestArchive.Create(
            new Dictionary<string, string[]> { ["logbook"] = [Project] },
            [new TestFile("media", "nasha/a", "photo")]
        );
        return archive;
    }

    private static void Change(
        ImportTestArchive archive,
        System.Func<ArchiveFileInfo, byte[], (ArchiveFileInfo, byte[])> edit
    )
    {
        (string, string) key = archive.Archive.Files.Keys.Single();
        (ArchiveFileInfo info, byte[] bytes) = archive.Archive.Files[key];
        archive.Archive.Files[key] = edit(info, bytes);
    }

    [Fact]
    public async Task ATamperedChunkIsNeverLeftLiveInTheTarget()
    {
        using ImportTestArchive archive = WithFile();
        Change(archive, (info, bytes) =>
            (info, System.Text.Encoding.UTF8.GetBytes("phOto"))
        );

        (Result result, ImportRig rig) = await RunAsync(archive);

        Assert.True(result.IsFailure);
        Assert.Contains("SHA-256", result.Error!.Message);
        Assert.Null(rig.Blobs.TextOf("media", "nasha/a"));
    }

    [Fact]
    public async Task AFileLongerThanItsRecordedSizeIsNeverLeftLive()
    {
        using ImportTestArchive archive = WithFile();
        Change(archive, (info, bytes) =>
            (info, System.Text.Encoding.UTF8.GetBytes("photo!"))
        );

        (Result result, ImportRig rig) = await RunAsync(archive);

        Assert.True(result.IsFailure);
        Assert.Null(rig.Blobs.TextOf("media", "nasha/a"));
    }

    [Theory]
    [InlineData("size")]
    [InlineData("type")]
    [InlineData("metadataKey")]
    [InlineData("metadataValue")]
    public async Task AFileWithAnOutOfRangeSizeTypeOrMetadataWritesNothing(
        string broken
    )
    {
        using ImportTestArchive archive = WithFile();
        Change(archive, (info, bytes) =>
            broken switch
            {
                "size" => (
                    info with
                    {
                        Size = ExportOptions.MaxImportFileBytes + 1,
                    },
                    bytes
                ),
                "type" => (
                    info with
                    {
                        ContentType = "text/x\r\nEvil: 1",
                    },
                    bytes
                ),
                "metadataKey" => (
                    info with
                    {
                        Metadata = new Dictionary<string, string>
                        {
                            ["a b"] = "x",
                        },
                    },
                    bytes
                ),
                _ => (
                    info with
                    {
                        Metadata = new Dictionary<string, string>
                        {
                            ["a"] = "x\ny",
                        },
                    },
                    bytes
                ),
            }
        );

        (Result result, ImportRig rig) = await RunAsync(archive);

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
        Assert.Contains("nothing was written", result.Error!.Message);
        Assert.Equal(0, rig.Blobs.Count);
        Assert.Equal(0, rig.Targets["logbook"].Count);
    }

    [Fact]
    public async Task AGoodFileIsUploaded()
    {
        using ImportTestArchive archive = WithFile();

        (Result result, ImportRig rig) = await RunAsync(archive);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal("photo", rig.Blobs.TextOf("media", "nasha/a"));
    }

    [Fact]
    public async Task TheAuditOfTheSimulatorVesselIsRefused()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(
            new Dictionary<string, string[]>(),
            vessel: "sim",
            audit:
            [
                new AuditRecord(
                    "e1",
                    new AuditEntry(
                        ImportTestArchive.Start,
                        "a",
                        "sim",
                        "project.update",
                        "project",
                        "p1",
                        ["title"]
                    )
                ),
            ]
        );
        ImportRig rig = new(true, "yes");

        Result result = await rig.RunAsync(archive, apply: true);

        Assert.Contains("simulator", result.Error?.Message ?? rig.Output);
        Assert.DoesNotContain(rig.Audit.Entries, entry => entry.Actor == "a");
    }

    [Fact]
    public async Task APersonRowWithoutAnObjectIdUsesTheIdWithoutItsPrefix()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(
            new Dictionary<string, string[]>
            {
                ["logbook"] =
                [
                    """{"id":"person:old-9","type":"person","vesselId":"nasha","displayName":"Ben"}""",
                ],
            }
        );
        await using IArchiveReader reader = (
            await InMemoryArchiveFiles.Shared.OpenAsync(
                archive.Path,
                CancellationToken.None
            )
        ).Value;

        IReadOnlyList<PersonMapEntry> people = await ArchivePeople.ReadAsync(
            reader,
            archive.Manifest,
            CancellationToken.None
        );

        Assert.Equal("old-9", people.Single().OldId);
    }

    [Fact]
    public async Task APeopleMapIsNeverWrittenOverAFileOrALink()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(
            new Dictionary<string, string[]>
            {
                ["logbook"] =
                [
                    """{"id":"person:old-1","type":"person","vesselId":"nasha","objectId":"old-1","displayName":"Anna","email":"anna@example.org"}""",
                ],
            }
        );
        ImportRig rig = new();
        PeopleMapCommand command = new(
            InMemoryArchiveFiles.Shared,
            new ArchiveVerifier(),
            new NoPeople(),
            rig.Console
        );
        string dir = Path.Combine(
            Path.GetTempPath(),
            $"nasha-map-{System.Guid.NewGuid():N}"
        );
        Directory.CreateDirectory(dir);
        try
        {
            string fresh = Path.Combine(dir, "map.json");
            Result first = await command.RunAsync(
                archive.Path,
                fresh,
                CancellationToken.None
            );
            Result second = await command.RunAsync(
                archive.Path,
                fresh,
                CancellationToken.None
            );
            string other = Path.Combine(dir, "other.json");
            File.WriteAllText(other, "keep");
            string link = Path.Combine(dir, "link.json");
            File.CreateSymbolicLink(link, other);
            Result viaLink = await command.RunAsync(
                archive.Path,
                link,
                CancellationToken.None
            );

            Assert.True(first.IsSuccess, first.Error?.Message);
            if (!System.OperatingSystem.IsWindows())
            {
                Assert.Equal(
                    UnixFileMode.UserRead | UnixFileMode.UserWrite,
                    File.GetUnixFileMode(fresh)
                );
            }

            Assert.True(second.IsFailure);
            Assert.True(viaLink.IsFailure);
            Assert.Equal("keep", File.ReadAllText(other));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task AMalformedPersonBodyIsRefusedNotThrown()
    {
        using ImportTestArchive archive = Archive();
        archive.Archive.Documents.Add(
            new ArchiveDocument(
                "logbook",
                "nasha",
                "person:bad",
                "person",
                "{not json"
            )
        );

        (Result result, ImportRig rig) = await RunAsync(archive);

        Assert.True(result.IsFailure);
        Assert.Equal(0, rig.Targets["logbook"].Count);
    }

    private sealed class NoPeople : IPeopleDirectory
    {
        public Task<IReadOnlyList<PortalPerson>> ListAsync(
            CancellationToken cancellationToken
        ) => Task.FromResult<IReadOnlyList<PortalPerson>>([]);
    }
}
