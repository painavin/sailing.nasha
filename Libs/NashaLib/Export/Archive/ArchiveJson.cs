/*
 * Module Name
 *
 *      ArchiveJson.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 4
 *
 * Abstract
 *
 *      Canonical JSON (fixed key order, no extra whitespace) and SHA-256 hex,
 *      so an export and a comparison of documents agree byte for byte.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NashaLib.Export;

public static class ArchiveJson
{
    // manifest.json and files-index.json: camelCase, ISO 8601 dates, 2-space
    // indentation, LF, a trailing newline added by the writer. Never change
    // it: two exports of unchanged data must be byte-identical.
    public static readonly JsonSerializerOptions Options = new(
        JsonSerializerDefaults.Web
    )
    {
        WriteIndented = true,
        NewLine = "\n",
    };

    // Cosmos system properties, removed from every exported document.
    public static readonly IReadOnlyList<string> SystemProperties =
    [
        "_rid",
        "_self",
        "_etag",
        "_ts",
        "_attachments",
    ];

    // Object keys in ordinal order at every level; arrays keep their order;
    // numbers and strings are kept as parsed.
    public static string Canonical(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        JsonNode? node = JsonNode.Parse(json);
        return Sort(node)?.ToJsonString() ?? "null";
    }

    // Canonical, with the system properties removed from the top level.
    public static string ForExport(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        if (JsonNode.Parse(json) is JsonObject document)
        {
            foreach (string property in SystemProperties)
            {
                document.Remove(property);
            }

            return Canonical(document.ToJsonString());
        }

        return Canonical(json);
    }

    public static string Sha256Hex(byte[] bytes) =>
        Convert.ToHexStringLower(SHA256.HashData(bytes));

    public static string Sha256Hex(Stream stream) =>
        Convert.ToHexStringLower(SHA256.HashData(stream));

    private static JsonNode? Sort(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                JsonObject sorted = new();
                foreach (
                    KeyValuePair<string, JsonNode?> property in obj.OrderBy(
                        pair => pair.Key,
                        StringComparer.Ordinal
                    )
                )
                {
                    sorted[property.Key] = Sort(property.Value?.DeepClone());
                }

                return sorted;
            case JsonArray array:
                JsonArray copy = new();
                foreach (JsonNode? item in array)
                {
                    copy.Add(Sort(item?.DeepClone()));
                }

                return copy;
            default:
                return node?.DeepClone();
        }
    }
}
