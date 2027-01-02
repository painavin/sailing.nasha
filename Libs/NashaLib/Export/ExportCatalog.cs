/*
 * Module Name
 *
 *      ExportCatalog.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 1
 *
 * Abstract
 *
 *      Every container the app has, included in the archive or excluded with its reason.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;

namespace NashaLib.Export;

public enum CatalogStore
{
    Cosmos,
    Blob,
    Queue,
}

public sealed record ExportCatalogEntry(
    CatalogStore Store,
    string Name,
    bool Included,
    // Why it is excluded; null when included.
    string? Reason
);

// A test reads Infra/modules/cosmos.bicep and storage.bicep and fails when a
// container is declared there and not listed here; at run time a container
// that exists and is not listed stops the export.
public static class ExportCatalog
{
    public static readonly IReadOnlyList<ExportCatalogEntry> Entries =
    [
        new(CatalogStore.Cosmos, "logbook", true, null),
        new(CatalogStore.Cosmos, "content", true, null),
        new(CatalogStore.Cosmos, "readings", true, null),
        new(CatalogStore.Cosmos, "telemetry", true, null),
        new(
            CatalogStore.Cosmos,
            "audit",
            false,
            "a copy of the audit blobs for searching; `NashaApp audit reindex` makes it again"
        ),
        new(CatalogStore.Blob, "media", true, null),
        new(CatalogStore.Blob, "raw", true, null),
        new(CatalogStore.Blob, "site", true, null),
        new(
            CatalogStore.Blob,
            "audit",
            false,
            "append-only log written only by the site's code; exported as entries by the audit part, never as files"
        ),
        new(
            CatalogStore.Blob,
            "basemap",
            false,
            "public map data downloaded from OpenStreetMap and GeoNames; made again by the basemap runbook"
        ),
        new(
            CatalogStore.Blob,
            "app-package",
            false,
            "the deployment package; scripts/publish.sh makes it again"
        ),
        new(
            CatalogStore.Blob,
            "azure-webjobs-hosts",
            false,
            "created by the Functions host (locks and timer state), not by us; not in the Bicep"
        ),
        new(
            CatalogStore.Blob,
            "azure-webjobs-secrets",
            false,
            "created by the Functions host (host keys), not by us; never exported; not in the Bicep"
        ),
        new(CatalogStore.Queue, "process-requests", false, "transient queue"),
        new(
            CatalogStore.Queue,
            "process-requests-poison",
            false,
            "transient queue"
        ),
    ];

    public static ExportCatalogEntry? Find(CatalogStore store, string name) =>
        Entries.FirstOrDefault(entry =>
            entry.Store == store
            && string.Equals(entry.Name, name, StringComparison.Ordinal)
        );

    public static IEnumerable<string> Included(CatalogStore store) =>
        Entries
            .Where(entry => entry.Store == store && entry.Included)
            .Select(entry => entry.Name);
}
