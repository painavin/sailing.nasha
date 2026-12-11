/*
 * Module Name
 *
 *      CosmosPassageVisibilityStore.cs
 *
 * Abstract
 *
 *      The hidden-passage set as one `passage-visibility:{vessel}` document in the `logbook` container's vessel partition
 *      (S5). Generic over ILogbookDocuments, so the Sqlite provider reuses it unchanged. Writes are ETag-checked.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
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

internal sealed class CosmosPassageVisibilityStore(ILogbookDocuments documents) : IPassageVisibilityStore
{
    // Two toggles at once are rare; a few tries cover it.
    [FixedLimit(FixedLimitArea.Retries, "Tries to save the hidden passages when two writers collide", "attempts")]
    internal const int MaxWriteAttempts = 3;

    public async Task<Result<IReadOnlyList<HiddenPassage>>> ListAsync(string vesselId, CancellationToken cancellationToken)
    {
        if (PassageVisibilityChecks.CheckVessel(vesselId) is { } error)
        {
            return error;
        }

        StoredDocument? stored = await documents.ReadAsync(vesselId, PassageVisibility.IdOf(vesselId), cancellationToken);
        return Result.Success(stored is null ? [] : PassageVisibilityDocument.FromDocument(stored.Body));
    }

    public async Task<Result<bool>> ApplyAsync(string vesselId, PassageVisibilityChange change, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(change);
        if (PassageVisibilityChecks.CheckVessel(vesselId) is { } error)
        {
            return error;
        }

        PassageVisibilityChange stored = change with { Passage = PassageVisibilityChecks.ToStoredPrecision(change.Passage) };
        string id = PassageVisibility.IdOf(vesselId);
        for (int attemptIdx = 0; attemptIdx < MaxWriteAttempts; attemptIdx++)
        {
            StoredDocument? read = await documents.ReadAsync(vesselId, id, cancellationToken);
            IReadOnlyList<HiddenPassage> current = read is null ? [] : PassageVisibilityDocument.FromDocument(read.Body);
            IReadOnlyList<HiddenPassage>? next = HiddenPassages.Apply(current, stored);
            if (PassageVisibilityChecks.CheckChange(current, next) is { } invalid)
            {
                return invalid;
            }

            if (next is null)
            {
                return false;
            }

            JsonObject document = PassageVisibilityDocument.ToDocument(vesselId, next);
            DocumentWrite written = read is null
                ? await documents.CreateAsync(vesselId, document, cancellationToken)
                : await documents.ReplaceAsync(vesselId, document, read.ETag, cancellationToken);

            // Someone else wrote first: read again and decide afresh.
            if (written.Status is not (DocumentStatus.AlreadyExists or DocumentStatus.PreconditionFailed or DocumentStatus.NotFound))
            {
                return true;
            }
        }

        throw new InvalidOperationException($"Saving the hidden passages didn't settle after {MaxWriteAttempts} attempts.");
    }
}

internal static class PassageVisibilityDocument
{
    public static JsonObject ToDocument(string vesselId, IReadOnlyList<HiddenPassage> hidden)
    {
        JsonObject body = JsonSerializer.SerializeToNode(new PassageVisibility(hidden), StorageJson.Options)?.AsObject()
            ?? throw new InvalidOperationException("The hidden passages serialised to nothing.");
        JsonObject document = new()
        {
            [CosmosDocumentMapping.IdProperty] = PassageVisibility.IdOf(vesselId),
            [CosmosDocumentMapping.TypeProperty] = PassageVisibility.DocumentType,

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

    public static IReadOnlyList<HiddenPassage> FromDocument(JsonObject document)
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

        try
        {
            return body.Deserialize<PassageVisibility>(StorageJson.Options)?.Hidden
                ?? throw new InvalidDataException($"Document {document[CosmosDocumentMapping.IdProperty]} is empty.");
        }
        catch (JsonException refused)
        {
            // A date written as text is refused, never converted (decision #83).
            throw new InvalidDataException($"In document {document[CosmosDocumentMapping.IdProperty]} at {refused.Path}: {refused.Message}", refused);
        }
    }
}
