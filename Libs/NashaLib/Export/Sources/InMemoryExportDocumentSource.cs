/*
 * Module Name
 *
 *      InMemoryExportDocumentSource.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 4
 *
 * Abstract
 *
 *      Local with the memory provider (a fresh process, so nothing is in it)
 *      and the test double: documents added by hand.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace NashaLib.Export;

public sealed class InMemoryExportDocumentSource(string containerName)
    : IExportDocumentSource
{
    private readonly Dictionary<string, List<ExportDocument>> _byVessel = [];

    public string ContainerName => containerName;

    // Called by a test while the export runs, to see a change mid-run.
    public Action<string>? OnRead { get; set; }

    public void Add(string vesselId, string json)
    {
        if (!_byVessel.TryGetValue(vesselId, out List<ExportDocument>? list))
        {
            list = [];
            _byVessel[vesselId] = list;
        }

        list.Add(ExportDocuments.From(json));
    }

    public Task<int> CountAsync(
        string vesselId,
        CancellationToken cancellationToken
    ) => Task.FromResult(Of(vesselId).Count);

    public async IAsyncEnumerable<ExportDocument> ReadAsync(
        string vesselId,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        OnRead?.Invoke(vesselId);
        foreach (ExportDocument document in Of(vesselId).ToList())
        {
            yield return document;
        }

        await Task.CompletedTask;
    }

    private List<ExportDocument> Of(string vesselId) =>
        _byVessel.TryGetValue(vesselId, out List<ExportDocument>? list)
            ? list
            : [];
}
