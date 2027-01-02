/*
 * Module Name
 *
 *      SqliteRawPayloadStore.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/position-data.md section 9
 *
 * Abstract
 *
 *      Raw payloads in the SQLite file, in the `raw` container of the blobs
 *      table under their names (`raw/<source>/<yyyy>/<MM>/...`). Created only
 *      when absent, and never changed after.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;

namespace NashaLib.Tracking;

internal sealed class SqliteRawPayloadStore(SqliteBlobs blobs)
    : RawPayloadStoreBase
{
    private const string Container = StorageOptions.RawContainer;

    protected override async Task<bool> ExistsCoreAsync(
        string name,
        CancellationToken cancellationToken
    ) => await blobs.FindAsync(Container, name, cancellationToken) is not null;

    protected override async Task<bool> CreateIfAbsentCoreAsync(
        string name,
        byte[] compressed,
        CancellationToken cancellationToken
    )
    {
        await using MemoryStream body = new(compressed, writable: false);
        return await blobs.WriteAsync(
                Container,
                name,
                body,
                new SqliteBlobWrite
                {
                    ContentType = "application/gzip",
                    CreateOnly = true,
                },
                cancellationToken
            ) == SqliteBlobWriteResult.Written;
    }

    protected override Task<Stream?> OpenCoreAsync(
        string name,
        CancellationToken cancellationToken
    ) => blobs.OpenReadAsync(Container, name, cancellationToken);
}
