/*
 * Module Name
 *
 *      InMemoryArchiveFiles.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 4
 *
 * Abstract
 *
 *      A small in-memory IArchiveFiles for the tests of the parts, the
 *      runner and the commands (the real file is tested by its own facts).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NashaLib.Common;
using NashaLib.Export;

namespace NashaLib.Tests;

internal sealed class FakeArchive
{
    public List<ArchiveDocument> Documents { get; } = [];

    public Dictionary<
        (string, string),
        (ArchiveFileInfo Info, byte[] Bytes)
    > Files { get; } = [];

    public List<ArchiveSettingRow> Settings { get; } = [];

    public List<AuditRecord> Audit { get; } = [];

    public ArchiveFileManifest? Manifest { get; set; }

    // What IntegrityCheckAsync answers.
    public string Integrity { get; set; } = "ok";
}

internal sealed class InMemoryArchiveFiles : IArchiveFiles
{
    // For archives made by ImportTestArchive, which are found by path.
    public static readonly InMemoryArchiveFiles Shared = new();

    public ConcurrentDictionary<string, FakeArchive> Archives { get; } = [];

    public FakeArchive? Unfinished { get; private set; }

    public Task<Result<IArchiveWriter>> CreateAsync(
        string path,
        CancellationToken cancellationToken
    )
    {
        string full = Path.GetFullPath(path);
        string work = full + ArchiveFileFormat.UnfinishedSuffix;
        if (File.Exists(full) || File.Exists(work))
        {
            return Task.FromResult<Result<IArchiveWriter>>(
                Error.Validation(
                    $"{full} already exists or is left unfinished."
                )
            );
        }

        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(work, "unfinished");
        FakeArchive archive = new();
        Unfinished = archive;
        return Task.FromResult<Result<IArchiveWriter>>(
            new FakeWriter(this, full, work, archive)
        );
    }

    public Task<Result<IArchiveReader>> OpenAsync(
        string path,
        CancellationToken cancellationToken
    )
    {
        string full = Path.GetFullPath(path);
        if (!Archives.TryGetValue(full, out FakeArchive? archive))
        {
            return Task.FromResult<Result<IArchiveReader>>(
                Error.Validation($"{full} is not an archive file.")
            );
        }

        return Task.FromResult<Result<IArchiveReader>>(
            new FakeReader(full, archive)
        );
    }

    // A finished archive of the given rows, with a placeholder file.
    public async Task<string> MakeAsync(
        string path,
        Func<IArchiveWriter, ArchiveManifestBuilder, Task> fill,
        string vessel = "nasha",
        string exportedFrom = "prod"
    )
    {
        Result<IArchiveWriter> created = await CreateAsync(
            path,
            CancellationToken.None
        );
        await using IArchiveWriter writer = created.Value;
        ArchiveManifestBuilder builder = new(
            vessel,
            exportedFrom,
            "archive-" + Guid.NewGuid().ToString("N"),
            new DateTimeOffset(2026, 12, 25, 10, 15, 0, TimeSpan.Zero)
        );
        await fill(writer, builder);
        Result<string> sealedPath = await writer.SealAsync(
            builder.Build(
                new DateTimeOffset(2026, 12, 25, 10, 21, 0, TimeSpan.Zero)
            ),
            CancellationToken.None
        );
        return sealedPath.Value;
    }

    private sealed class FakeWriter(
        InMemoryArchiveFiles owner,
        string path,
        string work,
        FakeArchive archive
    ) : IArchiveWriter
    {
        public string Path => work;

        public Task AddDocumentsAsync(
            IReadOnlyList<ArchiveDocument> documents,
            CancellationToken cancellationToken
        )
        {
            archive.Documents.AddRange(documents);
            return Task.CompletedTask;
        }

        public async Task<ArchiveFileInfo> AddFileAsync(
            string container,
            string name,
            string? contentType,
            IReadOnlyDictionary<string, string> metadata,
            Stream content,
            CancellationToken cancellationToken
        )
        {
            using MemoryStream copy = new();
            await content.CopyToAsync(copy, cancellationToken);
            byte[] bytes = copy.ToArray();
            ArchiveFileInfo info = new(
                container,
                name,
                contentType,
                metadata,
                bytes.Length,
                ArchiveJson.Sha256Hex(bytes)
            );
            archive.Files[(container, name)] = (info, bytes);
            return info;
        }

        public Task AddSettingsAsync(
            IReadOnlyList<ArchiveSettingRow> settings,
            CancellationToken cancellationToken
        )
        {
            archive.Settings.AddRange(settings);
            return Task.CompletedTask;
        }

        public Task AddAuditEntriesAsync(
            IReadOnlyList<AuditRecord> records,
            CancellationToken cancellationToken
        )
        {
            archive.Audit.AddRange(records);
            return Task.CompletedTask;
        }

        public Task<Result<string>> SealAsync(
            ArchiveFileManifest manifest,
            CancellationToken cancellationToken
        )
        {
            archive.Manifest = manifest;
            File.Move(work, path);
            owner.Archives[path] = archive;
            return Task.FromResult(Result.Success(path));
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FakeReader(string path, FakeArchive archive)
        : IArchiveReader
    {
        public string Path => path;

        public Task<ArchiveFileManifest?> ReadManifestAsync(
            CancellationToken cancellationToken
        ) => Task.FromResult(archive.Manifest);

        public async IAsyncEnumerable<ArchiveDocument> ReadDocumentsAsync(
            string? container,
            [EnumeratorCancellation] CancellationToken cancellationToken
        )
        {
            foreach (
                ArchiveDocument row in archive
                    .Documents.Where(row =>
                        container is null || row.Container == container
                    )
                    .OrderBy(row => row.Container, StringComparer.Ordinal)
                    .ThenBy(row => row.VesselId, StringComparer.Ordinal)
                    .ThenBy(row => row.Id, StringComparer.Ordinal)
            )
            {
                yield return row;
            }

            await Task.CompletedTask;
        }

        public async IAsyncEnumerable<ArchiveFileInfo> ReadFileIndexAsync(
            [EnumeratorCancellation] CancellationToken cancellationToken
        )
        {
            foreach (
                (ArchiveFileInfo info, byte[] _) in archive
                    .Files.Values.OrderBy(
                        file => file.Info.Container,
                        StringComparer.Ordinal
                    )
                    .ThenBy(file => file.Info.Name, StringComparer.Ordinal)
            )
            {
                yield return info;
            }

            await Task.CompletedTask;
        }

        public Task<Stream> OpenFileAsync(
            string container,
            string name,
            CancellationToken cancellationToken
        ) =>
            Task.FromResult<Stream>(
                new MemoryStream(archive.Files[(container, name)].Bytes)
            );

        public async IAsyncEnumerable<ArchiveSettingRow> ReadSettingsAsync(
            [EnumeratorCancellation] CancellationToken cancellationToken
        )
        {
            foreach (
                ArchiveSettingRow row in archive.Settings.OrderBy(
                    row => row.Key,
                    StringComparer.Ordinal
                )
            )
            {
                yield return row;
            }

            await Task.CompletedTask;
        }

        public async IAsyncEnumerable<AuditRecord> ReadAuditEntriesAsync(
            [EnumeratorCancellation] CancellationToken cancellationToken
        )
        {
            foreach (AuditRecord record in archive.Audit)
            {
                yield return record;
            }

            await Task.CompletedTask;
        }

        public Task<ArchiveCounts> CountAsync(
            CancellationToken cancellationToken
        )
        {
            Dictionary<string, ArchiveContainerCount> documents = archive
                .Documents.GroupBy(row => row.Container)
                .ToDictionary(
                    group => group.Key,
                    group => new ArchiveContainerCount(
                        group.Count(),
                        group
                            .GroupBy(row => row.Type)
                            .ToDictionary(
                                types => types.Key,
                                types => types.Count()
                            )
                    )
                );
            return Task.FromResult(
                new ArchiveCounts(
                    documents,
                    archive.Files.Count,
                    archive.Files.Values.Sum(file => file.Info.Size),
                    archive.Settings.Count,
                    archive.Audit.Count,
                    []
                )
            );
        }

        public Task<string> IntegrityCheckAsync(
            CancellationToken cancellationToken
        ) => Task.FromResult(archive.Integrity);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
