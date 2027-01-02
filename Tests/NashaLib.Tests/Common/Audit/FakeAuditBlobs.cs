/*
 * Module Name
 *
 *      FakeAuditBlobs.cs
 *
 * Reference
 *
 *      docs/architecture/common/audit-search.md section 3
 *      docs/architecture/export/sqlite-archive.md section 9.2
 *
 * Abstract
 *
 *      An in-memory stand-in for the `audit` blob container: append blobs
 *      that keep the blocks written to them, a listing by prefix and a
 *      download, so the log, the import target and the reindex run without
 *      Azure.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Azure;
using Azure.Core;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Blobs.Specialized;

namespace NashaLib.Tests;

internal sealed class FakeAuditBlobContainer : BlobContainerClient
{
    public Dictionary<string, FakeAuditAppendBlob> Blobs { get; } = [];

    public FakeAuditAppendBlob Blob(string name)
    {
        if (!Blobs.TryGetValue(name, out FakeAuditAppendBlob? blob))
        {
            blob = new FakeAuditAppendBlob();
            Blobs[name] = blob;
        }

        return blob;
    }

    protected override AppendBlobClient GetAppendBlobClientCore(
        string blobName
    ) => Blob(blobName);

    public override AsyncPageable<BlobItem> GetBlobsAsync(
        BlobTraits traits = BlobTraits.None,
        BlobStates states = BlobStates.None,
        string? prefix = null,
        CancellationToken cancellationToken = default
    ) =>
        new FakeBlobPages([
            .. Blobs
                .Keys.Where(name =>
                    prefix is null
                    || name.StartsWith(prefix, StringComparison.Ordinal)
                )
                .Order(StringComparer.Ordinal)
                .Select(name => BlobsModelFactory.BlobItem(name: name)),
        ]);

    public override BlobClient GetBlobClient(string blobName) =>
        new FakeDownloadBlob(Blob(blobName));
}

internal sealed class FakeAuditAppendBlob : AppendBlobClient
{
    private bool _exists;

    public List<string> Lines { get; } = [];

    public int Creates { get; private set; }

    public string? ContentType { get; private set; }

    public bool CreatedByAnotherAppend { get; set; }

    public RequestFailedException? Failure { get; set; }

    public RequestFailedException? CreateFailure { get; set; }

    // Holds its 50,000 blocks already.
    public bool Full { get; set; }

    public int Attempts { get; private set; }

    public override Task<Response<BlobAppendInfo>> AppendBlockAsync(
        Stream content,
        AppendBlobAppendBlockOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        Attempts++;
        if (Failure is not null)
        {
            throw Failure;
        }

        if (Full)
        {
            throw new RequestFailedException(
                409,
                "The committed block count cannot exceed the maximum limit.",
                BlobErrorCode.BlockCountExceedsLimit.ToString(),
                null
            );
        }

        if (!_exists)
        {
            throw new RequestFailedException(
                404,
                "The specified blob does not exist.",
                BlobErrorCode.BlobNotFound.ToString(),
                null
            );
        }

        using StreamReader reader = new StreamReader(content, Encoding.UTF8);
        Lines.Add(reader.ReadToEnd());
        return Task.FromResult(
            Response.FromValue(
                BlobsModelFactory.BlobAppendInfo(
                    new ETag("\"1\""),
                    DateTimeOffset.UnixEpoch,
                    null,
                    null,
                    null,
                    Lines.Count,
                    false,
                    null,
                    null
                ),
                new FakeBlobResponse(201)
            )
        );
    }

    public override Task<Response<BlobContentInfo>> CreateIfNotExistsAsync(
        AppendBlobCreateOptions options,
        CancellationToken cancellationToken = default
    )
    {
        if (CreateFailure is not null)
        {
            throw CreateFailure;
        }

        // Already there: the SDK answers null rather than throwing.
        if (CreatedByAnotherAppend || _exists)
        {
            _exists = true;
            return Task.FromResult<Response<BlobContentInfo>>(null!);
        }

        _exists = true;
        Creates++;
        ContentType = options?.HttpHeaders?.ContentType;
        return Task.FromResult(
            Response.FromValue(
                BlobsModelFactory.BlobContentInfo(
                    new ETag("\"0\""),
                    DateTimeOffset.UnixEpoch,
                    null,
                    null,
                    0
                ),
                new FakeBlobResponse(201)
            )
        );
    }
}

internal sealed class FakeBlobResponse(int status) : Response
{
    public override int Status => status;

    public override string ReasonPhrase => string.Empty;

    public override Stream? ContentStream { get; set; }

    public override string ClientRequestId { get; set; } = string.Empty;

    public override void Dispose() { }

    protected override bool ContainsHeader(string name) => false;

    protected override IEnumerable<HttpHeader> EnumerateHeaders() => [];

    protected override bool TryGetHeader(
        string name,
        [NotNullWhen(true)] out string? value
    )
    {
        value = null;
        return false;
    }

    protected override bool TryGetHeaderValues(
        string name,
        [NotNullWhen(true)] out IEnumerable<string>? values
    )
    {
        values = null;
        return false;
    }
}

internal sealed class FakeBlobPages(IReadOnlyList<BlobItem> items)
    : AsyncPageable<BlobItem>
{
    public override async IAsyncEnumerable<Page<BlobItem>> AsPages(
        string? continuationToken = null,
        int? pageSizeHint = null
    )
    {
        await Task.CompletedTask;
        yield return Page<BlobItem>.FromValues(
            items,
            null,
            new FakeBlobResponse(200)
        );
    }
}

internal sealed class FakeDownloadBlob(FakeAuditAppendBlob blob) : BlobClient
{
    public override Task<Response<BlobDownloadResult>> DownloadContentAsync(
        CancellationToken cancellationToken
    ) =>
        Task.FromResult(
            Response.FromValue(
                BlobsModelFactory.BlobDownloadResult(
                    BinaryData.FromString(string.Concat(blob.Lines))
                ),
                new FakeBlobResponse(200)
            )
        );
}
