/*
 * Module Name
 *
 *      IRawPayloadStore.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/position-data.md section 9
 *
 * Abstract
 *
 *      Keeps what a door received, byte for byte, gzip-compressed and never
 *      changed. A payload is named by the hash of its content, so the same file
 *      is stored once however often it is imported. InMemory, Local
 *      (the SQLite file's blobs table) and Blob (the private `raw` container).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;

namespace NashaLib.Tracking;

// Date picks the name's year and month folder: the UTC date of the payload's
// first GPS fix, or of receipt when it has none.
public sealed record RawPayloadUpload(
    string Source,
    DateTimeOffset Date,
    RawPayload Payload
);

// Bytes is the size as received; AlreadyStored is true when the identical
// payload was there and nothing was written.
public sealed record StoredRawPayload(
    string Name,
    long Bytes,
    bool AlreadyStored
);

public interface IRawPayloadStore
{
    // Idempotent: the same content under the same source and month is the same
    // name and is written once.
    Task<Result<StoredRawPayload>> PutAsync(
        RawPayloadUpload upload,
        CancellationToken cancellationToken
    );

    Task<Result<bool>> ExistsAsync(
        string name,
        CancellationToken cancellationToken
    );

    // The decompressed content; the caller disposes the stream. NotFound when
    // there is no such payload.
    Task<Result<Stream>> OpenReadAsync(
        string name,
        CancellationToken cancellationToken
    );
}
