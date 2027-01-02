/*
 * Module Name
 *
 *      AuditImportNames.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 9.2
 *
 * Abstract
 *
 *      Where imported audit entries live in the `audit` container, and which
 *      source names may be part of that path.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Globalization;
using System.Linq;
using NashaLib.Export;

namespace NashaLib.Common;

internal static class AuditImportNames
{
    public const int MaxSourceLength = 64;

    // A source name becomes a path segment, so it may not climb or split it.
    public static void EnsureSafeSource(string source)
    {
        if (
            string.IsNullOrWhiteSpace(source)
            || source is "." or ".."
            || source.Length > MaxSourceLength
            || source.Any(character =>
                character is '/' or '\\'
                || char.IsControl(character)
                || char.GetUnicodeCategory(character)
                    is UnicodeCategory.Format
                        or UnicodeCategory.LineSeparator
                        or UnicodeCategory.ParagraphSeparator
            )
        )
        {
            throw new ArgumentException(
                "The import source name is empty or not usable in a blob path.",
                nameof(source)
            );
        }
    }

    public static string Prefix(string source, string vesselId)
    {
        EnsureSafeSource(source);
        return $"{ArchiveFileFormat.ImportedPrefix}{source}/{vesselId}/";
    }

    // imported/<source>/<vessel>/yyyy/MM/dd.jsonl, then dd.1.jsonl...
    public static string BlobName(
        string source,
        string vesselId,
        DateTimeOffset at,
        int part = 0
    )
    {
        DateTimeOffset day = at.ToUniversalTime();
        return part == 0
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"{Prefix(source, vesselId)}{day:yyyy'/'MM'/'dd}.jsonl"
            )
            : string.Create(
                CultureInfo.InvariantCulture,
                $"{Prefix(source, vesselId)}{day:yyyy'/'MM'/'dd}.{part}.jsonl"
            );
    }
}
