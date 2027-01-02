/*
 * Module Name
 *
 *      IArchiveReader.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 4
 *
 * Abstract
 *
 *      Reads one archive file, read-only, refusing anything unexpected.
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

// What verify recounts from the tables themselves.
public sealed record ArchiveCounts(
    IReadOnlyDictionary<string, ArchiveContainerCount> Documents,
    int Files,
    long FileBytes,
    int Settings,
    int AuditEntries,
    // Problems found while counting: a file whose chunks do not add up to its
    // size, and chunks with no files row.
    IReadOnlyList<string> Problems
);

public interface IArchiveReader : IAsyncDisposable
{
    string Path { get; }

    // Null when the manifest row is missing (an unfinished export).
    Task<ArchiveFileManifest?> ReadManifestAsync(
        CancellationToken cancellationToken
    );

    // In key order; container null means all.
    IAsyncEnumerable<ArchiveDocument> ReadDocumentsAsync(
        string? container,
        CancellationToken cancellationToken
    );

    IAsyncEnumerable<ArchiveFileInfo> ReadFileIndexAsync(
        CancellationToken cancellationToken
    );

    // One chunk in memory at a time; the stream is seekable.
    Task<Stream> OpenFileAsync(
        string container,
        string name,
        CancellationToken cancellationToken
    );

    IAsyncEnumerable<ArchiveSettingRow> ReadSettingsAsync(
        CancellationToken cancellationToken
    );

    IAsyncEnumerable<AuditRecord> ReadAuditEntriesAsync(
        CancellationToken cancellationToken
    );

    Task<ArchiveCounts> CountAsync(CancellationToken cancellationToken);

    // "ok" or the first problem SQLite reports.
    Task<string> IntegrityCheckAsync(CancellationToken cancellationToken);
}

public interface IArchiveFiles
{
    // Makes <path>-unfinished, 0600, with the schema; refuses an existing
    // file or leftover.
    Task<Result<IArchiveWriter>> CreateAsync(
        string path,
        CancellationToken cancellationToken
    );

    // Opens read-only. Refuses another application_id or user_version and any
    // table, view or trigger that is not in ArchiveSchema.
    Task<Result<IArchiveReader>> OpenAsync(
        string path,
        CancellationToken cancellationToken
    );
}
