/*
 * Module Name
 *
 *      ExportOptions.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 9
 *
 * Abstract
 *
 *      The export's fixed numbers (no flags): read rate, page and batch sizes.
 *
 * Author
 *
 *      Navin Pai
 *
 */
namespace NashaLib.Export;

public static class ExportOptions
{
    // 25 percent of the database's shared 1000 RU/s.
    public const int MaxRequestUnitsPerSecond = 250;

    public const int ReadPageSize = 100;

    public const int WriteBatchSize = 100;

    // Different documents listed in a dry-run report; the count is exact.
    public const int MaxListedDifferences = 50;

    // The import refuses a file larger than this before it uploads any.
    public const long MaxImportFileBytes = 1L << 30;
}
