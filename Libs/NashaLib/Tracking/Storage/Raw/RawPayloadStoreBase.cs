/*
 * Module Name
 *
 *      RawPayloadStoreBase.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/position-data.md section 9
 *
 * Abstract
 *
 *      The rules every raw payload store shares: the content-hash name, gzip,
 *      write once and never overwrite, and a name check before any path or blob
 *      is touched. A store supplies only exists, create-if-absent and open.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.IO;
using System.IO.Compression;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;

namespace NashaLib.Tracking;

public abstract class RawPayloadStoreBase : IRawPayloadStore
{
    public async Task<Result<StoredRawPayload>> PutAsync(
        RawPayloadUpload upload,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(upload);

        if (upload.Payload.Content.IsEmpty)
        {
            return Error.Validation("A raw payload can't be empty.");
        }

        string name;
        try
        {
            name = RawPayloadName.For(upload);
        }
        catch (ArgumentException)
        {
            return Error.Validation(
                "The raw payload's source isn't a valid source name."
            );
        }

        if (await ExistsCoreAsync(name, cancellationToken))
        {
            return new StoredRawPayload(
                name,
                upload.Payload.Content.Length,
                AlreadyStored: true
            );
        }

        // Losing a race to an identical writer is fine: same name means same
        // content.
        bool created = await CreateIfAbsentCoreAsync(
            name,
            RawPayloadName.Compress(upload.Payload.Content),
            cancellationToken
        );
        return new StoredRawPayload(
            name,
            upload.Payload.Content.Length,
            AlreadyStored: !created
        );
    }

    public async Task<Result<bool>> ExistsAsync(
        string name,
        CancellationToken cancellationToken
    )
    {
        if (!RawPayloadName.IsValid(name))
        {
            return Error.Validation("Not a raw payload name.");
        }

        return await ExistsCoreAsync(name, cancellationToken);
    }

    public async Task<Result<Stream>> OpenReadAsync(
        string name,
        CancellationToken cancellationToken
    )
    {
        if (!RawPayloadName.IsValid(name))
        {
            return Error.Validation("Not a raw payload name.");
        }

        Stream? compressed = await OpenCoreAsync(name, cancellationToken);
        return compressed is null
            ? Error.NotFound("There is no such raw payload.")
            : new GZipStream(compressed, CompressionMode.Decompress);
    }

    // The name has been checked; true when it is there.
    protected abstract Task<bool> ExistsCoreAsync(
        string name,
        CancellationToken cancellationToken
    );

    // Must never replace an existing payload; false when one was already there.
    protected abstract Task<bool> CreateIfAbsentCoreAsync(
        string name,
        byte[] compressed,
        CancellationToken cancellationToken
    );

    // The compressed bytes, or null when absent.
    protected abstract Task<Stream?> OpenCoreAsync(
        string name,
        CancellationToken cancellationToken
    );
}
