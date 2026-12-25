/*
 * Module Name
 *
 *      ImportClassifier.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 5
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

namespace NashaLib.Export;

public enum ImportClass
{
    New,
    Same,
    Different,
}

public static class ImportClassifier
{
    // Same when the canonical JSON of both, without the store's system
    // properties, is equal.
    public static ImportClass Classify(string archiveJson, string? storedJson)
    {
        ArgumentNullException.ThrowIfNull(archiveJson);

        if (storedJson is null)
        {
            return ImportClass.New;
        }

        return string.Equals(
            ArchiveJson.ForExport(archiveJson),
            ArchiveJson.ForExport(storedJson),
            StringComparison.Ordinal
        )
            ? ImportClass.Same
            : ImportClass.Different;
    }

    // A file is the same when its size and SHA-256 are.
    public static ImportClass Classify(
        FilesIndexEntry entry,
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
