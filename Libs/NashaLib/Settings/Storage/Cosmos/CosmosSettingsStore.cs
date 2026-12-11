/*
 * Module Name
 *
 *      CosmosSettingsStore.cs
 *
 *      Settings documents in the logbook container (Cosmos in Azure, the same code over SQLite in Local).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

using NashaLib.Common;
using NashaLib.Logbook;


namespace NashaLib.Settings;

internal sealed class CosmosSettingsStore(ILogbookDocuments documents) : ISettingsStore
{
    // Two writers at once are rare (the page and a CLI run); a few tries cover it.
    internal const int MaxWriteAttempts = 5;

    public async Task<Result<JsonObject?>> ReadAsync(string vesselId, string documentId, CancellationToken cancellationToken)
    {
        if (SettingsStoreChecks.CheckVessel(vesselId) is { } error)
        {
            return error;
        }

        var stored = await documents.ReadAsync(vesselId, documentId, cancellationToken);
        return Result.Success<JsonObject?>(stored is null ? null : ToBody(stored.Body));
    }

    public async Task<Result> UpdateAsync(string vesselId, string documentId, Func<JsonObject, Result> mutate, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mutate);
        if (SettingsStoreChecks.CheckVessel(vesselId) is { } error)
        {
            return error;
        }

        for (var attemptIdx = 0; attemptIdx < MaxWriteAttempts; attemptIdx++)
        {
            var stored = await documents.ReadAsync(vesselId, documentId, cancellationToken);
            var body = stored is null ? new JsonObject() : ToBody(stored.Body);
            var changed = mutate(body);
            if (changed.IsFailure)
            {
                return changed;
            }

            var document = ToDocument(vesselId, documentId, body);
            var written = stored is null
                ? await documents.CreateAsync(vesselId, document, cancellationToken)
                : await documents.ReplaceAsync(vesselId, document, stored.ETag, cancellationToken);

            // Someone else wrote first: read again and run mutate on what is there now.
            if (written.Status is not (DocumentStatus.AlreadyExists or DocumentStatus.PreconditionFailed or DocumentStatus.NotFound))
            {
                return Result.Success();
            }
        }

        throw new InvalidOperationException($"Saving {documentId} didn't settle after {MaxWriteAttempts} attempts.");
    }

    private static JsonObject ToDocument(string vesselId, string documentId, JsonObject body)
    {
        var document = new JsonObject
        {
            [CosmosDocumentMapping.IdProperty] = documentId,
            [CosmosDocumentMapping.TypeProperty] = SettingDocuments.DocumentType,

            // The container's partition key is /vesselId.
            [CosmosDocumentMapping.VesselIdProperty] = vesselId,
        };
        foreach (var (name, value) in body.ToList())
        {
            document[name] = value?.DeepClone();
        }

        return document;
    }

    private static JsonObject ToBody(JsonObject document)
    {
        var body = new JsonObject();
        foreach (var (name, value) in document)
        {
            if (name is CosmosDocumentMapping.IdProperty or CosmosDocumentMapping.TypeProperty or CosmosDocumentMapping.VesselIdProperty || name.StartsWith('_'))
            {
                continue;
            }

            body[name] = value?.DeepClone();
        }

        return body;
    }
}
