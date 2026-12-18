/*
 * Module Name
 *
 *      BlobRawPayloadStore.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/position-data.md section 9
 *      docs/architecture/tracking/position-data.md section 10
 *
 * Abstract
 *
 *      Raw payloads in the private `raw` container of the storage account. Each
 *      blob is created once with If-None-Match: * and never overwritten.
 *      Retention and an immutability policy are an open decision so none is set
 *      yet. Not exercised against Azure: tests use a fake container.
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
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace NashaLib.Tracking;

// The raw blob operations, so the write-once rule is tested without Azure.
internal interface IRawBlobContainer
{
    Task<bool> ExistsAsync(string name, CancellationToken cancellationToken);

    // False when the blob already exists (409 or 412); never overwrites.
    Task<bool> CreateIfAbsentAsync(
        string name,
        byte[] compressed,
        CancellationToken cancellationToken
    );

    Task<Stream?> OpenReadAsync(
        string name,
        CancellationToken cancellationToken
    );
}

internal sealed class AzureRawBlobContainer(BlobContainerClient container)
    : IRawBlobContainer
{
    public async Task<bool> ExistsAsync(
        string name,
        CancellationToken cancellationToken
    ) =>
        (
            await container.GetBlobClient(name).ExistsAsync(cancellationToken)
        ).Value;

    public async Task<bool> CreateIfAbsentAsync(
        string name,
        byte[] compressed,
        CancellationToken cancellationToken
    )
    {
        try
        {
            await container
                .GetBlobClient(name)
                .UploadAsync(
                    BinaryData.FromBytes(compressed),
                    new BlobUploadOptions
                    {
                        HttpHeaders = new BlobHttpHeaders
                        {
                            ContentType = "application/gzip",
                        },
                        Conditions = new BlobRequestConditions
                        {
                            IfNoneMatch = ETag.All,
                        },
                    },
                    cancellationToken
                );
            return true;
        }
        catch (RequestFailedException exists) when (exists.Status is 409 or 412)
        {
            return false;
        }
    }

    public async Task<Stream?> OpenReadAsync(
        string name,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return (
                await container
                    .GetBlobClient(name)
                    .DownloadStreamingAsync(
                        cancellationToken: cancellationToken
                    )
            )
                .Value
                .Content;
        }
        catch (RequestFailedException missing) when (missing.Status == 404)
        {
            return null;
        }
    }
}

public sealed class BlobRawPayloadStore : RawPayloadStoreBase
{
    private readonly IRawBlobContainer _container;

    public BlobRawPayloadStore(BlobContainerClient container)
        : this(
            new AzureRawBlobContainer(
                container ?? throw new ArgumentNullException(nameof(container))
            )
        ) { }

    internal BlobRawPayloadStore(IRawBlobContainer container)
    {
        _container = container
            ?? throw new ArgumentNullException(nameof(container));
    }

    protected override Task<bool> ExistsCoreAsync(
        string name,
        CancellationToken cancellationToken
    ) => _container.ExistsAsync(name, cancellationToken);

    protected override Task<bool> CreateIfAbsentCoreAsync(
        string name,
        byte[] compressed,
        CancellationToken cancellationToken
    ) => _container.CreateIfAbsentAsync(name, compressed, cancellationToken);

    protected override Task<Stream?> OpenCoreAsync(
        string name,
        CancellationToken cancellationToken
    ) => _container.OpenReadAsync(name, cancellationToken);
}
