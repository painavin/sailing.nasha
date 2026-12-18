/*
 * Module Name
 *
 *      RangeSource.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-serving.md section 2
 *      docs/architecture/tracking/gps-fix-processing.md section 4
 *
 * Abstract
 *
 *      Reads a byte range of one file, from the local disk or from the chosen
 *      geonames-yyyymmdd.pmtiles in the basemap container. The PMTiles reader
 *      sits on this, so it never downloads the whole file.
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
using Microsoft.Win32.SafeHandles;

namespace NashaLib.Mapping.GeoNames;

public interface IRangeSource
{
    // Up to length bytes from offset; fewer when the file ends first, none past
    // its end.
    Task<byte[]> ReadAsync(
        long offset,
        int length,
        CancellationToken cancellationToken
    );
}

public sealed class LocalRangeSource(string path) : IRangeSource
{
    public async Task<byte[]> ReadAsync(
        long offset,
        int length,
        CancellationToken cancellationToken
    )
    {
        using SafeFileHandle handle = File.OpenHandle(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            FileOptions.Asynchronous
        );
        byte[] buffer = new byte[
            (int)
                Math.Max(
                    0,
                    Math.Min(length, RandomAccess.GetLength(handle) - offset)
                )
        ];
        int total = 0;
        while (total < buffer.Length)
        {
            int read = await RandomAccess.ReadAsync(
                handle,
                buffer.AsMemory(total),
                offset + total,
                cancellationToken
            );
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        return total == buffer.Length ? buffer : buffer[..total];
    }
}

public sealed class BlobRangeSource(
    BlobContainerClient container,
    string blobName
) : IRangeSource
{
    public async Task<byte[]> ReadAsync(
        long offset,
        int length,
        CancellationToken cancellationToken
    )
    {
        BlobClient blob = container.GetBlobClient(blobName);
        try
        {
            Response<BlobDownloadResult> result =
                await blob.DownloadContentAsync(
                    new BlobDownloadOptions
                    {
                        Range = new HttpRange(offset, length),
                    },
                    cancellationToken
                );
            return result.Value.Content.ToArray();
        }
        catch (RequestFailedException exception) when (exception.Status == 416)
        {
            return [];
        }
    }
}
