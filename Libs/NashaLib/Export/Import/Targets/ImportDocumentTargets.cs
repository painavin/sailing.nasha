/*
 * Module Name
 *
 *      ImportDocumentTargets.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 12
 *
 * Abstract
 *
 *      Document targets over each container's own storage seam, shared by Cosmos and SQLite, and the lookup extension.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Content;
using NashaLib.Logbook;
using NashaLib.Readings;
using NashaLib.Tracking;

namespace NashaLib.Export;

// For stores that cannot find a document by its id alone (GPS fixes sit under
// a day), the importer passes the archived document, which tells them where
// to look.
public interface IImportArchivedLookup
{
    Task<ExportDocument?> FindAsync(
        string vesselId,
        ExportDocument archived,
        CancellationToken cancellationToken
    );
}

// The logbook container: the same seam serves Cosmos and SQLite.
internal sealed class LogbookImportTarget(ILogbookDocuments documents)
    : IImportDocumentTarget
{
    public string ContainerName => "logbook";

    public async Task<ExportDocument?> FindAsync(
        string vesselId,
        string id,
        CancellationToken cancellationToken
    )
    {
        StoredDocument? stored = await documents.ReadAsync(
            vesselId,
            id,
            cancellationToken
        );
        return stored is null ? null : ImportTargetJson.From(stored.Body);
    }

    public async Task WriteAsync(
        string vesselId,
        IReadOnlyList<ExportDocument> batch,
        CancellationToken cancellationToken
    )
    {
        foreach (ExportDocument document in batch)
        {
            JsonObject body = ImportTargetJson.Body(document);
            StoredDocument? stored = await documents.ReadAsync(
                vesselId,
                document.Id,
                cancellationToken
            );
            DocumentWrite written = stored is null
                ? await documents.CreateAsync(vesselId, body, cancellationToken)
                : await documents.ReplaceAsync(
                    vesselId,
                    body,
                    stored.ETag,
                    cancellationToken
                );
            ImportTargetJson.Check(
                written.Status == DocumentStatus.Ok,
                ContainerName,
                document.Id,
                written.Status
            );
        }
    }
}

internal sealed class PostImportTarget(IPostDocuments documents)
    : IImportDocumentTarget
{
    public string ContainerName => "content";

    public async Task<ExportDocument?> FindAsync(
        string vesselId,
        string id,
        CancellationToken cancellationToken
    )
    {
        StoredPostDocument? stored = await documents.ReadAsync(
            vesselId,
            id,
            cancellationToken
        );
        return stored is null ? null : ImportTargetJson.From(stored.Body);
    }

    public async Task WriteAsync(
        string vesselId,
        IReadOnlyList<ExportDocument> batch,
        CancellationToken cancellationToken
    )
    {
        foreach (ExportDocument document in batch)
        {
            JsonObject body = ImportTargetJson.Body(document);
            StoredPostDocument? stored = await documents.ReadAsync(
                vesselId,
                document.Id,
                cancellationToken
            );
            PostWriteStatus status = stored is null
                ? await documents.CreateAsync(vesselId, body, cancellationToken)
                : await documents.ReplaceAsync(
                    vesselId,
                    body,
                    stored.Version,
                    cancellationToken
                );
            ImportTargetJson.Check(
                status == PostWriteStatus.Ok,
                ContainerName,
                document.Id,
                status
            );
        }
    }
}

internal sealed class ReadingImportTarget(IReadingDocuments documents)
    : IImportDocumentTarget
{
    public string ContainerName => "readings";

    public async Task<ExportDocument?> FindAsync(
        string vesselId,
        string id,
        CancellationToken cancellationToken
    )
    {
        StoredReadingDocument? stored = await documents.ReadAsync(
            vesselId,
            id,
            cancellationToken
        );
        return stored is null ? null : ImportTargetJson.From(stored.Body);
    }

    public async Task WriteAsync(
        string vesselId,
        IReadOnlyList<ExportDocument> batch,
        CancellationToken cancellationToken
    )
    {
        foreach (ExportDocument document in batch)
        {
            JsonObject body = ImportTargetJson.Body(document);
            StoredReadingDocument? stored = await documents.ReadAsync(
                vesselId,
                document.Id,
                cancellationToken
            );
            ReadingWriteStatus status = stored is null
                ? await documents.CreateAsync(vesselId, body, cancellationToken)
                : await documents.ReplaceAsync(
                    vesselId,
                    body,
                    stored.Version,
                    cancellationToken
                );
            ImportTargetJson.Check(
                status == ReadingWriteStatus.Ok,
                ContainerName,
                document.Id,
                status
            );
        }
    }
}

// The telemetry container: GPS fixes through IGpsFixStore (Cosmos, SQLite and
// memory all implement it); a different one is replaced through
// IGpsFixReplacer, which ingest never uses.
internal sealed class GpsFixImportTarget(IGpsFixStore store)
    : IImportDocumentTarget,
        IImportArchivedLookup
{
    public string ContainerName => "telemetry";

    public Task<ExportDocument?> FindAsync(
        string vesselId,
        string id,
        CancellationToken cancellationToken
    ) =>
        throw new NotSupportedException(
            "A GPS fix is found with its archived document (its time)."
        );

    public async Task<ExportDocument?> FindAsync(
        string vesselId,
        ExportDocument archived,
        CancellationToken cancellationToken
    )
    {
        GpsFixDocument document = GpsFixDocument.FromJson(archived.Json);
        DateTimeOffset time = DateTimeOffset.FromUnixTimeMilliseconds(
            document.Time
        );
        Common.Result<IReadOnlyList<GpsFix>> read = await store.ReadAsync(
            new GpsFixRangeQuery(vesselId, time, time.AddMilliseconds(1)),
            cancellationToken
        );
        if (read.IsFailure)
        {
            throw new InvalidOperationException(read.Error.Message);
        }

        GpsFix? found = read.Value.FirstOrDefault(gpsFix =>
            gpsFix.Id == archived.Id
        );
        return found is null
            ? null
            : new ExportDocument(
                found.Id,
                GpsFixDocument.GpsFixType,
                GpsFixDocument.From(found).ToJson()
            );
    }

    public async Task WriteAsync(
        string vesselId,
        IReadOnlyList<ExportDocument> batch,
        CancellationToken cancellationToken
    )
    {
        List<GpsFix> gpsFixes =
        [
            .. batch.Select(document =>
                GpsFixDocument.FromJson(document.Json).ToGpsFix()
            ),
        ];
        Common.Result<GpsFixWriteCounts> written = await store.WriteAsync(
            gpsFixes,
            cancellationToken
        );
        if (written.IsFailure)
        {
            throw new InvalidOperationException(written.Error.Message);
        }

        // The importer passes only new and different GPS fixes, so a
        // duplicate id here is a different one: --overwrite replaces it.
        if (written.Value.Duplicates > 0)
        {
            if (store is not IGpsFixReplacer replacer)
            {
                throw new InvalidOperationException(
                    "This GPS fix store cannot replace a GPS fix."
                );
            }

            // Only the ones already stored, each replaced by one upsert.
            List<GpsFix> stored = [];
            foreach (ExportDocument document in batch)
            {
                if (
                    await FindAsync(vesselId, document, cancellationToken)
                    is not null
                )
                {
                    stored.Add(
                        GpsFixDocument.FromJson(document.Json).ToGpsFix()
                    );
                }
            }

            Common.Result replaced =
                stored.Count == 0
                    ? Common.Result.Success()
                    : await replacer.ReplaceAsync(stored, cancellationToken);
            if (replaced.IsFailure)
            {
                throw new InvalidOperationException(replaced.Error.Message);
            }
        }
    }
}

internal static class ImportTargetJson
{
    public static ExportDocument From(JsonObject body) =>
        new(
            (string?)body["id"] ?? string.Empty,
            (string?)body["type"] ?? string.Empty,
            ArchiveJson.ForExport(body.ToJsonString())
        );

    public static JsonObject Body(ExportDocument document) =>
        (JsonObject)JsonNode.Parse(document.Json)!;

    // A failed write is a fault, never skipped: the run stops.
    public static void Check(
        bool ok,
        string container,
        string id,
        object status
    )
    {
        if (!ok)
        {
            throw new InvalidOperationException(
                $"Writing {container}/{id} was refused by the store ({status})."
            );
        }
    }
}
