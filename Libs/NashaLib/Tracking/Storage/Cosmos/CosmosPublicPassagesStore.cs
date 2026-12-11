/*
 * Module Name
 *
 *      CosmosPublicPassagesStore.cs
 *
 * Abstract
 *
 *      The public-passages record as one `public-passages:{vessel}` document in the `logbook` container's vessel
 *      partition (no new container). Generic over ILogbookDocuments, so the Sqlite provider reuses it unchanged.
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
using NashaLib.Settings;


namespace NashaLib.Tracking;

internal sealed class CosmosPublicPassagesStore(ILogbookDocuments documents) : IPublicPassagesStore
{
    // Two writers at once are rare (a CLI run and a timer); a few tries cover it.
    [FixedLimit(FixedLimitArea.Retries, "Tries to save the public passages record when two writers collide", "attempts")]
    internal const int MaxWriteAttempts = 3;

    public async Task<Result<PublicPassagesRecord?>> GetAsync(string vesselId, CancellationToken cancellationToken)
    {
        if (PublicPassagesChecks.CheckVessel(vesselId) is { } error)
        {
            return error;
        }

        StoredDocument? stored = await documents.ReadAsync(vesselId, PublicPassagesDocument.IdOf(vesselId), cancellationToken);
        return Result.Success<PublicPassagesRecord?>(stored is null ? null : PublicPassagesDocument.FromDocument(stored.Body));
    }

    public async Task<Result> UpsertAsync(string vesselId, PublicPassagesRecord record, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (PublicPassagesChecks.CheckVessel(vesselId) is { } error)
        {
            return error;
        }

        string id = PublicPassagesDocument.IdOf(vesselId);
        JsonObject document = PublicPassagesDocument.ToDocument(vesselId, record);
        for (int attemptIdx = 0; attemptIdx < MaxWriteAttempts; attemptIdx++)
        {
            StoredDocument? stored = await documents.ReadAsync(vesselId, id, cancellationToken);
            DocumentWrite written = stored is null
                ? await documents.CreateAsync(vesselId, document, cancellationToken)
                : await documents.ReplaceAsync(vesselId, document, stored.ETag, cancellationToken);

            // Someone else wrote first: read again and decide afresh.
            if (written.Status is not (DocumentStatus.AlreadyExists or DocumentStatus.PreconditionFailed or DocumentStatus.NotFound))
            {
                return Result.Success();
            }
        }

        throw new InvalidOperationException($"Saving the public passages didn't settle after {MaxWriteAttempts} attempts.");
    }
}

internal static class PublicPassagesDocument
{
    public static string IdOf(string vesselId) => $"{PublicPassagesRecord.DocumentType}:{vesselId}";

    public static JsonObject ToDocument(string vesselId, PublicPassagesRecord record)
    {
        JsonObject body = JsonSerializer.SerializeToNode(record, StorageJson.Options)?.AsObject()
            ?? throw new InvalidOperationException("The public passages serialised to nothing.");
        JsonObject document = new()
        {
            [CosmosDocumentMapping.IdProperty] = IdOf(vesselId),
            [CosmosDocumentMapping.TypeProperty] = PublicPassagesRecord.DocumentType,

            // The container's partition key is /vesselId.
            [CosmosDocumentMapping.VesselIdProperty] = vesselId,
        };
        foreach ((string? name, JsonNode? value) in body.ToList())
        {
            body.Remove(name);
            document[name] = value;
        }

        return document;
    }

    public static PublicPassagesRecord FromDocument(JsonObject document)
    {
        ArgumentNullException.ThrowIfNull(document);

        JsonObject body = new();
        foreach ((string? name, JsonNode? value) in document)
        {
            if (name is CosmosDocumentMapping.IdProperty or CosmosDocumentMapping.TypeProperty or CosmosDocumentMapping.VesselIdProperty || name.StartsWith('_'))
            {
                continue;
            }

            body[name] = value?.DeepClone();
        }

        // A stamp with a missing or wrong field reads as no stamp: the record is never served, and the next run rewrites it.
        bool unreadable = false;
        if (body["stamp"] is { } stampNode && !TryReadStamp(stampNode))
        {
            body.Remove("stamp");
            unreadable = true;
        }

        try
        {
            PublicPassagesRecord record = body.Deserialize<PublicPassagesRecord>(StorageJson.Options)
                ?? throw new InvalidDataException($"Document {document[CosmosDocumentMapping.IdProperty]} is empty.");
            return unreadable ? record with { StampUnreadable = true } : record;
        }
        catch (JsonException refused)
        {
            // A date written as text is refused, never converted (decision #83).
            throw new InvalidDataException($"In document {document[CosmosDocumentMapping.IdProperty]} at {refused.Path}: {refused.Message}", refused);
        }
    }

    private static bool TryReadStamp(JsonNode stampNode)
    {
        try
        {
            return stampNode.Deserialize<PublicPassagesStamp>(StorageJson.Options) is not null;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
