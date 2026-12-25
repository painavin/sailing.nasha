/*
 * Module Name
 *
 *      IExportBlobs.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 12
 *
 * Abstract
 *
 *      Listing, reading and writing blobs for the files part.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace NashaLib.Export;

public sealed record ExportBlob(
    string Container,
    string Name,
    long Size,
    string? ContentType,
    IReadOnlyDictionary<string, string> Metadata
);

public interface IExportBlobs
{
    IAsyncEnumerable<ExportBlob> ListAsync(
        string container,
        CancellationToken cancellationToken
    );

    Task<Stream> OpenReadAsync(
        ExportBlob blob,
        CancellationToken cancellationToken
    );

    Task<ExportBlob?> FindAsync(
        string container,
        string name,
        CancellationToken cancellationToken
    );

    Task UploadAsync(
        ExportBlob blob,
        Stream content,
        CancellationToken cancellationToken
    );

    // SHA-256 (lower-case hex) of the stored blob, read from the store.
    Task<string> HashAsync(
        ExportBlob blob,
        CancellationToken cancellationToken
    );
}
