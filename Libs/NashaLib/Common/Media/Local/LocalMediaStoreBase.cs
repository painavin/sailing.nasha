/*
 * Module Name
 *
 *      LocalMediaStoreBase.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *
 * Abstract
 *
 *      The Local media stores' shared half: links are relative
 *      `/api/local-media/<blob>` urls signed with an HMAC over the verb, blob,
 *      expiry, type and name, so the upload flow behaves like Azure's SAS
 *      without Azure. The key is made fresh for each process, so links die with
 *      it. Never registered in Test or Prod.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;

namespace NashaLib.Common;

public abstract class LocalMediaStoreBase(
    TimeProvider timeProvider,
    IOptionsMonitor<MediaOptions> options
) : IMediaStore, ILocalMediaEndpoint
{
    private const string Upload = "w";

    private const string Read = "r";

    private readonly byte[] _key = RandomNumberGenerator.GetBytes(32);

    public bool SupportsBlockUpload => false;

    public Task<MediaGrant> GrantUploadAsync(
        string blobName,
        CancellationToken cancellationToken
    )
    {
        CheckName(blobName);
        DateTimeOffset expires =
            timeProvider.GetUtcNow() + options.CurrentValue.UploadUrlLifetime;
        return Task.FromResult(
            new MediaGrant(
                Link(blobName, Upload, expires, string.Empty, string.Empty),
                expires
            )
        );
    }

    public Task<MediaGrant> GrantReadAsync(
        MediaReadRequest request,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        CheckName(request.BlobName);
        DateTimeOffset expires = request.ExpiresAt
            ?? timeProvider.GetUtcNow() + options.CurrentValue.ReadUrlLifetime;
        return Task.FromResult(
            new MediaGrant(
                Link(
                    request.BlobName,
                    Read,
                    expires,
                    request.ContentType,
                    request.FileName,
                    request.CacheControl
                ),
                expires
            )
        );
    }

    public async Task<Result> PutAsync(
        string blobName,
        Func<string, string?> query,
        Stream body,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(body);

        if (Check(blobName, Upload, query) is { } refused)
        {
            return refused;
        }

        // One byte over the biggest file any setting allows; the per-upload
        // limit is checked when the slot is requested.
        using MemoryStream buffer = new();
        byte[] chunk = new byte[64 * 1024];
        int read;
        while ((read = await body.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > MediaLimits.MaxAttachmentBytes)
            {
                return Error.Validation(
                    "The file is larger than any attachment can be."
                );
            }

            buffer.Write(chunk, 0, read);
        }

        await StoreAsync(blobName, buffer.ToArray(), cancellationToken);
        return Result.Success();
    }

    public async Task<Result<LocalMediaFile>> GetAsync(
        string blobName,
        Func<string, string?> query,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(query);

        if (Check(blobName, Read, query) is { } refused)
        {
            return refused;
        }

        byte[]? bytes = await LoadAsync(blobName, cancellationToken);
        return bytes is null
            ? Error.NotFound("There is no such file.")
            : new LocalMediaFile(
                bytes,
                query("ct") ?? "application/octet-stream",
                query("fn") ?? string.Empty
            )
            {
                CacheControl = query("cc") ?? MediaReadDefaults.CacheControl,
            };
    }

    public async Task<MediaBlobInfo?> GetInfoAsync(
        string blobName,
        CancellationToken cancellationToken
    )
    {
        CheckName(blobName);
        return await LoadAsync(blobName, cancellationToken) is { } bytes
            ? new MediaBlobInfo(bytes.Length)
            : null;
    }

    public async Task<byte[]> ReadHeadAsync(
        string blobName,
        int count,
        CancellationToken cancellationToken
    )
    {
        CheckName(blobName);
        byte[] bytes = await LoadAsync(blobName, cancellationToken)
            ?? throw new FileNotFoundException(
                "There is no such file.",
                blobName
            );
        return bytes[..Math.Min(count, bytes.Length)];
    }

    public Task<bool> DeleteAsync(
        string blobName,
        CancellationToken cancellationToken
    )
    {
        CheckName(blobName);
        return RemoveAsync(blobName, cancellationToken);
    }

    public abstract Task DeletePrefixAsync(
        string prefix,
        CancellationToken cancellationToken
    );

    public abstract IAsyncEnumerable<MediaBlobEntry> ListAsync(
        string prefix,
        CancellationToken cancellationToken
    );

    protected abstract Task StoreAsync(
        string blobName,
        byte[] bytes,
        CancellationToken cancellationToken
    );

    protected abstract Task<byte[]?> LoadAsync(
        string blobName,
        CancellationToken cancellationToken
    );

    protected abstract Task<bool> RemoveAsync(
        string blobName,
        CancellationToken cancellationToken
    );

    // Every name reaching a store was made by NoteMedia.BlobName; anything else
    // is a bug and must not touch the disk.
    protected static void CheckName(string blobName)
    {
        if (!MediaBlobNames.IsValid(blobName))
        {
            throw new ArgumentException(
                "Not a media blob name.",
                nameof(blobName)
            );
        }
    }

    // The same prefix check for the prefix delete: `<vessel>/<note>/` or
    // `<vessel>/posts/<post>/`.
    protected static void CheckPrefix(string prefix)
    {
        if (!MediaBlobNames.IsValidPrefix(prefix))
        {
            throw new ArgumentException(
                "Not a media blob prefix.",
                nameof(prefix)
            );
        }
    }

    private string Link(
        string blobName,
        string verb,
        DateTimeOffset expires,
        string contentType,
        string fileName,
        string? cacheControl = null
    )
    {
        long seconds = expires.ToUnixTimeSeconds();
        string signature = Sign(
            blobName,
            verb,
            seconds,
            contentType,
            fileName,
            cacheControl ?? string.Empty
        );
        return $"/api/{ILocalMediaEndpoint.Route}/{blobName}?sp={verb}&se={seconds.ToString(CultureInfo.InvariantCulture)}"
            + $"&ct={Uri.EscapeDataString(contentType)}&fn={Uri.EscapeDataString(fileName)}"
            + (
                cacheControl is null
                    ? string.Empty
                    : $"&cc={Uri.EscapeDataString(cacheControl)}"
            )
            + $"&sig={Uri.EscapeDataString(signature)}";
    }

    // Forbidden for anything wrong with the link, and it says nothing of which
    // part, as Azure doesn't.
    private Error? Check(
        string blobName,
        string verb,
        Func<string, string?> query
    )
    {
        if (
            !MediaBlobNames.IsValid(blobName)
            || query("sp") != verb
            || !long.TryParse(
                query("se"),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out long seconds
            )
            || timeProvider.GetUtcNow().ToUnixTimeSeconds() >= seconds
            || query("sig") is not { } given
        )
        {
            return Error.Forbidden("The link is not valid.");
        }

        string expected = Sign(
            blobName,
            verb,
            seconds,
            query("ct") ?? string.Empty,
            query("fn") ?? string.Empty,
            query("cc") ?? string.Empty
        );
        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(given),
            Encoding.UTF8.GetBytes(expected)
        )
            ? null
            : Error.Forbidden("The link is not valid.");
    }

    private string Sign(
        string blobName,
        string verb,
        long seconds,
        string contentType,
        string fileName,
        string cacheControl
    )
    {
        string text = string.Join(
            '\n',
            verb,
            blobName,
            seconds.ToString(CultureInfo.InvariantCulture),
            contentType,
            fileName,
            cacheControl
        );
        return Convert.ToBase64String(
            HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(text))
        );
    }
}
