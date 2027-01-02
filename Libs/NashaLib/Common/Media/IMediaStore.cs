/*
 * Module Name
 *
 *      IMediaStore.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *
 * Abstract
 *
 *      Where the photos and PDFs of project notes live: private blobs the
 *      browser writes and reads only through short-lived links the API hands
 *      out after its role checks. Implementations: Blob (Azure, user-delegation
 *      SAS), Local (files) and InMemory.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace NashaLib.Common;

// Url works for one blob and one verb until ExpiresAt; Local urls are relative
// to the NashaWeb host.
public sealed record MediaGrant(string Url, DateTimeOffset ExpiresAt);

public sealed record MediaBlobInfo(long SizeBytes);

// One stored blob as a listing shows it: name, when it was created and its
// size, nothing of its content.
public sealed record MediaBlobEntry(
    string Name,
    DateTimeOffset CreatedAt,
    long SizeBytes
);

// What the server tells the browser to send back when it reads: the stored type
// and a name for "save as".
public sealed record MediaReadRequest(
    string BlobName,
    string ContentType,
    string FileName
)
{
    // Both optional: a fixed expiry (so posts can round links to the half hour)
    // and the Cache-Control the answer carries. Unset, a link lives
    // MediaOptions.ReadUrlLifetime and is `private, no-store`.
    public DateTimeOffset? ExpiresAt { get; init; }

    public string? CacheControl { get; init; }
}

public interface IMediaStore
{
    // True when the link takes the Azure block upload (Put Block, Put Block
    // List); Local takes one PUT.
    bool SupportsBlockUpload { get; }

    // Write-only (create and write) for ONE blob; never list, read or delete.
    Task<MediaGrant> GrantUploadAsync(
        string blobName,
        CancellationToken cancellationToken
    );

    // Read-only for ONE blob; the answer carries the given type and name and
    // the request's Cache-Control (default `private, no-store`).
    Task<MediaGrant> GrantReadAsync(
        MediaReadRequest request,
        CancellationToken cancellationToken
    );

    // Null when nothing was uploaded under that name.
    Task<MediaBlobInfo?> GetInfoAsync(
        string blobName,
        CancellationToken cancellationToken
    );

    // The first bytes of the blob (fewer when it is shorter), for the
    // magic-number check.
    Task<byte[]> ReadHeadAsync(
        string blobName,
        int count,
        CancellationToken cancellationToken
    );

    // True when there was a blob to delete.
    Task<bool> DeleteAsync(
        string blobName,
        CancellationToken cancellationToken
    );

    // Every blob whose name starts with the prefix (a note's files go with the
    // note).
    Task DeletePrefixAsync(string prefix, CancellationToken cancellationToken);

    // Every blob whose name starts with the prefix, paged by the store, in no
    // promised order (`logbook clean-orphans`).
    IAsyncEnumerable<MediaBlobEntry> ListAsync(
        string prefix,
        CancellationToken cancellationToken
    );
}

// Local only: NashaWeb's stand-in for Azure Blob's SAS endpoints, so the upload
// flow runs without Azure (never registered in Test or Prod).
public interface ILocalMediaEndpoint
{
    public const string Route = "local-media";

    // `query` reads the signed link's query string. Forbidden: bad, expired or
    // wrong-verb signature; Validation: too large.
    Task<Result> PutAsync(
        string blobName,
        Func<string, string?> query,
        Stream body,
        CancellationToken cancellationToken
    );

    Task<Result<LocalMediaFile>> GetAsync(
        string blobName,
        Func<string, string?> query,
        CancellationToken cancellationToken
    );
}

// Content is read once and disposed by the caller (the response does it).
public sealed record LocalMediaFile(
    Stream Content,
    string ContentType,
    string FileName
)
{
    public string CacheControl { get; init; } = MediaReadDefaults.CacheControl;
}

public static class MediaReadDefaults
{
    public const string CacheControl = "private, no-store";
}
