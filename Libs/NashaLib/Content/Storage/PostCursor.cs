/*
 * Module Name
 *
 *      PostCursor.cs
 *
 * Reference
 *
 *      docs/architecture/content/post-storage.md section 4
 *
 * Abstract
 *
 *      The opaque page cursor: where the last post of a page sorted (its sortAt
 *      and postId). A keyset, so a post made or published meanwhile never
 *      shifts a page. Unsigned: the filters are in every query.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NashaLib.Content;

public sealed record PostCursor(DateTimeOffset SortAt, string PostId)
{
    private const int Version = 1;

    public string Build()
    {
        JsonObject json = new()
        {
            ["v"] = Version,
            ["t"] = SortAt.ToUnixTimeMilliseconds(),
            ["p"] = PostId,
        };
        return Convert
            .ToBase64String(Encoding.UTF8.GetBytes(json.ToJsonString()))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    // False for anything this code did not build; the API answers 400 on
    // `cursor`.
    public static bool TryRead(string? text, out PostCursor? cursor)
    {
        cursor = null;
        if (string.IsNullOrEmpty(text) || text.Length > 200)
        {
            return false;
        }

        try
        {
            string padded = text.Replace('-', '+').Replace('_', '/');
            padded = padded.PadRight(
                padded.Length + ((4 - (padded.Length % 4)) % 4),
                '='
            );
            JsonObject? json =
                JsonNode.Parse(Convert.FromBase64String(padded)) as JsonObject;
            if (
                json?["v"]?.GetValue<int>() != Version
                || json["t"]?.GetValue<long>() is not long milliseconds
                || json["p"]?.GetValue<string>() is not { Length: > 0 } postId
            )
            {
                return false;
            }

            cursor = new PostCursor(
                DateTimeOffset.FromUnixTimeMilliseconds(milliseconds),
                postId
            );
            return true;
        }
        catch (Exception unreadable)
            when (unreadable
                    is FormatException
                        or JsonException
                        or InvalidOperationException
                        or ArgumentOutOfRangeException
            )
        {
            return false;
        }
    }
}
