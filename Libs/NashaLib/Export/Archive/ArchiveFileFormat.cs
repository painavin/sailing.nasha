/*
 * Module Name
 *
 *      ArchiveFileFormat.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 4
 *
 * Abstract
 *
 *      The constants of the one-file SQLite archive: names, sizes and limits.
 *
 * Author
 *
 *      Navin Pai
 *
 */
namespace NashaLib.Export;

public static class ArchiveFileFormat
{
    public const string Format = "nasha-archive";

    public const int Version = 1;

    // SQLite application_id: the ASCII bytes "NASH".
    public const int ApplicationId = 0x4E415348;

    public const string FileExtension = ".sqlite";

    // A file being written keeps this suffix until the manifest row is
    // written; verify and import refuse it.
    public const string UnfinishedSuffix = "-unfinished";

    public const string DefaultVessel = "nasha";

    // Under the git-ignored .nasha-data folder.
    public const string ExportsFolderName = "exports";

    // A file is stored in chunks of at most this many bytes.
    public const int ChunkBytes = 512 * 1024;

    // A file's chunks are committed in groups of this many.
    public const int ChunkCommitEvery = 64;

    // An imported audit day is appended in blocks of at most this many lines.
    public const int AuditBlockLines = 1000;

    // Imported audit blobs live under this prefix of the audit container.
    public const string ImportedPrefix = "imported/";
}
