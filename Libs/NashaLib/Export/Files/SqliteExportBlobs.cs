/*
 * Module Name
 *
 *      SqliteExportBlobs.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 4
 *
 * Abstract
 *
 *      The Local blobs: rows of the SQLite blobs table, one container per
 *      name, with the content type and metadata as columns. The media, raw and
 *      site stores read and write the same rows.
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
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;

namespace NashaLib.Export;

internal sealed class SqliteExportBlobs(
    SqliteBlobs blobs,
    IReadOnlySet<string> containers
) : IExportBlobs
{
    public async IAsyncEnumerable<ExportBlob> ListAsync(
        string container,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        Check(container);
        await foreach (
            SqliteBlobInfo info in blobs.ListAsync(
                container,
                string.Empty,
                cancellationToken
            )
        )
        {
            yield return ToExport(info);
        }
    }

    public async Task<Stream> OpenReadAsync(
        ExportBlob blob,
        CancellationToken cancellationToken
    )
    {
        Check(blob.Container);
        return await blobs.OpenReadAsync(
            blob.Container,
            blob.Name,
            cancellationToken
        )
            ?? throw new FileNotFoundException(
                $"{blob.Container}/{blob.Name} is gone."
            );
    }

    public async Task<ExportBlob?> FindAsync(
        string container,
        string name,
        CancellationToken cancellationToken
    )
    {
        Check(container);
        return
            await blobs.FindAsync(container, name, cancellationToken)
                is { } info
            ? ToExport(info)
            : null;
    }

    public async Task UploadAsync(
        ExportBlob blob,
        Stream content,
        CancellationToken cancellationToken
    )
    {
        Check(blob.Container);
        await blobs.WriteAsync(
            blob.Container,
            blob.Name,
            content,
            new SqliteBlobWrite
            {
                ContentType = blob.ContentType,
                Metadata = blob.Metadata,
            },
            cancellationToken
        );
    }

    public async Task<string> HashAsync(
        ExportBlob blob,
        CancellationToken cancellationToken
    )
    {
        await using Stream stream = await OpenReadAsync(
            blob,
            cancellationToken
        );
        return Convert.ToHexStringLower(
            await SHA256.HashDataAsync(stream, cancellationToken)
        );
    }

    private static ExportBlob ToExport(SqliteBlobInfo info) =>
        new(
            info.Container,
            info.Name,
            info.Size,
            info.ContentType,
            new SortedDictionary<string, string>(
                new Dictionary<string, string>(info.Metadata),
                StringComparer.Ordinal
            )
        );

    private void Check(string container)
    {
        if (!containers.Contains(container))
        {
            throw new InvalidOperationException(
                $"There is no local store for the {container} container."
            );
        }
    }
}
