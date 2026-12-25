/*
 * Module Name
 *
 *      ExportDocuments.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 4
 *
 * Abstract
 *
 *      Turns a stored document into an ExportDocument: system properties
 *      removed, keys in a fixed order.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Text.Json.Nodes;

namespace NashaLib.Export;

internal static class ExportDocuments
{
    // The census key of a document with no `type`.
    public const string NoType = "(none)";

    public static ExportDocument From(JsonObject document) =>
        From(document.ToJsonString());

    public static ExportDocument From(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        JsonObject document =
            JsonNode.Parse(json) as JsonObject
            ?? throw new FormatException("A stored document is not an object.");
        string id = (string?)document["id"]
            ?? throw new FormatException("A stored document has no id.");
        string type = (string?)document["type"] ?? NoType;
        return new ExportDocument(id, type, ArchiveJson.ForExport(json));
    }
}
