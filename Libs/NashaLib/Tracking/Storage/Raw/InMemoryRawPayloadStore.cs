/*
 * Module Name
 *
 *      InMemoryRawPayloadStore.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/position-data.md section 9
 *
 * Abstract
 *
 *      Raw payloads in a dictionary: Local without Sqlite, and tests.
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

namespace NashaLib.Tracking;

public sealed class InMemoryRawPayloadStore : RawPayloadStoreBase
{
    private readonly object _gate = new();

    private readonly Dictionary<string, byte[]> _blobs = new(
        System.StringComparer.Ordinal
    );

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _blobs.Count;
            }
        }
    }

    protected override Task<bool> ExistsCoreAsync(
        string name,
        CancellationToken cancellationToken
    )
    {
        lock (_gate)
        {
            return Task.FromResult(_blobs.ContainsKey(name));
        }
    }

    protected override Task<bool> CreateIfAbsentCoreAsync(
        string name,
        byte[] compressed,
        CancellationToken cancellationToken
    )
    {
        lock (_gate)
        {
            return Task.FromResult(_blobs.TryAdd(name, compressed));
        }
    }

    protected override Task<Stream?> OpenCoreAsync(
        string name,
        CancellationToken cancellationToken
    )
    {
        lock (_gate)
        {
            return Task.FromResult<Stream?>(
                _blobs.TryGetValue(name, out byte[]? bytes)
                    ? new MemoryStream(bytes, writable: false)
                    : null
            );
        }
    }
}
