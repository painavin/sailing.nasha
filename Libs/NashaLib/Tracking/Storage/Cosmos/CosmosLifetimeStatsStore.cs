/*
 * Module Name
 *
 *      CosmosLifetimeStatsStore.cs
 *
 * Reference
 *
 *      docs/architecture/common/time-and-dates.md section 1
 *
 * Abstract
 *
 *      The lifetime-stats record as one `lifetime-stats:{vessel}` document in
 *      the `logbook` container's vessel partition (no new container). Generic
 *      over ILogbookDocuments, so the Sqlite provider reuses it unchanged.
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

internal sealed class CosmosLifetimeStatsStore(ILogbookDocuments documents)
    : ILifetimeStatsStore
{
    // Two writers at once are rare (a CLI run and a timer); a few tries cover
    // it.
    [FixedLimit(
        FixedLimitArea.Retries,
        "Tries to save the lifetime stats record when two writers collide",
        "attempts"
    )]
    internal const int MaxWriteAttempts = 3;

    public async Task<Result<LifetimeStats?>> GetAsync(
        string vesselId,
        CancellationToken cancellationToken
    )
    {
        if (LifetimeStatsChecks.CheckVessel(vesselId) is { } error)
        {
            return error;
        }

        StoredDocument? stored = await documents.ReadAsync(
            vesselId,
            LifetimeStatsDocument.IdOf(vesselId),
            cancellationToken
        );
        return Result.Success<LifetimeStats?>(
            stored is null
                ? null
                : LifetimeStatsDocument.FromDocument(stored.Body)
        );
    }

    public async Task<Result> UpsertAsync(
        string vesselId,
        LifetimeStats stats,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(stats);
        if (LifetimeStatsChecks.CheckVessel(vesselId) is { } error)
        {
            return error;
        }

        string id = LifetimeStatsDocument.IdOf(vesselId);
        JsonObject document = LifetimeStatsDocument.ToDocument(vesselId, stats);
        for (int attemptIdx = 0; attemptIdx < MaxWriteAttempts; attemptIdx++)
        {
            StoredDocument? stored = await documents.ReadAsync(
                vesselId,
                id,
                cancellationToken
            );
            DocumentWrite written = stored is null
                ? await documents.CreateAsync(
                    vesselId,
                    document,
                    cancellationToken
                )
                : await documents.ReplaceAsync(
                    vesselId,
                    document,
                    stored.ETag,
                    cancellationToken
                );

            // Someone else wrote first: read again and decide afresh.
            if (
                written.Status
                is not (
                    DocumentStatus.AlreadyExists
                    or DocumentStatus.PreconditionFailed
                    or DocumentStatus.NotFound
                )
            )
            {
                return Result.Success();
            }
        }

        throw new InvalidOperationException(
            $"Saving the lifetime stats didn't settle after {MaxWriteAttempts} attempts."
        );
    }
}

internal static class LifetimeStatsDocument
{
    public static string IdOf(string vesselId) =>
        $"{LifetimeStats.DocumentType}:{vesselId}";

    public static JsonObject ToDocument(string vesselId, LifetimeStats stats)
    {
        JsonObject body = JsonSerializer
            .SerializeToNode(stats, StorageJson.Options)
            ?.AsObject()
            ?? throw new InvalidOperationException(
                "The lifetime stats serialised to nothing."
            );
        JsonObject document = new()
        {
            [CosmosDocumentMapping.IdProperty] = IdOf(vesselId),
            [CosmosDocumentMapping.TypeProperty] = LifetimeStats.DocumentType,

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

    public static LifetimeStats FromDocument(JsonObject document)
    {
        ArgumentNullException.ThrowIfNull(document);

        JsonObject body = new();
        foreach ((string? name, JsonNode? value) in document)
        {
            if (
                name
                    is CosmosDocumentMapping.IdProperty
                        or CosmosDocumentMapping.TypeProperty
                        or CosmosDocumentMapping.VesselIdProperty
                || name.StartsWith('_')
            )
            {
                continue;
            }

            body[name] = value?.DeepClone();
        }

        try
        {
            return body.Deserialize<LifetimeStats>(StorageJson.Options)
                ?? throw new InvalidDataException(
                    $"Document {document[CosmosDocumentMapping.IdProperty]} is empty."
                );
        }
        catch (JsonException refused)
        {
            // A date written as text is refused, never converted.
            throw new InvalidDataException(
                $"In document {document[CosmosDocumentMapping.IdProperty]} at {refused.Path}: {refused.Message}",
                refused
            );
        }
    }
}
