/*
 * Module Name
 *
 *      InMemoryMediaStore.cs
 *
 * Abstract
 *
 *      The in-memory media store used locally by default and in tests (decision #58). Test code can put a blob straight in.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using NashaLib.Storage.Local;

namespace NashaLib.Storage.InMemory;

public sealed class InMemoryMediaStore(TimeProvider timeProvider, MediaOptions options) : LocalMediaStoreBase(timeProvider, options)
{
    private readonly ConcurrentDictionary<string, byte[]> _blobs = new(StringComparer.Ordinal);

    public int Count => _blobs.Count;

    public bool Contains(string blobName) => _blobs.ContainsKey(blobName);

    // What the browser's PUT does, without the link.
    public void Put(string blobName, byte[] bytes)
    {
        CheckName(blobName);
        _blobs[blobName] = bytes;
    }

    public override Task DeletePrefixAsync(string prefix, CancellationToken cancellationToken)
    {
        CheckPrefix(prefix);
        foreach (var name in _blobs.Keys.Where(name => name.StartsWith(prefix, StringComparison.Ordinal)).ToList())
        {
            _blobs.TryRemove(name, out _);
        }

        return Task.CompletedTask;
    }

    protected override Task StoreAsync(string blobName, byte[] bytes, CancellationToken cancellationToken)
    {
        _blobs[blobName] = bytes;
        return Task.CompletedTask;
    }

    protected override Task<byte[]?> LoadAsync(string blobName, CancellationToken cancellationToken) =>
        Task.FromResult(_blobs.TryGetValue(blobName, out var bytes) ? bytes : null);

    protected override Task<bool> RemoveAsync(string blobName, CancellationToken cancellationToken) =>
        Task.FromResult(_blobs.TryRemove(blobName, out _));
}
