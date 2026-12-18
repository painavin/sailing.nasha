/*
 * Module Name
 *
 *      BlobMediaStore.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *
 * Abstract
 *
 *      The media store in Azure: the private `media` container, blobs named
 *      `<vessel>/<note>/<attachment>`. Upload and read links are
 *      user-delegation SAS (signed with an Entra-issued key, never the account
 *      key, which is off): upload is Create and Write on one blob over https,
 *      read is Read on one blob with the type, name and
 *      `Cache-Control: private, no-store` set by the SAS.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Azure;
using Azure.Storage;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Sas;
using Microsoft.Extensions.Options;
using NashaLib.Settings;

namespace NashaLib.Common;

internal sealed class BlobMediaStore(
    BlobServiceClient service,
    BlobContainerClient container,
    TimeProvider timeProvider,
    IOptionsMonitor<MediaOptions> options
) : IMediaStore
{
    // A user-delegation key is valid this long; a link never outlives the key
    // that signed it, so one key serves many links.
    [FixedLimit(FixedLimitArea.Time, "How long a media access key lasts")]
    internal static readonly TimeSpan KeyLifetime = TimeSpan.FromHours(4);

    // A link starts a little in the past so a slightly slow clock doesn't make
    // it "not yet valid".
    [FixedLimit(
        FixedLimitArea.Time,
        "How far before now a media link starts, so a slow client clock still works"
    )]
    internal static readonly TimeSpan ClockSkew = TimeSpan.FromMinutes(5);

    private readonly SemaphoreSlim _keyGate = new(1, 1);

    private UserDelegationKey? _key;

    public bool SupportsBlockUpload => true;

    public async Task<MediaGrant> GrantUploadAsync(
        string blobName,
        CancellationToken cancellationToken
    )
    {
        DateTimeOffset expires =
            timeProvider.GetUtcNow() + options.CurrentValue.UploadUrlLifetime;
        BlobSasBuilder sas = new(
            BlobSasPermissions.Create | BlobSasPermissions.Write,
            expires
        );
        return await SignAsync(blobName, sas, expires, cancellationToken);
    }

    public async Task<MediaGrant> GrantReadAsync(
        MediaReadRequest request,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        DateTimeOffset expires = request.ExpiresAt
            ?? timeProvider.GetUtcNow() + options.CurrentValue.ReadUrlLifetime;
        BlobSasBuilder sas = new(BlobSasPermissions.Read, expires)
        {
            ContentType = request.ContentType,
            ContentDisposition = MediaFiles.ContentDisposition(
                request.FileName
            ),
            CacheControl = request.CacheControl
                ?? MediaReadDefaults.CacheControl,
        };
        return await SignAsync(
            request.BlobName,
            sas,
            expires,
            cancellationToken
        );
    }

    public async Task<MediaBlobInfo?> GetInfoAsync(
        string blobName,
        CancellationToken cancellationToken
    )
    {
        try
        {
            Response<BlobProperties> properties = await container
                .GetBlobClient(blobName)
                .GetPropertiesAsync(cancellationToken: cancellationToken);
            return new MediaBlobInfo(properties.Value.ContentLength);
        }
        catch (RequestFailedException missing) when (missing.Status == 404)
        {
            return null;
        }
    }

    public async Task<byte[]> ReadHeadAsync(
        string blobName,
        int count,
        CancellationToken cancellationToken
    )
    {
        Response<BlobDownloadStreamingResult> download = await container
            .GetBlobClient(blobName)
            .DownloadStreamingAsync(
                new BlobDownloadOptions { Range = new HttpRange(0, count) },
                cancellationToken
            );
        using Stream content = download.Value.Content;
        using MemoryStream buffer = new();
        await content.CopyToAsync(buffer, cancellationToken);
        return buffer.ToArray();
    }

    public async Task<bool> DeleteAsync(
        string blobName,
        CancellationToken cancellationToken
    ) =>
        (
            await container
                .GetBlobClient(blobName)
                .DeleteIfExistsAsync(cancellationToken: cancellationToken)
        ).Value;

    public async Task DeletePrefixAsync(
        string prefix,
        CancellationToken cancellationToken
    )
    {
        await foreach (
            BlobItem blob in container.GetBlobsAsync(
                BlobTraits.None,
                BlobStates.None,
                prefix,
                cancellationToken
            )
        )
        {
            await container
                .GetBlobClient(blob.Name)
                .DeleteIfExistsAsync(cancellationToken: cancellationToken);
        }
    }

    public async IAsyncEnumerable<MediaBlobEntry> ListAsync(
        string prefix,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        await foreach (
            BlobItem blob in container.GetBlobsAsync(
                BlobTraits.None,
                BlobStates.None,
                prefix,
                cancellationToken
            )
        )
        {
            yield return new MediaBlobEntry(
                blob.Name,
                blob.Properties.CreatedOn ?? DateTimeOffset.MaxValue,
                blob.Properties.ContentLength ?? 0
            );
        }
    }

    private async Task<MediaGrant> SignAsync(
        string blobName,
        BlobSasBuilder sas,
        DateTimeOffset expires,
        CancellationToken cancellationToken
    )
    {
        if (!MediaBlobNames.IsValid(blobName))
        {
            throw new ArgumentException(
                "Not a media blob name.",
                nameof(blobName)
            );
        }

        sas.BlobContainerName = container.Name;
        sas.BlobName = blobName;
        sas.Resource = "b";
        sas.Protocol = SasProtocol.Https;
        sas.StartsOn = timeProvider.GetUtcNow() - ClockSkew;
        UserDelegationKey key = await KeyAsync(expires, cancellationToken);
        string query = sas.ToSasQueryParameters(key, service.AccountName)
            .ToString();
        return new MediaGrant(
            new UriBuilder(container.GetBlobClient(blobName).Uri)
            {
                Query = query,
            }
                .Uri
                .AbsoluteUri,
            expires
        );
    }

    // The cached key when it outlives the link, else a fresh one (one call to
    // Entra, shared by concurrent requests).
    private async Task<UserDelegationKey> KeyAsync(
        DateTimeOffset linkExpires,
        CancellationToken cancellationToken
    )
    {
        await _keyGate.WaitAsync(cancellationToken);
        try
        {
            if (
                _key is { } cached
                && cached.SignedExpiresOn >= linkExpires
                && cached.SignedStartsOn <= timeProvider.GetUtcNow()
            )
            {
                return cached;
            }

            DateTimeOffset now = timeProvider.GetUtcNow();
            Response<UserDelegationKey> fresh =
                await service.GetUserDelegationKeyAsync(
                    now - ClockSkew,
                    now + KeyLifetime,
                    cancellationToken
                );
            _key = fresh.Value;
            return _key;
        }
        finally
        {
            _keyGate.Release();
        }
    }
}
