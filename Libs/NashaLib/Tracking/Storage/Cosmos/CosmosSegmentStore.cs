/*
 * Module Name
 *
 *      CosmosSegmentStore.cs
 *
 * Abstract
 *
 *      Segments as `segment:{vessel}:{kind}:{startMs}` documents in the `logbook` container's vessel partition (no new
 *      container). Generic over ILogbookDocuments, so the Sqlite provider reuses it unchanged. A corrupt stored
 *      segment throws, naming the document and field; it is never skipped.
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

internal sealed class CosmosSegmentStore(ILogbookDocuments documents) : ISegmentStore
{
    // Two writers at once are rare (a CLI run and a timer); a few tries cover it.
    [FixedLimit(FixedLimitArea.Retries, "Tries to save the segments when two writers collide", "attempts")]
    internal const int MaxWriteAttempts = 3;

    public async Task<Result<IReadOnlyList<Segment>>> ListAsync(string vesselId, SegmentRange range, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(range);
        if (SegmentChecks.CheckVessel(vesselId) is { } error)
        {
            return error;
        }

        IReadOnlyList<StoredDocument> stored = await documents.QueryAsync(
            vesselId, new LogbookQuery(LogbookQueryKind.Segments) { From = range.From, Until = range.Until }, cancellationToken);
        return Result.Success<IReadOnlyList<Segment>>([.. stored.Select(document => SegmentDocument.FromDocument(vesselId, document.Body))]);
    }

    public async Task<Result<SegmentWriteCounts>> UpsertAsync(string vesselId, IReadOnlyList<Segment> segments, CancellationToken cancellationToken)
    {
        Error? invalid = SegmentChecks.CheckVessel(vesselId) ?? SegmentChecks.CheckBatch(vesselId, segments);
        if (invalid is not null)
        {
            return invalid;
        }

        int created = 0, updated = 0, unchanged = 0;
        foreach (Segment? segment in segments.Select(SegmentChecks.ToStoredPrecision))
        {
            switch (await UpsertOneAsync(vesselId, segment, cancellationToken))
            {
                case WriteOutcome.Created:
                    created++;
                    break;
                case WriteOutcome.Updated:
                    updated++;
                    break;
                default:
                    unchanged++;
                    break;
            }
        }

        return new SegmentWriteCounts(created, updated, unchanged);
    }

    public async Task<Result<int>> DeleteAsync(string vesselId, IReadOnlyList<string> ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (SegmentChecks.CheckVessel(vesselId) is { } error)
        {
            return error;
        }

        int removed = 0;
        foreach (string id in ids)
        {
            // Already gone is fine: the goal is that it isn't there.
            DocumentWrite deleted = await documents.DeleteAsync(vesselId, id, null, cancellationToken);
            if (deleted.Status == DocumentStatus.Ok)
            {
                removed++;
            }
        }

        return removed;
    }

    public async Task<Result<int>> DeleteAllAsync(string vesselId, CancellationToken cancellationToken)
    {
        if (SegmentChecks.CheckVessel(vesselId) is { } error)
        {
            return error;
        }

        IReadOnlyList<StoredDocument> stored = await documents.QueryAsync(vesselId, new LogbookQuery(LogbookQueryKind.Segments), cancellationToken);
        int removed = 0;
        foreach (StoredDocument document in stored)
        {
            string? id = document.Body[CosmosDocumentMapping.IdProperty]?.ToString();
            if (id is null)
            {
                continue;
            }

            DocumentWrite deleted = await documents.DeleteAsync(vesselId, id, null, cancellationToken);
            if (deleted.Status == DocumentStatus.Ok)
            {
                removed++;
            }
        }

        return removed;
    }

    private async Task<WriteOutcome> UpsertOneAsync(string vesselId, Segment segment, CancellationToken cancellationToken)
    {
        JsonObject document = SegmentDocument.ToDocument(segment);
        for (int attemptIdx = 0; attemptIdx < MaxWriteAttempts; attemptIdx++)
        {
            StoredDocument? stored = await documents.ReadAsync(vesselId, segment.Id, cancellationToken);
            if (stored is not null && SegmentDocument.FromDocument(vesselId, stored.Body) == segment)
            {
                return WriteOutcome.Unchanged;
            }

            DocumentWrite written = stored is null
                ? await documents.CreateAsync(vesselId, document, cancellationToken)
                : await documents.ReplaceAsync(vesselId, document, stored.ETag, cancellationToken);

            // Someone else wrote first: read again and decide afresh.
            if (written.Status is not (DocumentStatus.AlreadyExists or DocumentStatus.PreconditionFailed or DocumentStatus.NotFound))
            {
                return stored is null ? WriteOutcome.Created : WriteOutcome.Updated;
            }
        }

        throw new InvalidOperationException($"Saving segment {segment.Id} didn't settle after {MaxWriteAttempts} attempts.");
    }

    private enum WriteOutcome
    {
        Created,
        Updated,
        Unchanged,
    }
}

internal static class SegmentDocument
{
    public static JsonObject ToDocument(Segment segment)
    {
        JsonObject body = JsonSerializer.SerializeToNode(segment, StorageJson.Options)?.AsObject()
            ?? throw new InvalidOperationException("The segment serialised to nothing.");
        JsonObject document = new()
        {
            [CosmosDocumentMapping.IdProperty] = segment.Id,
            [CosmosDocumentMapping.TypeProperty] = Segment.DocumentType,

            // The container's partition key is /vesselId.
            [CosmosDocumentMapping.VesselIdProperty] = segment.VesselId,
        };
        foreach ((string? name, JsonNode? value) in body.ToList())
        {
            if (name is CosmosDocumentMapping.IdProperty or CosmosDocumentMapping.TypeProperty or CosmosDocumentMapping.VesselIdProperty)
            {
                continue;
            }

            body.Remove(name);
            document[name] = value;
        }

        return document;
    }

    public static Segment FromDocument(string vesselId, JsonObject document)
    {
        ArgumentNullException.ThrowIfNull(document);

        string id = document[CosmosDocumentMapping.IdProperty]?.ToString() ?? "(no id)";
        JsonObject body = new();
        foreach ((string? name, JsonNode? value) in document)
        {
            if (name is CosmosDocumentMapping.IdProperty or CosmosDocumentMapping.TypeProperty || name.StartsWith('_'))
            {
                continue;
            }

            body[name] = value?.DeepClone();
        }

        Segment segment;
        try
        {
            segment = body.Deserialize<Segment>(StorageJson.Options)
                ?? throw new InvalidDataException($"Segment document {id} is empty.");
        }
        catch (JsonException refused)
        {
            // A date written as text is refused, never converted (decision #83).
            throw new InvalidDataException($"In segment document {id} at {refused.Path}: {refused.Message}", refused);
        }

        // The record's constructor leaves a missing field null or zero; name it rather than carry it.
        if (segment.VesselId != vesselId)
        {
            throw new InvalidDataException($"In segment document {id} at vesselId: expected '{vesselId}'.");
        }

        if (segment.StartPosition is null || segment.EndPosition is null)
        {
            throw new InvalidDataException($"In segment document {id} at {(segment.StartPosition is null ? "startPosition" : "endPosition")}: missing.");
        }

        if (string.IsNullOrEmpty(segment.SplitterVersion) || segment.GpsFixes < 1 || segment.End < segment.Start)
        {
            throw new InvalidDataException($"In segment document {id} at splitterVersion, gpsFixes, start or end: not a segment.");
        }

        return segment.Id == id ? segment : throw new InvalidDataException($"In segment document {id} at id: does not match the segment's kind and start.");
    }
}
