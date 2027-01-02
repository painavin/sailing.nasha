/*
 * Module Name
 *
 *      SqliteMediaStore.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *
 * Abstract
 *
 *      Local media files in the SQLite file, in the `media` container of the
 *      blobs table under the blob names (`<vessel>/<note>/<attachment>`).
 *      Written and read in chunks, and swapped in whole, so a half-written
 *      upload is never read.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;

namespace NashaLib.Common;

internal sealed class SqliteMediaStore(
    SqliteBlobs blobs,
    TimeProvider timeProvider,
    IOptionsMonitor<MediaOptions> options
) : LocalMediaStoreBase(timeProvider, options)
{
    private const string Container = StorageOptions.MediaContainer;

    public override async Task DeletePrefixAsync(
        string prefix,
        CancellationToken cancellationToken
    )
    {
        CheckPrefix(prefix);
        await blobs.DeletePrefixAsync(Container, prefix, cancellationToken);
    }

    // A name that isn't a media blob name (a stray row) is skipped, never
    // reported or deleted.
    public override async IAsyncEnumerable<MediaBlobEntry> ListAsync(
        string prefix,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        await foreach (
            SqliteBlobInfo blob in blobs.ListAsync(
                Container,
                prefix,
                cancellationToken
            )
        )
        {
            if (MediaBlobNames.IsValid(blob.Name))
            {
                yield return new MediaBlobEntry(
                    blob.Name,
                    blob.UpdatedAt,
                    blob.Size
                );
            }
        }
    }

    protected override async Task<bool> StoreAsync(
        string blobName,
        Stream body,
        long maxBytes,
        CancellationToken cancellationToken
    ) =>
        await blobs.WriteAsync(
            Container,
            blobName,
            body,
            new SqliteBlobWrite { MaxBytes = maxBytes },
            cancellationToken
        ) == SqliteBlobWriteResult.Written;

    protected override Task<Stream?> OpenAsync(
        string blobName,
        CancellationToken cancellationToken
    ) => blobs.OpenReadAsync(Container, blobName, cancellationToken);

    protected override Task<bool> RemoveAsync(
        string blobName,
        CancellationToken cancellationToken
    ) => blobs.DeleteAsync(Container, blobName, cancellationToken);
}
