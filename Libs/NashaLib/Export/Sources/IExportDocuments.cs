/*
 * Module Name
 *
 *      IExportDocuments.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 12
 *
 * Abstract
 *
 *      Reading and writing the documents of a container, whichever store holds them.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace NashaLib.Export;

// Json is the document as stored with the store's system properties removed
// (_rid, _self, _etag, _ts, _attachments), keys in a fixed order.
public sealed record ExportDocument(string Id, string Type, string Json);

// One per container (Cosmos, SQLite and memory implement it).
public interface IExportDocumentSource
{
    string ContainerName { get; }

    Task<int> CountAsync(string vesselId, CancellationToken cancellationToken);

    // Pages of ExportOptions.ReadPageSize, within
    // ExportOptions.MaxRequestUnitsPerSecond; a 429 waits and continues.
    IAsyncEnumerable<ExportDocument> ReadAsync(
        string vesselId,
        CancellationToken cancellationToken
    );
}

public interface IImportDocumentTarget
{
    string ContainerName { get; }

    Task<ExportDocument?> FindAsync(
        string vesselId,
        string id,
        CancellationToken cancellationToken
    );

    // Upserts by id, in batches of ExportOptions.WriteBatchSize.
    Task WriteAsync(
        string vesselId,
        IReadOnlyList<ExportDocument> documents,
        CancellationToken cancellationToken
    );
}

// Run-time discovery for the coverage check: the containers that really
// exist, so one missing from the ExportCatalog stops the export.
public interface IExportContainerDiscovery
{
    Task<IReadOnlyList<string>> ListCosmosContainersAsync(
        CancellationToken cancellationToken
    );

    Task<IReadOnlyList<string>> ListBlobContainersAsync(
        CancellationToken cancellationToken
    );
}
