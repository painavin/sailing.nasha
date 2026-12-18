/*
 * Module Name
 *
 *      InMemoryMediaStore.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *
 * Abstract
 *
 *      The in-memory media store used locally by default and in tests. Test
 *      code can put a blob straight in.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;

namespace NashaLib.Common;

public sealed class InMemoryMediaStore : LocalMediaStoreBase
{
    private readonly TimeProvider _clock;

    private readonly ConcurrentDictionary<string, byte[]> _blobs = new(
        StringComparer.Ordinal
    );

    private readonly ConcurrentDictionary<string, DateTimeOffset> _created =
        new(StringComparer.Ordinal);

    public InMemoryMediaStore(
        TimeProvider timeProvider,
        IOptionsMonitor<MediaOptions> options
    )
        : base(timeProvider, options)
    {
        _clock = timeProvider;
    }

    public int Count => _blobs.Count;

    public bool Contains(string blobName) => _blobs.ContainsKey(blobName);

    // What the browser's PUT does, without the link.
    public void Put(
        string blobName,
        byte[] bytes,
        DateTimeOffset? createdAt = null
    )
    {
        CheckName(blobName);
        _blobs[blobName] = bytes;
        _created[blobName] = createdAt ?? _clock.GetUtcNow();
    }

    public override Task DeletePrefixAsync(
        string prefix,
        CancellationToken cancellationToken
    )
    {
        CheckPrefix(prefix);
        foreach (
            string? name in _blobs
                .Keys.Where(name =>
                    name.StartsWith(prefix, StringComparison.Ordinal)
                )
                .ToList()
        )
        {
            _blobs.TryRemove(name, out _);
            _created.TryRemove(name, out _);
        }

        return Task.CompletedTask;
    }

    public override async IAsyncEnumerable<MediaBlobEntry> ListAsync(
        string prefix,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        foreach (
            (string? name, byte[]? bytes) in _blobs
                .Where(blob =>
                    blob.Key.StartsWith(prefix, StringComparison.Ordinal)
                )
                .ToList()
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return new MediaBlobEntry(
                name,
                _created.GetValueOrDefault(name, _clock.GetUtcNow()),
                bytes.Length
            );
        }

        await Task.CompletedTask;
    }

    protected override Task StoreAsync(
        string blobName,
        byte[] bytes,
        CancellationToken cancellationToken
    )
    {
        _blobs[blobName] = bytes;
        _created[blobName] = _clock.GetUtcNow();
        return Task.CompletedTask;
    }

    protected override Task<byte[]?> LoadAsync(
        string blobName,
        CancellationToken cancellationToken
    ) =>
        Task.FromResult(
            _blobs.TryGetValue(blobName, out byte[]? bytes) ? bytes : null
        );

    protected override Task<bool> RemoveAsync(
        string blobName,
        CancellationToken cancellationToken
    ) =>
        Task.FromResult(
            _blobs.TryRemove(blobName, out _)
                | _created.TryRemove(blobName, out _)
        );
}
