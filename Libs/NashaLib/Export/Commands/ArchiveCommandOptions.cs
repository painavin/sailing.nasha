/*
 * Module Name
 *
 *      ArchiveCommandOptions.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 6
 *
 * Abstract
 *
 *      The options of the export, verify and reassign-people verbs (the import's are in ImportCommands.cs).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using NashaLib.Common;

namespace NashaLib.Export;

public sealed record ExportCommandOptions
{
    // settings, documents, files or audit; null means the whole archive.
    public string? Part { get; init; }

    public string? Out { get; init; }

    // Settings only: write the catalog defaults.
    public bool Template { get; init; }

    public NashaEnvironment Environment { get; init; }
}

public sealed record VerifyCommandOptions
{
    public required string File { get; init; }
}

public sealed record ReassignPeopleOptions
{
    public required string MapFile { get; init; }

    public bool Apply { get; init; }

    public NashaEnvironment Environment { get; init; }
}
