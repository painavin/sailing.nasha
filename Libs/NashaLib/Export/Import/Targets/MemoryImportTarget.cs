/*
 * Module Name
 *
 *      MemoryImportTarget.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 12
 *
 * Abstract
 *
 *      A document target that keeps its documents in memory: the test double, and Local with the Memory provider.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace NashaLib.Export;

public sealed class MemoryImportTarget(string containerName)
    : IImportDocumentTarget
{
    private readonly ConcurrentDictionary<
        (string, string),
        ExportDocument
    > _documents = new();

    public string ContainerName { get; } = containerName;

    public int Count => _documents.Count;

    public Task<ExportDocument?> FindAsync(
        string vesselId,
        string id,
        CancellationToken cancellationToken
    ) =>
        Task.FromResult(
            _documents.TryGetValue((vesselId, id), out ExportDocument? found)
                ? found
                : null
        );

    public Task WriteAsync(
        string vesselId,
        IReadOnlyList<ExportDocument> documents,
        CancellationToken cancellationToken
    )
    {
        foreach (ExportDocument document in documents)
        {
            _documents[(vesselId, document.Id)] = document;
        }

        return Task.CompletedTask;
    }
}
