/*
 * Module Name
 *
 *      ArchivePartNames.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 11
 *
 * Abstract
 *
 *      The parts of an archive and the order they are exported in.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Collections.Generic;

namespace NashaLib.Export;

public static class ArchivePartNames
{
    public const string Documents = "documents";

    public const string Files = "files";

    public const string Settings = "settings";

    // Export only: readable JSON, GPX and Markdown copies.
    public const string People = "people";

    // The order the whole archive is written in; import skips People.
    public static readonly IReadOnlyList<string> ExportOrder =
    [
        Documents,
        Files,
        Settings,
        People,
    ];

    public static readonly IReadOnlyList<string> ImportOrder =
    [
        Documents,
        Files,
        Settings,
    ];
}
