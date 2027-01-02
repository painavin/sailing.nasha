/*
 * Module Name
 *
 *      InventoryCursor.cs
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 5
 *
 * Abstract
 *
 *      The opaque cursor GET inventory hands out for "load more": a base64url
 *      JSON place in the name order, bound to the vessel, view, kind and
 *      search it was issued for. It names a place, never authority: the
 *      vessel and role are checked first on every request.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NashaLib.Common;
using NashaLib.Inventory;

namespace NashaApi.Apis;

public static class InventoryCursor
{
    public const int MaxLength = 1024;

    private sealed record Payload(
        string Vessel,
        string Scope,
        string Name,
        string Id
    );

    public static string Encode(
        string vesselId,
        InventoryScope scope,
        SparePosition position
    )
    {
        ArgumentNullException.ThrowIfNull(position);
        return Base64Url.EncodeToString(
            JsonSerializer.SerializeToUtf8Bytes(
                new Payload(
                    vesselId,
                    scope.ToString(),
                    position.Name,
                    position.Id
                )
            )
        );
    }

    // Anything that isn't a cursor this API issued for this vessel and list is
    // a 400, never an exception.
    public static Result<SparePosition> Decode(
        string cursor,
        string vesselId,
        InventoryScope scope
    )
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

        return
            payload is null
            || !string.Equals(
                payload.Vessel,
                vesselId,
                StringComparison.Ordinal
            )
            || !string.Equals(
                payload.Scope,
                scope.ToString(),
                StringComparison.Ordinal
            )
            || string.IsNullOrEmpty(payload.Name)
            || payload.Name.Length > SpareLimits.MaxName
            || string.IsNullOrEmpty(payload.Id)
            || payload.Id.Length > 100
            ? Invalid()
            : new SparePosition(payload.Name, payload.Id);
    }

    private static Error Invalid() =>
        Error.Validation(
            InventoryRoutes.CursorParameter,
            "The cursor isn't valid for this list. Reload the page."
        );
}

// What a cursor is bound to. The search is compared by a hash of its trimmed,
// lower-case text, so the cursor stays short.
public readonly record struct InventoryScope(
    SpareView View,
    SpareKindFilter Kind,
    string Search
)
{
    public static InventoryScope Of(
        SpareView view,
        SpareKindFilter kind,
        string? query
    )
    {
        string text = query?.Trim().ToLowerInvariant() ?? string.Empty;
        string hash = Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(text))
        )[..16];
        return new InventoryScope(view, kind, hash);
    }

    public override string ToString() => $"{View}|{Kind}|{Search}";
}
