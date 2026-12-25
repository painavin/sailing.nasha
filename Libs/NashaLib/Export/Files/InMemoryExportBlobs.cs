/*
 * Module Name
 *
 *      InMemoryExportBlobs.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 4
 *
 * Abstract
 *
 *      Local with the memory provider (a fresh process, so empty) and the
 *      test double.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace NashaLib.Export;

public sealed class InMemoryExportBlobs : IExportBlobs
{
    private sealed record Entry(ExportBlob Blob, byte[] Bytes);

    private readonly SortedDictionary<(string, string), Entry> _items = new();

    public void Add(
        string container,
        string name,
        byte[] bytes,
        string? contentType = null,
        IReadOnlyDictionary<string, string>? metadata = null
    ) =>
        _items[(container, name)] = new Entry(
            new ExportBlob(
                container,
                name,
                bytes.Length,
                contentType,
                metadata ?? new Dictionary<string, string>()
            ),
            bytes
        );

    public byte[]? BytesOf(string container, string name) =>
        _items.TryGetValue((container, name), out Entry? item)
            ? item.Bytes
            : null;

    public async IAsyncEnumerable<ExportBlob> ListAsync(
        string container,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        foreach (
            Entry entry in _items
                .Where(pair => pair.Key.Item1 == container)
                .OrderBy(pair => pair.Key.Item2, StringComparer.Ordinal)
                .Select(pair => pair.Value)
                .ToList()
        )
        {
            yield return entry.Blob;
        }

        await Task.CompletedTask;
    }

    public Task<Stream> OpenReadAsync(
        ExportBlob blob,
        CancellationToken cancellationToken
    ) =>
        _items.TryGetValue((blob.Container, blob.Name), out Entry? item)
            ? Task.FromResult<Stream>(new MemoryStream(item.Bytes, false))
            : throw new FileNotFoundException(
                $"{blob.Container}/{blob.Name} is gone."
            );

    public Task<ExportBlob?> FindAsync(
        string container,
        string name,
        CancellationToken cancellationToken
    ) =>
        Task.FromResult<ExportBlob?>(
            _items.TryGetValue((container, name), out Entry? item)
                ? item.Blob
                : null
        );

    public async Task UploadAsync(
        ExportBlob blob,
        Stream content,
        CancellationToken cancellationToken
    )
    {
        using MemoryStream copy = new();
        await content.CopyToAsync(copy, cancellationToken);
        Add(
            blob.Container,
            blob.Name,
            copy.ToArray(),
            blob.ContentType,
            blob.Metadata
        );
    }

    public Task<string> HashAsync(
        ExportBlob blob,
        CancellationToken cancellationToken
    ) =>
        Task.FromResult(
            _items.TryGetValue((blob.Container, blob.Name), out Entry? item)
                ? Convert.ToHexStringLower(SHA256.HashData(item.Bytes))
                : throw new FileNotFoundException(
                    $"{blob.Container}/{blob.Name} is gone."
                )
        );
}
