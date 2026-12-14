/*
 * Module Name
 *
 *      RangeSource.cs
 *
 * Abstract
 *
 *      Reads a byte range of one file, from the local disk or from the newest geonames-*.pmtiles in the basemap container (#90, #111).
 *      The PMTiles reader sits on this, so it never downloads the whole file.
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
using Azure.Storage.Blobs.Specialized;

using Microsoft.Win32.SafeHandles;

namespace NashaLib.Mapping.GeoNames;

public interface IRangeSource
{
    // Up to length bytes from offset; fewer when the file ends first, none past its end.
    Task<byte[]> ReadAsync(long offset, int length, CancellationToken cancellationToken);
}

public sealed class LocalRangeSource(string path) : IRangeSource
{
    public async Task<byte[]> ReadAsync(long offset, int length, CancellationToken cancellationToken)
    {
        using SafeFileHandle handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.Asynchronous);
        byte[] buffer = new byte[(int)Math.Max(0, Math.Min(length, RandomAccess.GetLength(handle) - offset))];
        int total = 0;
        while (total < buffer.Length)
        {
            int read = await RandomAccess.ReadAsync(handle, buffer.AsMemory(total), offset + total, cancellationToken);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        return total == buffer.Length ? buffer : buffer[..total];
    }
}

public sealed class BlobRangeSource(BlobContainerClient container) : IRangeSource
{
    public const string Prefix = "geonames-";

    public const string Suffix = ".pmtiles";

    private string? _name;

    public async Task<byte[]> ReadAsync(long offset, int length, CancellationToken cancellationToken)
    {
        BlobBaseClient blob = container.GetBlobBaseClient(await NewestNameAsync(cancellationToken));
        try
        {
            Response<BlobDownloadResult> result = await blob.DownloadContentAsync(new BlobDownloadOptions { Range = new HttpRange(offset, length) }, cancellationToken);
            return result.Value.Content.ToArray();
        }
        catch (RequestFailedException exception) when (exception.Status == 416)
        {
            return [];
        }
    }

    // The newest by name (the date is in it), found once per process.
    private async Task<string> NewestNameAsync(CancellationToken cancellationToken)
    {
        if (_name is { } known)
        {
            return known;
        }

        string? newest = null;
        await foreach (BlobItem item in container.GetBlobsAsync(BlobTraits.None, BlobStates.None, Prefix, cancellationToken))
        {
            if (item.Name.EndsWith(Suffix, StringComparison.Ordinal) && !item.Name.Contains('/', StringComparison.Ordinal)
                && (newest is null || string.CompareOrdinal(item.Name, newest) > 0))
            {
                newest = item.Name;
            }
        }

        _name = newest ?? throw new FileNotFoundException($"No {Prefix}*{Suffix} file in the {container.Name} container.");
        return _name;
    }
}
