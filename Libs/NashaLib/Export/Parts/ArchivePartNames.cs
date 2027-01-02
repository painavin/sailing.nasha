/*
 * Module Name
 *
 *      ArchivePartNames.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 6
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

    public const string Audit = "audit";

    // The order the whole archive is written in.
    public static readonly IReadOnlyList<string> ExportOrder =
    [
        Documents,
        Files,
        Settings,
        Audit,
    ];

    public static readonly IReadOnlyList<string> ImportOrder =
    [
        Documents,
        Files,
        Settings,
        Audit,
    ];
}
