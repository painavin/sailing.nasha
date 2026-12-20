/*
 * Module Name
 *
 *      TinyPmTiles.cs
 *
 * Abstract
 *
 *      Tests: the tiny pm tiles helper.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// A test-only PMTiles v3 writer and Mapbox vector tile encoder: a few zoom 11
// tiles of made-up places, so the reader and the lookup are tested without the
// real file.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Mapping.GeoNames;

namespace NashaLib.Tests;

internal sealed record FakePlace(
    long Id,
    double Latitude,
    double Longitude,
    string? Country
)
{
    // Also copied into the eight neighbouring tiles, as the border of a real
    // tile is.
    public bool Buffered { get; init; }

    // Written as a string property instead of a number.
    public bool IdAsText { get; init; }

    public string Name { get; init; } = "Fake";

    // Written only when set, so a place with neither reads as "other".
    public string? FeatureClass { get; init; }

    public string? FeatureCode { get; init; }

    public long Population { get; init; }

    // The first-level area name; null writes no property at all.
    public string? Region { get; init; }
}

internal sealed class CountingRangeSource(byte[] data) : IRangeSource
{
    public List<(long Offset, int Length)> Reads { get; } = [];

    public long Bytes => Reads.Sum(read => (long)read.Length);

    public Task<byte[]> ReadAsync(
        long offset,
        int length,
        CancellationToken cancellationToken
    )
    {
        Reads.Add((offset, length));
        int start = (int)Math.Min(offset, data.Length);
        return Task.FromResult(
            data[start..(int)Math.Min(data.Length, offset + length)]
        );
    }
}

internal static class TinyPmTiles
{
    public const int Zoom = 11;

    public static (int X, int Y) TileOf(double latitude, double longitude)
    {
        double world = 1 << Zoom;
        int x = (int)Math.Floor((longitude + 180) / 360 * world);
        int y = (int)
            Math.Floor(
                (1 - (Math.Asinh(Math.Tan(latitude * Math.PI / 180)) / Math.PI))
                    / 2
                    * world
            );
        return (x, y);
    }

    public static byte[] Build(
        IEnumerable<FakePlace> places,
        bool leaves = false,
        byte tileCompression = 2
    )
    {
        Dictionary<(int X, int Y), List<(FakePlace Place, bool Copy)>> byTile =
        [];
        foreach (FakePlace place in places)
        {
            (int tileX, int tileY) = TileOf(place.Latitude, place.Longitude);
            Add(byTile, (tileX, tileY), place, false);
            if (place.Buffered)
            {
                int world = 1 << Zoom;
                foreach (
                    (int dx, int dy) in new[]
                    {
                        (-1, -1),
                        (0, -1),
                        (1, -1),
                        (-1, 0),
                        (1, 0),
                        (-1, 1),
                        (0, 1),
                        (1, 1),
                    }
                )
                {
                    Add(
                        byTile,
                        (((tileX + dx) % world + world) % world, tileY + dy),
                        place,
                        true
                    );
                }
            }
        }

        List<(ulong Id, byte[] Data)> tiles = [];
        foreach (
            (
                (int tileX, int tileY),
                List<(FakePlace Place, bool Copy)> inTile
            ) in byTile.OrderBy(pair =>
                PmTilesReader.TileId(Zoom, pair.Key.X, pair.Key.Y)
            )
        )
        {
            tiles.Add(
                (
                    PmTilesReader.TileId(Zoom, tileX, tileY),
                    Compress(
                        EncodeTile(
                            tileX,
                            tileY,
                            inTile.Select(item => item.Place)
                        ),
                        tileCompression
                    )
                )
            );
        }

        using MemoryStream tileData = new();
        List<(ulong TileId, long Offset, int Length, uint Run)> entries = [];
        foreach ((ulong id, byte[] data) in tiles)
        {
            entries.Add((id, tileData.Length, data.Length, 1));
            tileData.Write(data);
        }

        byte[] root;
        byte[] leafBytes = [];
        if (leaves)
        {
            // Each tile gets its own leaf directory, so every lookup goes root,
            // leaf, tile.
            using MemoryStream leafStream = new();
            List<(
                ulong TileId,
                long Offset,
                int Length,
                uint Run
            )> rootEntries = [];
            foreach (
                (
                    ulong TileId,
                    long Offset,
                    int Length,
                    uint Run
                ) entry in entries
            )
            {
                byte[] leaf = Gzip(Directory([entry]));
                rootEntries.Add(
                    (entry.TileId, leafStream.Length, leaf.Length, 0)
                );
                leafStream.Write(leaf);
            }

            root = Gzip(Directory(rootEntries));
            leafBytes = leafStream.ToArray();
        }
        else
        {
            root = Gzip(Directory(entries));
        }

        byte[] header = new byte[PmTilesReader.HeaderLength];
        Encoding.ASCII.GetBytes("PMTiles").CopyTo(header, 0);
        header[7] = 3;
        long rootOffset = PmTilesReader.HeaderLength;
        long leafOffset = rootOffset + root.Length;
        long dataOffset = leafOffset + leafBytes.Length;
        foreach (
            (int position, long value) in new[]
            {
                (8, rootOffset),
                (16, root.Length),
                (40, leafOffset),
                (48, leafBytes.Length),
                (56, dataOffset),
                (64, tileData.Length),
            }
        )
        {
            BitConverter.GetBytes(value).CopyTo(header, position);
        }

        header[97] = 2;
        header[98] = tileCompression;
        header[99] = 1;
        header[100] = Zoom;
        header[101] = Zoom;
        return [.. header, .. root, .. leafBytes, .. tileData.ToArray()];
    }

    public static byte[] EncodeTile(
        int tileX,
        int tileY,
        IEnumerable<FakePlace> places,
        string layer = "places"
    )
    {
        List<FakePlace> list = [.. places];
        string[] keys =
        [
            "id",
            "name",
            "class",
            "code",
            "country",
            "population",
            "region",
        ];
        List<byte[]> values = [];
        int ValueIndex(byte[] encoded)
        {
            int found = values.FindIndex(existing =>
                existing.AsSpan().SequenceEqual(encoded)
            );
            if (found >= 0)
            {
                return found;
            }

            values.Add(encoded);
            return values.Count - 1;
        }

        List<byte[]> features = [];
        foreach (FakePlace place in list)
        {
            List<ulong> tags =
            [
                0,
                (ulong)ValueIndex(
                    place.IdAsText
                        ? Field(1, Text(place.Id.ToString()))
                        : [.. Varint(4 << 3 | 0), .. Varint((ulong)place.Id)]
                ),
            ];
            tags.AddRange([1, (ulong)ValueIndex(Field(1, Text(place.Name)))]);
            tags.AddRange([
                4,
                (ulong)ValueIndex(
                    Field(1, Text(place.Country ?? string.Empty))
                ),
            ]);
            if (place.FeatureClass is not null)
            {
                tags.AddRange([
                    2,
                    (ulong)ValueIndex(Field(1, Text(place.FeatureClass))),
                ]);
            }

            if (place.FeatureCode is not null)
            {
                tags.AddRange([
                    3,
                    (ulong)ValueIndex(Field(1, Text(place.FeatureCode))),
                ]);
            }

            tags.AddRange([
                5,
                (ulong)ValueIndex([
                    .. Varint(4 << 3 | 0),
                    .. Varint((ulong)place.Population),
                ]),
            ]);
            if (place.Region is not null)
            {
                tags.AddRange([
                    6,
                    (ulong)ValueIndex(Field(1, Text(place.Region))),
                ]);
            }

            double world = 1 << Zoom;
            long x = (long)
                Math.Round(
                    (((place.Longitude + 180) / 360 * world) - tileX) * 4096
                );
            long y = (long)
                Math.Round(
                    (
                        (
                            (
                                1
                                - (
                                    Math.Asinh(
                                        Math.Tan(place.Latitude * Math.PI / 180)
                                    ) / Math.PI
                                )
                            )
                            / 2
                            * world
                        ) - tileY
                    ) * 4096
                );
            List<byte> feature = [];
            feature.AddRange(Field(2, Packed(tags)));
            feature.AddRange([.. Varint(3 << 3 | 0), 1]);
            feature.AddRange(Field(4, Packed([(1 << 3) | 1, Zig(x), Zig(y)])));
            features.Add([.. feature]);
        }

        List<byte> layerBytes = [];
        layerBytes.AddRange(Field(1, Text(layer)));
        features.ForEach(feature => layerBytes.AddRange(Field(2, feature)));
        keys.ToList().ForEach(key => layerBytes.AddRange(Field(3, Text(key))));
        values.ForEach(value => layerBytes.AddRange(Field(4, value)));
        layerBytes.AddRange([.. Varint(5 << 3 | 0), .. Varint(4096)]);
        layerBytes.AddRange([.. Varint(15 << 3 | 0), 2]);
        List<byte> tile = [];
        tile.AddRange(Field(3, [.. layerBytes]));
        return [.. tile];
    }

    private static void Add(
        Dictionary<(int X, int Y), List<(FakePlace Place, bool Copy)>> byTile,
        (int X, int Y) key,
        FakePlace place,
        bool copy
    )
    {
        if (key.Y < 0 || key.Y >= 1 << Zoom)
        {
            return;
        }

        if (!byTile.TryGetValue(key, out List<(FakePlace, bool)>? list))
        {
            byTile[key] = list = [];
        }

        list.Add((place, copy));
    }

    private static byte[] Directory(
        List<(ulong TileId, long Offset, int Length, uint Run)> entries
    )
    {
        List<byte> bytes = [.. Varint((ulong)entries.Count)];
        ulong last = 0;
        foreach (
            (ulong TileId, long Offset, int Length, uint Run) entry in entries
        )
        {
            bytes.AddRange(Varint(entry.TileId - last));
            last = entry.TileId;
        }

        entries.ForEach(entry => bytes.AddRange(Varint(entry.Run)));
        entries.ForEach(entry => bytes.AddRange(Varint((ulong)entry.Length)));
        for (int entryIdx = 0; entryIdx < entries.Count; entryIdx++)
        {
            bool contiguous =
                entryIdx > 0
                && entries[entryIdx].Run > 0
                && entries[entryIdx].Offset
                    == entries[entryIdx - 1].Offset
                        + entries[entryIdx - 1].Length;
            bytes.AddRange(
                Varint(contiguous ? 0 : (ulong)entries[entryIdx].Offset + 1)
            );
        }

        return [.. bytes];
    }

    private static byte[] Compress(byte[] bytes, byte compression) =>
        compression == 2 ? Gzip(bytes) : bytes;

    private static byte[] Gzip(byte[] bytes)
    {
        using MemoryStream output = new();
        using (
            GZipStream gzip = new(
                output,
                CompressionLevel.SmallestSize,
                leaveOpen: true
            )
        )
        {
            gzip.Write(bytes);
        }

        return output.ToArray();
    }

    private static byte[] Text(string text) => Encoding.UTF8.GetBytes(text);

    private static byte[] Field(int field, byte[] payload) =>
        [
            .. Varint((ulong)((field << 3) | 2)),
            .. Varint((ulong)payload.Length),
            .. payload,
        ];

    private static byte[] Packed(IEnumerable<ulong> numbers) =>
        [.. numbers.SelectMany(Varint)];

    private static ulong Zig(long value) =>
        (ulong)((value << 1) ^ (value >> 63));

    private static byte[] Varint(ulong value)
    {
        List<byte> bytes = [];
        do
        {
            byte part = (byte)(value & 0x7F);
            value >>= 7;
            bytes.Add(value > 0 ? (byte)(part | 0x80) : part);
        } while (value > 0);
        return [.. bytes];
    }
}
