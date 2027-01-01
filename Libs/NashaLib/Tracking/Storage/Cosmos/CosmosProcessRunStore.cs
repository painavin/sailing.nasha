/*
 * Module Name
 *
 *      CosmosProcessRunStore.cs
 *
 * Abstract
 *
 *      The run record as one `tracking-run:{vessel}` document in the `logbook`
 *      container's vessel partition. Generic over ILogbookDocuments, so Sqlite
 *      reuses it. A corrupt document throws, naming the document and field.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Logbook;

namespace NashaLib.Tracking;

internal sealed class CosmosProcessRunStore(ILogbookDocuments documents)
    : IProcessRunStore
{
    public async Task<Result<StoredRun?>> GetAsync(
        string vesselId,
        CancellationToken cancellationToken
    )
    {
        if (ProcessRunChecks.CheckVessel(vesselId) is { } error)
        {
            return error;
        }

        StoredDocument? stored = await documents.ReadAsync(
            vesselId,
            TrackingRun.IdOf(vesselId),
            cancellationToken
        );
        return Result.Success<StoredRun?>(
            stored is null
                ? null
                : new StoredRun(
                    ProcessRunDocument.FromDocument(vesselId, stored.Body),
                    stored.ETag
                )
        );
    }

    public async Task<Result<bool>> TryWriteAsync(
        string vesselId,
        TrackingRun run,
        string? ifMatch,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(run);
        if (ProcessRunChecks.CheckVessel(vesselId) is { } error)
        {
            return error;
        }

        JsonObject document = ProcessRunDocument.ToDocument(
            vesselId,
            ProcessRunChecks.ToStoredPrecision(run)
        );
        DocumentWrite written = ifMatch is null
            ? await documents.CreateAsync(vesselId, document, cancellationToken)
            : await documents.ReplaceAsync(
                vesselId,
                document,
                ifMatch,
                cancellationToken
            );
        return written.Status == DocumentStatus.Ok;
    }
}

internal static class ProcessRunDocument
{
    public static JsonObject ToDocument(string vesselId, TrackingRun run)
    {
        JsonObject body = JsonSerializer
            .SerializeToNode(run, StorageJson.Options)
            ?.AsObject()
            ?? throw new InvalidOperationException(
                "The run record serialised to nothing."
            );
        JsonObject document = new()
        {
            [CosmosDocumentMapping.IdProperty] = TrackingRun.IdOf(vesselId),
            [CosmosDocumentMapping.TypeProperty] = TrackingRun.DocumentType,
            [CosmosDocumentMapping.VesselIdProperty] = vesselId,
        };
        foreach ((string? name, JsonNode? value) in body.ToList())
        {
            if (name is CosmosDocumentMapping.VesselIdProperty)
            {
                continue;
            }

            body.Remove(name);
            document[name] = value;
        }

        return document;
    }

    public static TrackingRun FromDocument(string vesselId, JsonObject document)
    {
        ArgumentNullException.ThrowIfNull(document);

        string id = document[CosmosDocumentMapping.IdProperty]?.ToString()
            ?? "(no id)";
        JsonObject body = new();
        foreach ((string? name, JsonNode? value) in document)
        {
            if (
                name
                    is CosmosDocumentMapping.IdProperty
                        or CosmosDocumentMapping.TypeProperty
                || name.StartsWith('_')
            )
            {
                continue;
            }

            body[name] = value?.DeepClone();
        }

        // A record written before the two flags became one: either set means
        // a run is owed.
        bool oldFlag =
            body["positionsPending"]?.GetValue<bool>() == true
            || body["statsPending"]?.GetValue<bool>() == true;
        body.Remove("positionsPending");
        body.Remove("statsPending");
        if (oldFlag)
        {
            body["owed"] = true;
        }

        TrackingRun run;
        try
        {
            run = body.Deserialize<TrackingRun>(StorageJson.Options)
                ?? throw new InvalidDataException($"Run record {id} is empty.");
        }
        catch (JsonException refused)
        {
            throw new InvalidDataException(
                $"In run record {id} at {refused.Path}: {refused.Message}",
                refused
            );
        }

        if (run.VesselId != vesselId || id != TrackingRun.IdOf(vesselId))
        {
            throw new InvalidDataException(
                $"In run record {id} at vesselId or id: not the record of '{vesselId}'."
            );
        }

        return run;
    }
}
