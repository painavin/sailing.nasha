/*
 * Module Name
 *
 *      IArchiveWriter.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 4
 *
 * Abstract
 *
 *      Writes one archive file: rows in, the manifest last, then the rename.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;

namespace NashaLib.Export;

// body is canonical JSON with no Cosmos system properties.
public sealed record ArchiveDocument(
    string Container,
    string VesselId,
    string Id,
    string Type,
    string Body
);

public sealed record ArchiveSettingRow(string Key, string Body);

// Size and Sha256 are measured by the writer while it stores the bytes.
public sealed record ArchiveFileInfo(
    string Container,
    string Name,
    string? ContentType,
    IReadOnlyDictionary<string, string> Metadata,
    long Size,
    string Sha256
);

public interface IArchiveWriter : IAsyncDisposable
{
    // The path of the file being written (it ends in the unfinished suffix
    // until SealAsync has renamed it).
    string Path { get; }

    Task AddDocumentsAsync(
        IReadOnlyList<ArchiveDocument> documents,
        CancellationToken cancellationToken
    );

    // Chunks first, the files row last, so a files row is a whole file.
    Task<ArchiveFileInfo> AddFileAsync(
        string container,
        string name,
        string? contentType,
        IReadOnlyDictionary<string, string> metadata,
        Stream content,
        CancellationToken cancellationToken
    );

    Task AddSettingsAsync(
        IReadOnlyList<ArchiveSettingRow> settings,
        CancellationToken cancellationToken
    );

    Task AddAuditEntriesAsync(
        IReadOnlyList<AuditRecord> records,
        CancellationToken cancellationToken
    );

    // Writes the manifest row, runs the integrity check, syncs, closes and
    // renames to the final name. The final path is the answer.
    Task<Result<string>> SealAsync(
        ArchiveFileManifest manifest,
        CancellationToken cancellationToken
    );
}
