/*
 * Module Name
 *
 *      SegmentCursor.cs
 *
 * Abstract
 *
 *      The opaque cursor the segments answer hands out for "load older": a
 *      base64url JSON position (the oldest segment sent so far, and how many
 *      have been sent), bound to the vessel. It names a place in a list, never
 *      authority: the vessel and the caller's role are checked on every
 *      request, and a forged position only moves the page.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Buffers.Text;
using System.Text.Json;
using NashaLib.Common;

namespace NashaApi.Apis;

public sealed record SegmentPosition(
    DateTimeOffset Start,
    string Id,
    int Loaded
);

public static class SegmentCursor
{
    public const string Parameter = "cursor";

    public const int MaxLength = 512;

    private const int MaxIdLength = 100;

    private sealed record Payload(
        string Vessel,
        long Ticks,
        string Id,
        int Loaded
    );

    public static string Encode(string vesselId, SegmentPosition position)
    {
        ArgumentNullException.ThrowIfNull(position);

        return Base64Url.EncodeToString(
            JsonSerializer.SerializeToUtf8Bytes(
                new Payload(
                    vesselId,
                    position.Start.UtcTicks,
                    position.Id,
                    position.Loaded
                )
            )
        );
    }

    // Anything that isn't a cursor this API issued for this vessel is a 400,
    // never an exception.
    public static Result<SegmentPosition> Decode(string cursor, string vesselId)
    {
        ArgumentNullException.ThrowIfNull(cursor);

        if (cursor.Length is 0 or > MaxLength || !Base64Url.IsValid(cursor))
        {
            return Invalid();
        }

        Payload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<Payload>(
                Base64Url.DecodeFromChars(cursor)
            );
        }
        catch (Exception exception)
            when (exception
                    is JsonException
                        or FormatException
                        or NotSupportedException
            )
        {
            return Invalid();
        }

        if (
            payload is null
            || !string.Equals(
                payload.Vessel,
                vesselId,
                StringComparison.Ordinal
            )
            || payload.Ticks < DateTime.MinValue.Ticks
            || payload.Ticks > DateTime.MaxValue.Ticks
            || payload.Loaded < 0
            || string.IsNullOrEmpty(payload.Id)
            || payload.Id.Length > MaxIdLength
        )
        {
            return Invalid();
        }

        return new SegmentPosition(
            new DateTimeOffset(payload.Ticks, TimeSpan.Zero),
            payload.Id,
            payload.Loaded
        );
    }

    private static Error Invalid() =>
        Error.Validation(
            Parameter,
            "The cursor isn't valid for this list. Reload the page."
        );
}
