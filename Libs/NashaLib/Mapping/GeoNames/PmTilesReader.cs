/*
 * Module Name
 *
 *      PmTilesReader.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-serving.md section 2
 *      docs/architecture/tracking/gps-fix-processing.md section 4
 *      docs/architecture/mapping/basemap-and-places.md
 *
 * Abstract
 *
 *      Reads tiles from a PMTiles v3 archive by byte range: the 127-byte
 *      header, the root and leaf directories (gzip, varints, Hilbert tile ids),
 *      then the tile. Headers and directories are kept for the life of the
 *      process. Our own because no maintained package reads a private blob by
 *      range with the host's identity.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Concurrent;
using System.IO;
using System.IO.Compression;
using System.Threading;
using System.Threading.Tasks;

namespace NashaLib.Mapping.GeoNames;

public sealed record PmTilesHeader(
    long RootOffset,
    long RootLength,
    long LeafOffset,
    long TileDataOffset,
    byte InternalCompression,
    byte TileCompression,
    byte TileType
);

public readonly record struct PmTilesEntry(
    ulong TileId,
    long Offset,
    int Length,
    uint RunLength
);

public sealed class PmTilesReader(IRangeSource source)
{
    public const int HeaderLength = 127;

    // The spec keeps the header and the root directory inside the first 16 KiB,
    // so one read opens the archive.
    public const int FirstReadLength = 16_384;

    private const int MaxDepth = 4;

    private readonly SemaphoreSlim _opening = new(1, 1);

    private readonly ConcurrentDictionary<long, PmTilesEntry[]> _leaves = new();

    private PmTilesHeader? _header;

    private PmTilesEntry[]? _root;

    public static ulong TileId(int zoom, int x, int y)
    {
        ulong first = 0;
        for (int level = 0; level < zoom; level++)
        {
            first += 1UL << (2 * level);
        }

        long tileX = x;
        long tileY = y;
        ulong hilbert = 0;
        for (long step = (1L << zoom) / 2; step > 0; step /= 2)
        {
            long rx = (tileX & step) > 0 ? 1 : 0;
            long ry = (tileY & step) > 0 ? 1 : 0;
            hilbert += (ulong)step * (ulong)step * (ulong)((3 * rx) ^ ry);
            if (ry == 0)
            {
                if (rx == 1)
                {
                    tileX = step - 1 - tileX;
                    tileY = step - 1 - tileY;
                }

                (tileX, tileY) = (tileY, tileX);
            }
        }

        return first + hilbert;
    }

    // Reads the header and the root directory now (kept for the process), so a
    // first lookup does not pay for them.
    public async Task PrepareAsync(CancellationToken cancellationToken) =>
        _ = await OpenAsync(cancellationToken);

    // The uncompressed tile, or null when the archive has none there.
    public async Task<byte[]?> GetTileAsync(
        int zoom,
        int x,
        int y,
        CancellationToken cancellationToken
    )
    {
        (PmTilesHeader header, PmTilesEntry[] root) = await OpenAsync(
            cancellationToken
        );
        ulong id = TileId(zoom, x, y);
        PmTilesEntry[] directory = root;
        for (int depth = 0; depth < MaxDepth; depth++)
        {
            int found = Find(directory, id);
            if (found < 0)
            {
                return null;
            }

            PmTilesEntry entry = directory[found];
            if (entry.RunLength == 0)
            {
                directory = await LeafAsync(header, entry, cancellationToken);
                continue;
            }

            if (id - entry.TileId >= entry.RunLength)
            {
                return null;
            }

            byte[] tile = await source.ReadAsync(
                header.TileDataOffset + entry.Offset,
                entry.Length,
                cancellationToken
            );
            return tile.Length == entry.Length
                ? Decompress(tile, header.TileCompression)
                : throw new InvalidDataException(
                    "The PMTiles archive ends inside a tile."
                );
        }

        throw new InvalidDataException(
            "The PMTiles directories nest deeper than the format allows."
        );
    }

    // The last entry whose tile id is not above id, or -1.
    private static int Find(PmTilesEntry[] directory, ulong id)
    {
        int low = 0;
        int high = directory.Length - 1;
        int found = -1;
        while (low <= high)
        {
            int middle = low + ((high - low) / 2);
            if (directory[middle].TileId <= id)
            {
                found = middle;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        return found;
    }

    private async Task<(PmTilesHeader Header, PmTilesEntry[] Root)> OpenAsync(
        CancellationToken cancellationToken
    )
    {
        if (_header is { } known && _root is { } knownRoot)
        {
            return (known, knownRoot);
        }

        await _opening.WaitAsync(cancellationToken);
        try
        {
            if (_header is null || _root is null)
            {
                byte[] first = await source.ReadAsync(
                    0,
                    FirstReadLength,
                    cancellationToken
                );
                PmTilesHeader header = ParseHeader(first);
                byte[] rootBytes =
                    header.RootOffset + header.RootLength <= first.Length
                        ? first[
                            (int)header.RootOffset..(int)(
                                header.RootOffset + header.RootLength
                            )
                        ]
                        : await ReadExactAsync(
                            header.RootOffset,
                            header.RootLength,
                            cancellationToken
                        );
                _root = ParseDirectory(
                    Decompress(rootBytes, header.InternalCompression)
                );
                _header = header;
            }

            return (_header, _root);
        }
        finally
        {
            _opening.Release();
        }
    }

    private async Task<PmTilesEntry[]> LeafAsync(
        PmTilesHeader header,
        PmTilesEntry entry,
        CancellationToken cancellationToken
    )
    {
        long offset = header.LeafOffset + entry.Offset;
        if (_leaves.TryGetValue(offset, out PmTilesEntry[]? cached))
        {
            return cached;
        }

        byte[] bytes = await ReadExactAsync(
            offset,
            entry.Length,
            cancellationToken
        );
        PmTilesEntry[] leaf = ParseDirectory(
            Decompress(bytes, header.InternalCompression)
        );
        _leaves[offset] = leaf;
        return leaf;
    }

    private async Task<byte[]> ReadExactAsync(
        long offset,
        long length,
        CancellationToken cancellationToken
    )
    {
        byte[] bytes = await source.ReadAsync(
            offset,
            checked((int)length),
            cancellationToken
        );
        return bytes.Length == length
            ? bytes
            : throw new InvalidDataException(
                "The PMTiles archive ends inside a directory."
            );
    }

    internal static PmTilesHeader ParseHeader(byte[] bytes)
    {
        if (
            bytes.Length < HeaderLength
            || !bytes.AsSpan(0, 7).SequenceEqual("PMTiles"u8)
            || bytes[7] != 3
        )
        {
            throw new InvalidDataException("Not a PMTiles version 3 archive.");
        }

        long Field(int position) =>
            checked((long)BitConverter.ToUInt64(bytes, position));
        return new PmTilesHeader(
            Field(8),
            Field(16),
            Field(40),
            Field(56),
            bytes[97],
            bytes[98],
            bytes[99]
        );
    }

    internal static byte[] Decompress(byte[] bytes, byte compression)
    {
        switch (compression)
        {
            case 1:
                return bytes;
            case 2:
                using (MemoryStream input = new(bytes))
                using (GZipStream gzip = new(input, CompressionMode.Decompress))
                using (MemoryStream output = new())
                {
                    gzip.CopyTo(output);
                    return output.ToArray();
                }

            default:
                throw new InvalidDataException(
                    $"The PMTiles compression {compression} is not supported."
                );
        }
    }

    internal static PmTilesEntry[] ParseDirectory(byte[] bytes)
    {
        int position = 0;
        ulong Next()
        {
            ulong value = 0;
            for (int shift = 0; shift < 70; shift += 7)
            {
                if (position >= bytes.Length)
                {
                    throw new InvalidDataException(
                        "A PMTiles directory ends inside a number."
                    );
                }

                byte part = bytes[position++];
                value |= (ulong)(part & 0x7F) << shift;
                if (part < 0x80)
                {
                    return value;
                }
            }

            throw new InvalidDataException(
                "A PMTiles directory holds a number that is too long."
            );
        }

        ulong count = Next();
        if (count > (ulong)bytes.Length)
        {
            throw new InvalidDataException(
                "A PMTiles directory claims more entries than it has bytes."
            );
        }

        ulong[] ids = new ulong[count];
        uint[] runs = new uint[count];
        int[] lengths = new int[count];
        long[] offsets = new long[count];
        ulong last = 0;
        for (int entryIdx = 0; entryIdx < ids.Length; entryIdx++)
        {
            last += Next();
            ids[entryIdx] = last;
        }

        for (int entryIdx = 0; entryIdx < ids.Length; entryIdx++)
        {
            runs[entryIdx] = checked((uint)Next());
        }

        for (int entryIdx = 0; entryIdx < ids.Length; entryIdx++)
        {
            lengths[entryIdx] = checked((int)Next());
        }

        for (int entryIdx = 0; entryIdx < ids.Length; entryIdx++)
        {
            ulong value = Next();
            offsets[entryIdx] =
                value == 0 && entryIdx > 0
                    ? offsets[entryIdx - 1] + lengths[entryIdx - 1]
                    : checked((long)value - 1);
        }

        PmTilesEntry[] entries = new PmTilesEntry[ids.Length];
        for (int entryIdx = 0; entryIdx < entries.Length; entryIdx++)
        {
            entries[entryIdx] = new PmTilesEntry(
                ids[entryIdx],
                offsets[entryIdx],
                lengths[entryIdx],
                runs[entryIdx]
            );
        }

        return entries;
    }
}
