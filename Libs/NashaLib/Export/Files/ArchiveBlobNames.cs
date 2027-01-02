/*
 * Module Name
 *
 *      ArchiveBlobNames.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 12
 *
 * Abstract
 *
 *      The blob-name rule: an empty, "." or ".." segment is refused.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Linq;

namespace NashaLib.Export;

public static class ArchiveBlobNames
{
    // Blobs of this container are named "<vessel>/...": the import rewrites
    // that prefix with --as-vessel.
    public const string VesselPrefixedContainer = "media";

    // Null when safe. Two dots inside a segment ("a..b.jpg") are fine.
    public static string? Unsafe(string name)
    {
        if (name.Length == 0 || name.StartsWith('/') || name.Contains('\\'))
        {
            return "its name is empty, absolute or has a backslash";
        }

        return name.Split('/')
            .Any(part => part.Length == 0 || part is "." or "..")
            ? "its name has an empty, . or .. part"
            : null;
    }
}
