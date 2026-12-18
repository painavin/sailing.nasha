/*
 * Module Name
 *
 *      MvtPointReader.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-serving.md section 2
 *      docs/architecture/tracking/gps-fix-processing.md section 4
 *
 * Abstract
 *
 *      Decodes the Point features of one layer of a Mapbox Vector Tile
 *      (protobuf) into latitude and longitude with the properties the country
 *      lookup needs. Our own: the NTS decoder would bring NetTopologySuite and
 *      protobuf-net 2.4.0 for one layer.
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
using System.Text;

namespace NashaLib.Mapping.GeoNames;

public sealed record GeoNamesPoint(
    long Id,
    double Latitude,
    double Longitude,
    string? Country
)
{
    public string? Name { get; init; }

    public string? FeatureClass { get; init; }

    public string? FeatureCode { get; init; }

    public long Population { get; init; }

    // The first-level administrative area name (admin1), or null when the place
    // has none.
    public string? Region { get; init; }
}

public static class MvtPointReader
{
    private const int DefaultExtent = 4096;

    public static List<GeoNamesPoint> Read(
        byte[] tile,
        string layerName,
        int zoom,
        int tileX,
        int tileY
    )
    {
        ArgumentNullException.ThrowIfNull(tile);

        List<GeoNamesPoint> points = [];
        Cursor cursor = new(tile, 0, tile.Length);
        while (!cursor.AtEnd)
        {
            (int field, int wire) = cursor.Tag();
            if (field == 3 && wire == 2)
            {
                Cursor layer = cursor.Message();
                ReadLayer(layer, layerName, zoom, tileX, tileY, points);
            }
            else
            {
                cursor.Skip(wire);
            }
        }

        return points;
    }

    private static void ReadLayer(
        Cursor layer,
        string wanted,
        int zoom,
        int tileX,
        int tileY,
        List<GeoNamesPoint> points
    )
    {
        string? name = null;
        int extent = DefaultExtent;
        List<string> keys = [];
        List<object> values = [];
        List<Cursor> features = [];
        while (!layer.AtEnd)
        {
            (int field, int wire) = layer.Tag();
            switch (field, wire)
            {
                case (1, 2):
                    name = layer.Text();
                    break;
                case (2, 2):
                    features.Add(layer.Message());
                    break;
                case (3, 2):
                    keys.Add(layer.Text());
                    break;
                case (4, 2):
                    values.Add(ReadValue(layer.Message()));
                    break;
                case (5, 0):
                    extent = checked((int)layer.Varint());
                    break;
                default:
                    layer.Skip(wire);
                    break;
            }
        }

        if (name != wanted || extent <= 0)
        {
            return;
        }

        foreach (Cursor feature in features)
        {
            ReadFeature(
                feature,
                keys,
                values,
                extent,
                zoom,
                tileX,
                tileY,
                points
            );
        }
    }

    private static object ReadValue(Cursor value)
    {
        object result = string.Empty;
        while (!value.AtEnd)
        {
            (int field, int wire) = value.Tag();
            switch (field, wire)
            {
                case (1, 2):
                    result = value.Text();
                    break;
                case (2, 5):
                    result = (double)
                        BitConverter.UInt32BitsToSingle(value.Fixed32());
                    break;
                case (3, 1):
                    result = BitConverter.UInt64BitsToDouble(value.Fixed64());
                    break;
                case (4, 0):
                    result = (long)value.Varint();
                    break;
                case (5, 0):
                    result = checked((long)value.Varint());
                    break;
                case (6, 0):
                    result = Zigzag(value.Varint());
                    break;
                case (7, 0):
                    result = value.Varint() != 0;
                    break;
                default:
                    value.Skip(wire);
                    break;
            }
        }

        return result;
    }

    private static void ReadFeature(
        Cursor feature,
        List<string> keys,
        List<object> values,
        int extent,
        int zoom,
        int tileX,
        int tileY,
        List<GeoNamesPoint> points
    )
    {
        long? featureId = null;
        int type = 0;
        Cursor tags = default;
        Cursor geometry = default;
        while (!feature.AtEnd)
        {
            (int field, int wire) = feature.Tag();
            switch (field, wire)
            {
                case (1, 0):
                    featureId = (long)feature.Varint();
                    break;
                case (2, 2):
                    tags = feature.Message();
                    break;
                case (3, 0):
                    type = (int)feature.Varint();
                    break;
                case (4, 2):
                    geometry = feature.Message();
                    break;
                default:
                    feature.Skip(wire);
                    break;
            }
        }

        if (type != 1)
        {
            return;
        }

        long? id = featureId;
        string? country = null;
        string? placeName = null;
        string? featureClass = null;
        string? featureCode = null;
        string? region = null;
        long population = 0;
        while (!tags.AtEnd)
        {
            ulong key = tags.Varint();
            ulong value = tags.Varint();
            if (key >= (ulong)keys.Count || value >= (ulong)values.Count)
            {
                throw new InvalidDataException(
                    "A vector tile property points past its key or value table."
                );
            }

            switch (keys[(int)key])
            {
                case "id":
                    id = AsNumber(values[(int)value]) ?? id;
                    break;
                case "country":
                    country = values[(int)value] as string;
                    break;
                case "name":
                    placeName = values[(int)value] as string;
                    break;
                case "class":
                    featureClass = values[(int)value] as string;
                    break;
                case "code":
                    featureCode = values[(int)value] as string;
                    break;
                case "region":
                    region = values[(int)value] as string;
                    break;
                case "population":
                    population = AsNumber(values[(int)value]) ?? 0;
                    break;
            }
        }

        long pointId = id
            ?? throw new InvalidDataException(
                "A place in the vector tile has no id."
            );
        long x = 0;
        long y = 0;
        while (!geometry.AtEnd)
        {
            ulong command = geometry.Varint();
            int count = checked((int)(command >> 3));
            ulong kind = command & 7;
            for (int pairIdx = 0; pairIdx < (kind == 7 ? 0 : count); pairIdx++)
            {
                x += Zigzag(geometry.Varint());
                y += Zigzag(geometry.Varint());
                if (kind == 1)
                {
                    points.Add(
                        ToPoint(
                            pointId,
                            country,
                            x,
                            y,
                            extent,
                            zoom,
                            tileX,
                            tileY
                        ) with
                        {
                            Name = placeName,
                            FeatureClass = featureClass,
                            FeatureCode = featureCode,
                            Population = population,
                            Region = string.IsNullOrEmpty(region)
                                ? null
                                : region,
                        }
                    );
                }
            }
        }
    }

    private static long? AsNumber(object value) =>
        value switch
        {
            long number => number,
            double number => (long)number,
            string text
                when long.TryParse(
                    text,
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out long parsed
                ) => parsed,
            _ => null,
        };

    private static GeoNamesPoint ToPoint(
        long id,
        string? country,
        long x,
        long y,
        int extent,
        int zoom,
        int tileX,
        int tileY
    )
    {
        double world = 1L << zoom;
        double longitude =
            (((tileX + ((double)x / extent)) / world) * 360.0) - 180.0;
        double mercator =
            Math.PI * (1 - (2 * (tileY + ((double)y / extent)) / world));
        double latitude = Math.Atan(Math.Sinh(mercator)) * 180.0 / Math.PI;
        return new GeoNamesPoint(id, latitude, longitude, country);
    }

    private static long Zigzag(ulong value) =>
        (long)(value >> 1) ^ -(long)(value & 1);

    private struct Cursor
    {
        private readonly byte[] _bytes;

        private readonly int _end;

        private int _position;

        public Cursor(byte[] bytes, int position, int end)
        {
            _bytes = bytes;
            _position = position;
            _end = end;
        }

        public readonly bool AtEnd => _position >= _end;

        public (int Field, int Wire) Tag()
        {
            ulong tag = Varint();
            return ((int)(tag >> 3), (int)(tag & 7));
        }

        public ulong Varint()
        {
            ulong value = 0;
            for (int shift = 0; shift < 70; shift += 7)
            {
                if (_position >= _end)
                {
                    throw new InvalidDataException(
                        "A vector tile ends inside a number."
                    );
                }

                byte part = _bytes[_position++];
                value |= (ulong)(part & 0x7F) << shift;
                if (part < 0x80)
                {
                    return value;
                }
            }

            throw new InvalidDataException(
                "A vector tile holds a number that is too long."
            );
        }

        public Cursor Message()
        {
            int length = checked((int)Varint());
            if (length < 0 || length > _end - _position)
            {
                throw new InvalidDataException(
                    "A vector tile message runs past its parent."
                );
            }

            Cursor inner = new(_bytes, _position, _position + length);
            _position += length;
            return inner;
        }

        public string Text()
        {
            Cursor inner = Message();
            return Encoding.UTF8.GetString(
                _bytes,
                inner._position,
                inner._end - inner._position
            );
        }

        public uint Fixed32()
        {
            return BitConverter.ToUInt32(_bytes, Take(4));
        }

        public ulong Fixed64() => BitConverter.ToUInt64(_bytes, Take(8));

        public void Skip(int wire)
        {
            switch (wire)
            {
                case 0:
                    Varint();
                    break;
                case 1:
                    Take(8);
                    break;
                case 2:
                    Message();
                    break;
                case 5:
                    Take(4);
                    break;
                default:
                    throw new InvalidDataException(
                        $"A vector tile uses the unsupported wire type {wire}."
                    );
            }
        }

        private int Take(int count)
        {
            if (count > _end - _position)
            {
                throw new InvalidDataException(
                    "A vector tile ends inside a value."
                );
            }

            int start = _position;
            _position += count;
            return start;
        }
    }
}
