/*
 * Module Name
 *
 *      ImportClassifier.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 7.2
 *
 * Abstract
 *
 *      Classifies an archive document or file against the target: new, same or different.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using NashaLib.Logbook;

namespace NashaLib.Export;

public enum ImportClass
{
    New,
    Same,
    Different,
}

public static class ImportClassifier
{
    // The person fields: owned by the target once a document exists there.
    private static readonly string[] _personFields =
    [
        ReassignPersonRules.AssignedTo,
        ReassignPersonRules.CreatedBy,
        ReassignPersonRules.UpdatedBy,
    ];

    // Same when the canonical JSON of both, without the store's system
    // properties and without the person fields, is equal.
    public static ImportClass Classify(string archiveJson, string? storedJson)
    {
        ArgumentNullException.ThrowIfNull(archiveJson);

        if (storedJson is null)
        {
            return ImportClass.New;
        }

        return string.Equals(
            WithoutPersonFields(archiveJson),
            WithoutPersonFields(storedJson),
            StringComparison.Ordinal
        )
            ? ImportClass.Same
            : ImportClass.Different;
    }

    // --overwrite replaces the rest and keeps the target's person fields.
    public static string KeepTargetPersonFields(
        string archiveJson,
        string storedJson
    )
    {
        ArgumentNullException.ThrowIfNull(archiveJson);
        ArgumentNullException.ThrowIfNull(storedJson);

        JsonObject archived = (JsonObject)JsonNode.Parse(archiveJson)!;
        JsonObject stored = (JsonObject)JsonNode.Parse(storedJson)!;
        foreach ((JsonObject from, JsonObject to) in Holders(stored, archived))
        {
            foreach (string field in _personFields)
            {
                if (from.ContainsKey(field))
                {
                    to[field] = from[field]?.DeepClone();
                }
                else
                {
                    to.Remove(field);
                }
            }
        }

        return ArchiveJson.ForExport(archived.ToJsonString());
    }

    // The document, and its stamp when both have one.
    private static IEnumerable<(JsonObject From, JsonObject To)> Holders(
        JsonObject from,
        JsonObject to
    )
    {
        yield return (from, to);
        if (
            from["stamp"] is JsonObject fromStamp
            && to["stamp"] is JsonObject toStamp
        )
        {
            yield return (fromStamp, toStamp);
        }
    }

    private static string WithoutPersonFields(string json)
    {
        JsonObject document = (JsonObject)JsonNode.Parse(json)!;
        List<JsonObject> holders = [document];
        if (document["stamp"] is JsonObject stamp)
        {
            holders.Add(stamp);
        }

        foreach (JsonObject holder in holders)
        {
            foreach (string field in _personFields)
            {
                holder.Remove(field);
            }
        }

        return ArchiveJson.ForExport(document.ToJsonString());
    }

    // A file is the same when its size and SHA-256 are.
    public static ImportClass Classify(
        ArchiveFileInfo entry,
        long? storedSize,
        string? storedSha256
    )
    {
        ArgumentNullException.ThrowIfNull(entry);

        if (storedSize is null)
        {
            return ImportClass.New;
        }

        return
            storedSize == entry.Size
            && string.Equals(
                storedSha256,
                entry.Sha256,
                StringComparison.OrdinalIgnoreCase
            )
            ? ImportClass.Same
            : ImportClass.Different;
    }
}
