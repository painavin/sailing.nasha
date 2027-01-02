/*
 * Module Name
 *
 *      DocumentsExporter.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 4.1
 *      docs/architecture/export/export-and-backups.md section 4.1
 *
 * Abstract
 *
 *      The documents part: every document of the vessel in each Cosmos
 *      container of the catalog, one row each in the archive's documents
 *      table, in batches.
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
using NashaLib.Settings;

namespace NashaLib.Export;

internal sealed class DocumentsExporter(
    IEnumerable<IExportDocumentSource> sources
) : IArchiveExporter
{
    private const int BatchSize = 500;

    public string Name => ArchivePartNames.Documents;

    public async Task<Result> ExportAsync(
        ExportContext context,
        ArchiveManifestBuilder manifest,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(manifest);

        if (context.Archive is null)
        {
            return Error.Validation("The documents part needs an archive.");
        }

        SortedDictionary<string, ArchiveContainerCount> containers = new(
            StringComparer.Ordinal
        );
        int leftOut = 0;
        foreach (
            string container in ExportCatalog.Included(CatalogStore.Cosmos)
        )
        {
            IExportDocumentSource? source = sources.FirstOrDefault(found =>
                found.ContainerName == container
            );
            if (source is null)
            {
                return Error.Validation(
                    $"No document source is registered for the {container} container."
                );
            }

            Result<ContainerResult> done = await ExportContainerAsync(
                context,
                manifest,
                source,
                cancellationToken
            );
            if (done.IsFailure)
            {
                return done.Error;
            }

            containers[container] = done.Value.Count;
            leftOut += done.Value.LeftOut;
        }

        manifest.SetDocuments(
            new ArchiveDocumentsCount(
                containers,
                leftOut == 0
                    ? new Dictionary<string, int>()
                    : new Dictionary<string, int>
                    {
                        [SettingDocuments.DocumentType] = leftOut,
                    }
            )
        );
        return Result.Success();
    }

    private sealed record ContainerResult(
        ArchiveContainerCount Count,
        int LeftOut
    );

    private async Task<Result<ContainerResult>> ExportContainerAsync(
        ExportContext context,
        ArchiveManifestBuilder manifest,
        IExportDocumentSource source,
        CancellationToken cancellationToken
    )
    {
        string container = source.ContainerName;
        int before = await source.CountAsync(
            context.VesselId,
            cancellationToken
        );
        SortedDictionary<string, int> types = new(StringComparer.Ordinal);
        List<ArchiveDocument> batch = [];
        int count = 0;
        int leftOut = 0;
        await foreach (
            ExportDocument document in source.ReadAsync(
                context.VesselId,
                cancellationToken
            )
        )
        {
            // Settings travel in the settings part, validated on import.
            if (IsSettingDocument(container, document))
            {
                leftOut++;
                continue;
            }

            batch.Add(
                new ArchiveDocument(
                    container,
                    context.VesselId,
                    document.Id,
                    document.Type,
                    document.Json
                )
            );
            count++;
            types[document.Type] = types.GetValueOrDefault(document.Type) + 1;
            if (batch.Count >= BatchSize)
            {
                await context.Archive!.AddDocumentsAsync(
                    batch,
                    cancellationToken
                );
                batch = [];
            }
        }

        if (batch.Count > 0)
        {
            await context.Archive!.AddDocumentsAsync(batch, cancellationToken);
        }

        int after = await source.CountAsync(
            context.VesselId,
            cancellationToken
        );
        Result<string?> reconciled = ExportCoverage.Reconcile(
            container,
            before,
            after,
            count,
            leftOut
        );
        if (reconciled.IsFailure)
        {
            return reconciled.Error;
        }

        if (reconciled.Value is { } changed)
        {
            manifest.AddChangedDuringExport(changed);
            await context.Out.WriteLineAsync(
                $"warning  changed during the export: {changed}"
            );
        }

        await ArchiveCensus.WriteAsync(context.Out, container, count, types);
        return new ContainerResult(
            new ArchiveContainerCount(count, types),
            leftOut
        );
    }

    private static bool IsSettingDocument(
        string container,
        ExportDocument document
    ) =>
        container == StorageOptions.LogbookContainer
        && document.Type == SettingDocuments.DocumentType;
}
