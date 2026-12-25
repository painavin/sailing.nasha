/*
 * Module Name
 *
 *      ArchiveFormat.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 4
 *
 * Abstract
 *
 *      The names and constants of an export archive: the folder layout and the format version.
 *
 * Author
 *
 *      Navin Pai
 *
 */
namespace NashaLib.Export;

public static class ArchiveFormat
{
    public const string Format = "nasha-export";

    public const int Version = 1;

    public const string ManifestFile = "manifest.json";

    public const string ReadmeFile = "README.txt";

    public const string DataFolder = "data";

    public const string FilesFolder = "files";

    public const string FilesIndexFile = "files-index.json";

    public const string SettingsFile = "settings.json";

    public const string PeopleFolder = "people";

    // An export that failed keeps its folder under this name; it has no
    // manifest, so verify and import refuse it.
    public const string UnfinishedSuffix = "-unfinished";

    // The real boat's vessel id. The simulated vessel is not exported.
    public const string DefaultVessel = "nasha";

    // Under the git-ignored .nasha-data folder.
    public const string ExportsFolderName = "exports";

    // Blob containers whose names start with "<vessel>/" (the import rewrites
    // that prefix with --as-vessel).
    public const string VesselPrefixedBlobContainer = "media";

    public static string DataFile(string container) =>
        $"{DataFolder}/{container}.ndjson";

    public static string FilePath(string container, string blobName) =>
        $"{FilesFolder}/{container}/{blobName}";
}
