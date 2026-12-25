/*
 * Module Name
 *
 *      AzureExportBlobs.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 4
 *
 * Abstract
 *
 *      The blobs of media, raw and site in Azure Blob Storage, read and
 *      written under the signed-in Owner's data roles. Downloads are
 *      checked by the SDK's own transfer checksums.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Azure;
using Azure.Storage;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace NashaLib.Export;

internal sealed class AzureExportBlobs(BlobServiceClient service) : IExportBlobs
{
    public async IAsyncEnumerable<ExportBlob> ListAsync(
        string container,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        BlobContainerClient client = service.GetBlobContainerClient(container);
        await foreach (
            BlobItem item in client.GetBlobsAsync(
                new GetBlobsOptions { Traits = BlobTraits.Metadata },
                cancellationToken
            )
        )
        {
            yield return ToExportBlob(
                container,
                item.Name,
                item.Properties.ContentLength,
                item.Properties.ContentType,
                item.Metadata
            );
        }
    }

    // A blob deleted since it was listed is a FileNotFoundException, so the
    // export can report it as changed during the run.
    public async Task<Stream> OpenReadAsync(
        ExportBlob blob,
        CancellationToken cancellationToken
    )
    {
        BlobClient client = service
            .GetBlobContainerClient(blob.Container)
            .GetBlobClient(blob.Name);
        try
        {
            Response<BlobDownloadStreamingResult> response =
                await client.DownloadStreamingAsync(
                    new BlobDownloadOptions
                    {
                        TransferValidation =
                            new DownloadTransferValidationOptions
                            {
                                ChecksumAlgorithm =
                                    StorageChecksumAlgorithm.Auto,
                            },
                    },
                    cancellationToken
                );
            return response.Value.Content;
        }
        catch (RequestFailedException exception)
            when (exception.Status == (int)HttpStatusCode.NotFound)
        {
            throw new FileNotFoundException(
                $"{blob.Container}/{blob.Name} is gone.",
                exception
            );
        }
    }

    public async Task<ExportBlob?> FindAsync(
        string container,
        string name,
        CancellationToken cancellationToken
    )
    {
        try
        {
            BlobProperties properties = await service
                .GetBlobContainerClient(container)
                .GetBlobClient(name)
                .GetPropertiesAsync(cancellationToken: cancellationToken);
            return ToExportBlob(
                container,
                name,
                properties.ContentLength,
                properties.ContentType,
                properties.Metadata
            );
        }
        catch (RequestFailedException exception)
            when (exception.Status == (int)HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task UploadAsync(
        ExportBlob blob,
        Stream content,
        CancellationToken cancellationToken
    )
    {
        BlobClient client = service
            .GetBlobContainerClient(blob.Container)
            .GetBlobClient(blob.Name);
        await client.UploadAsync(
            content,
            new BlobUploadOptions
            {
                HttpHeaders = new BlobHttpHeaders
                {
                    ContentType = blob.ContentType,
                },
                Metadata = new Dictionary<string, string>(blob.Metadata),
            },
            cancellationToken
        );
    }

    // Azure reports an MD5 at most, so SHA-256 is computed over a read.
    public async Task<string> HashAsync(
        ExportBlob blob,
        CancellationToken cancellationToken
    )
    {
        await using Stream stream = await OpenReadAsync(
            blob,
            cancellationToken
        );
        return Convert.ToHexStringLower(
            await SHA256.HashDataAsync(stream, cancellationToken)
        );
    }

    private static ExportBlob ToExportBlob(
        string container,
        string name,
        long? length,
        string? contentType,
        IDictionary<string, string>? metadata
    ) =>
        new(
            container,
            name,
            length ?? 0,
            contentType,
            new SortedDictionary<string, string>(
                metadata ?? new Dictionary<string, string>(),
                StringComparer.Ordinal
            )
        );
}
