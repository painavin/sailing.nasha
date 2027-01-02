/*
 * Module Name
 *
 *      ArchiveTestSupport.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 12
 *
 * Abstract
 *
 *      A temporary folder, a manifest and a finished small archive for the
 *      archive file facts.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Export;

namespace NashaLib.Tests;

internal sealed class ArchiveTempFolder : IDisposable
{
    public ArchiveTempFolder()
    {
        Folder = Path.Combine(
            Path.GetTempPath(),
            $"nasha-archive-{Guid.NewGuid():N}"
        );
    }

    public string Folder { get; }

    public string File(string name) => Path.Combine(Folder, name);

    public void Dispose()
    {
        if (Directory.Exists(Folder))
        {
            Directory.Delete(Folder, recursive: true);
        }
    }
}

internal static class ArchiveTestData
{
    public static readonly DateTimeOffset Start = new(
        2027,
        1,
        5,
        10,
        15,
        0,
        TimeSpan.Zero
    );

    public static ArchiveDocument Document(
        string container,
        string id,
        string type
    ) =>
        new(
            container,
            "nasha",
            id,
            type,
            $"{{\"id\":\"{id}\",\"type\":\"{type}\"}}"
        );

    public static AuditRecord Audit(string entryId) =>
        new(
            entryId,
            new AuditEntry(
                Start,
                "actor-1",
                "nasha",
                "project.update",
                "project",
                "p92",
                ["title", "status"]
            )
            {
                ParentId = "p1",
            }
        );

    // The counts that Small() writes.
    public static ArchiveFileManifest Manifest(
        int projects = 2,
        int tasks = 1,
        int files = 1,
        long fileBytes = 5,
        int settings = 1,
        int audit = 2
    ) =>
        new()
        {
            Format = ArchiveFileFormat.Format,
            Version = ArchiveFileFormat.Version,
            VesselId = "nasha",
            ExportedFrom = "local",
            ArchiveId = "0b5e6c2e-5d0f-4a3e-9a51-6f2d1d4c7a10",
            StartedAt = Start,
            FinishedAt = Start.AddMinutes(1),
            Parts = new ArchiveManifestParts
            {
                Documents = new ArchiveDocumentsCount(
                    new Dictionary<string, ArchiveContainerCount>
                    {
                        ["logbook"] = new(
                            projects + tasks,
                            new Dictionary<string, int>
                            {
                                ["project"] = projects,
                                ["task"] = tasks,
                            }
                        ),
                    },
                    new Dictionary<string, int> { ["setting"] = 1 }
                ),
                Files = new ArchiveFilesCount(files, fileBytes),
                Settings = new ArchiveSettingsCount(settings),
                Audit = new ArchiveAuditCount(audit, Start, Start),
            },
        };

    // Two projects, a task, one 5-byte file, a setting, two audit entries.
    public static async Task<string> SmallAsync(
        string path,
        ArchiveFileManifest? manifest = null
    )
    {
        CancellationToken none = CancellationToken.None;
        Result<IArchiveWriter> created =
            await new ArchiveFileStore().CreateAsync(path, none);
        await using IArchiveWriter writer = created.Value;
        await writer.AddDocumentsAsync(
            [
                Document("logbook", "p1", "project"),
                Document("logbook", "p2", "project"),
                Document("logbook", "t1", "task"),
            ],
            none
        );
        await writer.AddFileAsync(
            "media",
            "nasha/a",
            "image/jpeg",
            new Dictionary<string, string> { ["capture"] = "2026-11-02" },
            new MemoryStream(Encoding.ASCII.GetBytes("hello")),
            none
        );
        await writer.AddSettingsAsync(
            [new("Nasha:A", "{\"value\":\"1\"}")],
            none
        );
        await writer.AddAuditEntriesAsync([Audit("e1"), Audit("e2")], none);
        Result<string> sealedPath = await writer.SealAsync(
            manifest ?? Manifest(),
            none
        );
        return sealedPath.Value;
    }
}
