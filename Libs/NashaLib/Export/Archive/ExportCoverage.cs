/*
 * Module Name
 *
 *      ExportCoverage.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 4.1
 *
 * Abstract
 *
 *      The run-time coverage checks: containers that exist against the
 *      catalog, and the before and after counts of a container.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;

namespace NashaLib.Export;

public static class ExportCoverage
{
    // Stops the export when a container exists that the catalog does not
    // list; a listed container that is not there is a warning in the lines.
    public static async Task<
        Result<IReadOnlyList<string>>
    > CheckContainersAsync(
        IExportContainerDiscovery discovery,
        CancellationToken cancellationToken
    )
    {
        IReadOnlyList<string> cosmos =
            await discovery.ListCosmosContainersAsync(cancellationToken);
        IReadOnlyList<string> blobs = await discovery.ListBlobContainersAsync(
            cancellationToken
        );
        List<string> unknown = [];
        List<string> warnings = [];
        Check(CatalogStore.Cosmos, "Cosmos", cosmos, unknown, warnings);
        Check(CatalogStore.Blob, "blob", blobs, unknown, warnings);
        if (unknown.Count > 0)
        {
            return Error.Conflict(
                $"The export stopped: {string.Join(", ", unknown)} exist and are not in ExportCatalog. Add each as included or excluded with its reason; a quiet skip is how data is lost."
            );
        }

        return Result.Success<IReadOnlyList<string>>(warnings);
    }

    // The counts either side of a read must explain the lines written.
    // Returns the note for "changed during the export", null when nothing
    // changed, or an error when the lines are outside both counts.
    public static Result<string?> Reconcile(
        string container,
        int before,
        int after,
        int written,
        int leftOut
    )
    {
        int total = written + leftOut;
        if (total < Math.Min(before, after) || total > Math.Max(before, after))
        {
            return Error.Conflict(
                $"{container}: {before} documents before the export, {after} after, but {total} were read. The export stopped."
            );
        }

        return Result.Success<string?>(
            before == after
                ? null
                : $"{container}: {before} documents before the export, {after} after, {total} read"
        );
    }

    private static void Check(
        CatalogStore store,
        string label,
        IReadOnlyList<string> existing,
        List<string> unknown,
        List<string> warnings
    )
    {
        foreach (string name in existing)
        {
            if (ExportCatalog.Find(store, name) is null)
            {
                unknown.Add($"{label} container \"{name}\"");
            }
        }

        foreach (string name in ExportCatalog.Included(store))
        {
            if (!existing.Contains(name, StringComparer.Ordinal))
            {
                warnings.Add(
                    $"warning  the {label} container \"{name}\" is in the catalog but does not exist here."
                );
            }
        }
    }
}
