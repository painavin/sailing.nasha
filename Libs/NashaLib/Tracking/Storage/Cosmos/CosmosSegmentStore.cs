/*
 * Module Name
 *
 *      CosmosSegmentStore.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-privacy.md section 9
 *      docs/architecture/common/time-and-dates.md section 1
 *
 * Abstract
 *
 *      Segments as `segment:{vessel}:{kind}:{startMs}` documents in the
 *      `logbook` container's vessel partition (no new container). Generic over
 *      ILogbookDocuments, so the Sqlite provider reuses it unchanged. A corrupt
 *      stored segment throws, naming the document and field; it is never
 *      skipped.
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

internal sealed class CosmosSegmentStore(ILogbookDocuments documents)
    : ISegmentStore
{
    // Two writers at once are rare (a CLI run and a timer); a few tries cover
    // it.
    [FixedLimit(
        FixedLimitArea.Retries,
        "Tries to save the segments when two writers collide",
        "attempts"
    )]
    internal const int MaxWriteAttempts = 3;

    public async Task<Result<IReadOnlyList<Segment>>> ListAsync(
        string vesselId,
        SegmentRange range,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(range);
        if (SegmentChecks.CheckVessel(vesselId) is { } error)
        {
            return error;
        }

        IReadOnlyList<StoredDocument> stored = await documents.QueryAsync(
            vesselId,
            new LogbookQuery(LogbookQueryKind.Segments)
            {
                From = range.From,
                Until = range.Until,
            },
            cancellationToken
        );
        return Result.Success<IReadOnlyList<Segment>>([
            .. stored.Select(document =>
                SegmentDocument.FromDocument(vesselId, document.Body)
            ),
        ]);
    }

    public async Task<Result<SegmentWriteCounts>> UpsertAsync(
        string vesselId,
        IReadOnlyList<Segment> segments,
        SegmentUpsertOptions options,
        CancellationToken cancellationToken
    )
    {
        Error? invalid = SegmentChecks.CheckVessel(vesselId)
            ?? SegmentChecks.CheckBatch(vesselId, segments);
        if (invalid is not null)
        {
            return invalid;
        }

        int created = 0,
            updated = 0,
            unchanged = 0;
        foreach (
            Segment? segment in segments.Select(SegmentChecks.ToStoredPrecision)
        )
        {
            switch (
                await UpsertOneAsync(
                    vesselId,
                    segment,
                    options,
                    cancellationToken
                )
            )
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

    public async Task<
        Result<IReadOnlyList<StoredLegVisibility>>
    > ListVisibilityAsync(string vesselId, CancellationToken cancellationToken)
    {
        if (SegmentChecks.CheckVessel(vesselId) is { } error)
        {
            return error;
        }

        IReadOnlyList<StoredDocument> stored = await documents.QueryAsync(
            vesselId,
            new LogbookQuery(LogbookQueryKind.Segments),
            cancellationToken
        );
        List<StoredLegVisibility> found = new();
        foreach (StoredDocument document in stored)
        {
            if (
                document.Body[CosmosDocumentMapping.IdProperty]?.ToString() is
                { Length: > 0 } id
            )
            {
                (DateTimeOffset? start, DateTimeOffset? end) =
                    SegmentDocument.ReadSpan(document.Body);
                (StayKind? kind, ValueSource? source, bool unreadable) =
                    SegmentDocument.ReadStayKind(document.Body);
                (
                    string? place,
                    ValueSource? placeSource,
                    bool placeUnreadable
                ) = SegmentDocument.ReadPlace(document.Body);
                found.Add(
                    new StoredLegVisibility(
                        id,
                        SegmentDocument.ReadPublicVisible(document.Body),
                        start,
                        end
                    )
                    {
                        StayKind = kind,
                        StayKindSource = source,
                        StayKindUnreadable = unreadable,
                        Place = place,
                        PlaceSource = placeSource,
                        PlaceUnreadable = placeUnreadable,
                        OwnerEndAt = SegmentDocument.ReadInstant(
                            document.Body,
                            "ownerEndAt"
                        ),
                    }
                );
            }
        }

        return found;
    }

    public async Task<Result<bool>> SetPublicVisibleAsync(
        string vesselId,
        string segmentId,
        bool visible,
        CancellationToken cancellationToken
    )
    {
        if (SegmentChecks.CheckVessel(vesselId) is { } error)
        {
            return error;
        }

        for (int attemptIdx = 0; attemptIdx < MaxWriteAttempts; attemptIdx++)
        {
            StoredDocument? stored = await documents.ReadAsync(
                vesselId,
                segmentId,
                cancellationToken
            );
            if (
                stored is null
                || stored.Body[CosmosDocumentMapping.TypeProperty]?.ToString()
                    != Segment.DocumentType
            )
            {
                return SegmentChecks.NoSuchPassage;
            }

            Segment segment = SegmentDocument.FromDocument(
                vesselId,
                stored.Body
            );
            if (segment.PublicVisible == visible)
            {
                return false;
            }

            DocumentWrite written = await documents.ReplaceAsync(
                vesselId,
                SegmentDocument.ToDocument(
                    segment with
                    {
                        PublicVisible = visible,
                    }
                ),
                stored.ETag,
                cancellationToken
            );
            if (written.Status is DocumentStatus.NotFound)
            {
                return SegmentChecks.NoSuchPassage;
            }

            if (written.Status is not DocumentStatus.PreconditionFailed)
            {
                return true;
            }
        }

        throw new InvalidOperationException(
            $"Saving segment {segmentId} didn't settle after {MaxWriteAttempts} attempts."
        );
    }

    public async Task<Result<bool>> SetOwnerEndAsync(
        string vesselId,
        string segmentId,
        DateTimeOffset? endedAt,
        CancellationToken cancellationToken
    )
    {
        if (SegmentChecks.CheckVessel(vesselId) is { } error)
        {
            return error;
        }

        for (int attemptIdx = 0; attemptIdx < MaxWriteAttempts; attemptIdx++)
        {
            StoredDocument? stored = await documents.ReadAsync(
                vesselId,
                segmentId,
                cancellationToken
            );
            if (
                stored is null
                || stored.Body[CosmosDocumentMapping.TypeProperty]?.ToString()
                    != Segment.DocumentType
            )
            {
                return SegmentChecks.NoSuchPassage;
            }

            Segment segment = SegmentDocument.FromDocument(
                vesselId,
                stored.Body
            );
            DateTimeOffset? wanted = endedAt is { } at
                ? SegmentChecks.StoredTime(at)
                : null;
            if (segment.Kind != SegmentKind.Leg)
            {
                return SegmentChecks.NoSuchPassage;
            }

            if (segment.OwnerEndAt == wanted)
            {
                return false;
            }

            DocumentWrite written = await documents.ReplaceAsync(
                vesselId,
                SegmentDocument.ToDocument(
                    segment with
                    {
                        OwnerEndAt = wanted,
                    }
                ),
                stored.ETag,
                cancellationToken
            );
            if (written.Status is DocumentStatus.NotFound)
            {
                return SegmentChecks.NoSuchPassage;
            }

            if (written.Status is not DocumentStatus.PreconditionFailed)
            {
                return true;
            }
        }

        throw new InvalidOperationException(
            $"Saving segment {segmentId} didn't settle after {MaxWriteAttempts} attempts."
        );
    }

    public async Task<Result<bool>> SetStayKindAsync(
        string vesselId,
        string segmentId,
        StayKind kind,
        CancellationToken cancellationToken
    )
    {
        if (SegmentChecks.CheckVessel(vesselId) is { } error)
        {
            return error;
        }

        if (!Enum.IsDefined(kind))
        {
            return SegmentChecks.NoSuchStay;
        }

        for (int attemptIdx = 0; attemptIdx < MaxWriteAttempts; attemptIdx++)
        {
            StoredDocument? stored = await documents.ReadAsync(
                vesselId,
                segmentId,
                cancellationToken
            );
            if (
                stored is null
                || stored.Body[CosmosDocumentMapping.TypeProperty]?.ToString()
                    != Segment.DocumentType
            )
            {
                return SegmentChecks.NoSuchStay;
            }

            Segment segment = SegmentDocument.FromDocument(
                vesselId,
                stored.Body
            );
            if (segment.Kind != SegmentKind.Stay)
            {
                return SegmentChecks.NoSuchStay;
            }

            if (
                segment.StayKind == kind
                && segment.StayKindSource == ValueSource.Owner
            )
            {
                return false;
            }

            DocumentWrite written = await documents.ReplaceAsync(
                vesselId,
                SegmentDocument.ToDocument(
                    segment with
                    {
                        StayKind = kind,
                        StayKindSource = ValueSource.Owner,
                    }
                ),
                stored.ETag,
                cancellationToken
            );
            if (written.Status is DocumentStatus.NotFound)
            {
                return SegmentChecks.NoSuchStay;
            }

            if (written.Status is not DocumentStatus.PreconditionFailed)
            {
                return true;
            }
        }

        throw new InvalidOperationException(
            $"Saving segment {segmentId} didn't settle after {MaxWriteAttempts} attempts."
        );
    }

    public async Task<Result<int>> DeleteAsync(
        string vesselId,
        IReadOnlyList<string> ids,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (SegmentChecks.CheckVessel(vesselId) is { } error)
        {
            return error;
        }

        int removed = 0;
        foreach (string id in ids)
        {
            // Already gone is fine: the goal is that it isn't there. Any
            // other answer is an infrastructure failure and stops the run.
            DocumentWrite deleted = await documents.DeleteAsync(
                vesselId,
                id,
                null,
                cancellationToken
            );
            switch (deleted.Status)
            {
                case DocumentStatus.Ok:
                    removed++;
                    break;
                case DocumentStatus.NotFound:
                    break;
                default:
                    throw new InvalidOperationException(
                        $"Deleting segment {id} gave {deleted.Status}."
                    );
            }
        }

        return removed;
    }

    private async Task<WriteOutcome> UpsertOneAsync(
        string vesselId,
        Segment segment,
        SegmentUpsertOptions options,
        CancellationToken cancellationToken
    )
    {
        bool refreshDerived = options.RefreshDerived;
        for (int attemptIdx = 0; attemptIdx < MaxWriteAttempts; attemptIdx++)
        {
            StoredDocument? stored = await documents.ReadAsync(
                vesselId,
                segment.Id,
                cancellationToken
            );
            // The splitter owns none of the Owner's fields, so a stored
            // segment keeps its own. A Reprocess also replaces a document that
            // cannot be read, keeping the Owner's fields it can still read.
            Segment? current = null;
            Segment wanted = segment;
            if (stored is not null)
            {
                try
                {
                    current = SegmentDocument.FromDocument(
                        vesselId,
                        stored.Body
                    );
                    wanted = refreshDerived
                        ? SegmentChecks.RefreshDerived(segment, current)
                        : SegmentChecks.KeepOwnerChoices(segment, current);
                }
                catch (InvalidDataException) when (refreshDerived)
                {
                    wanted = SegmentDocument.RefreshUnreadable(
                        segment,
                        stored.Body
                    );
                }
            }

            if (options.HideIds.Contains(segment.Id))
            {
                wanted = wanted with { PublicVisible = false };
            }

            if (current is not null && current == wanted)
            {
                return WriteOutcome.Unchanged;
            }

            JsonObject document = SegmentDocument.ToDocument(wanted);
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
                return stored is null
                    ? WriteOutcome.Created
                    : WriteOutcome.Updated;
            }
        }

        throw new InvalidOperationException(
            $"Saving segment {segment.Id} didn't settle after {MaxWriteAttempts} attempts."
        );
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
        JsonObject body = JsonSerializer
            .SerializeToNode(segment, StorageJson.Options)
            ?.AsObject()
            ?? throw new InvalidOperationException(
                "The segment serialised to nothing."
            );
        JsonObject document = new()
        {
            [CosmosDocumentMapping.IdProperty] = segment.Id,
            [CosmosDocumentMapping.TypeProperty] = Segment.DocumentType,

            // The container's partition key is /vesselId.
            [CosmosDocumentMapping.VesselIdProperty] = segment.VesselId,
        };
        foreach ((string? name, JsonNode? value) in body.ToList())
        {
            if (
                name
                is CosmosDocumentMapping.IdProperty
                    or CosmosDocumentMapping.TypeProperty
                    or CosmosDocumentMapping.VesselIdProperty
            )
            {
                continue;
            }

            body.Remove(name);
            document[name] = value;
        }

        return document;
    }

    // A Reprocess replaces a document it cannot read with the incoming derived
    // values and the Owner's fields it can still read; a flag that cannot be
    // read reads as hidden, an unreadable kind or place is not carried.
    public static Segment RefreshUnreadable(Segment incoming, JsonObject body)
    {
        ArgumentNullException.ThrowIfNull(body);

        Segment kept = incoming with
        {
            PublicVisible = ReadPublicVisible(body),
            OwnerEndAt =
                incoming.Kind == SegmentKind.Leg
                    ? ReadInstant(body, "ownerEndAt") ?? incoming.OwnerEndAt
                    : null,
        };
        if (incoming.Kind != SegmentKind.Stay)
        {
            return kept;
        }

        (StayKind? kind, ValueSource? source, bool kindBad) = ReadStayKind(
            body
        );
        if (!kindBad && source == ValueSource.Owner && kind is not null)
        {
            kept = kept with
            {
                StayKind = kind,
                StayKindSource = ValueSource.Owner,
            };
        }
        else if (
            StayKindDetector.HidesByDefault(
                incoming.StayKind,
                incoming.StayKindSource
            ) && !StayKindDetector.HidesByDefault(kind, source)
        )
        {
            kept = kept with { PublicVisible = false };
        }

        (string? place, ValueSource? placeSource, bool placeBad) = ReadPlace(
            body
        );
        return
            !placeBad && placeSource == ValueSource.Owner && place is not null
            ? kept with
            {
                Place = place,
                PlaceSource = ValueSource.Owner,
            }
            : kept;
    }

    // Absent means a segment written before gps-fix-privacy section 9
    // (visible); present but not a boolean reads as hidden, never as visible.
    public static bool ReadPublicVisible(JsonObject document)
    {
        ArgumentNullException.ThrowIfNull(document);

        if (!document.TryGetPropertyValue("publicVisible", out JsonNode? node))
        {
            return true;
        }

        return node is JsonValue value
            && value.TryGetValue(out bool flag)
            && flag;
    }

    // A Stay's kind and source for a reprocess, read tolerantly: absent is (null,
    // null, false); a value that is none of the allowed ones is unreadable.
    public static (
        StayKind? Kind,
        ValueSource? Source,
        bool Unreadable
    ) ReadStayKind(JsonObject document)
    {
        ArgumentNullException.ThrowIfNull(document);

        bool kindOk = TryReadEnum(document, "stayKind", out StayKind? kind);
        bool sourceOk = TryReadEnum(
            document,
            "stayKindSource",
            out ValueSource? source
        );
        return kindOk && sourceOk && (kind is null) == (source is null)
            ? (kind, source, false)
            : (null, null, true);
    }

    // A Stay's place and source for a reprocess, read tolerantly: absent is
    // (null, null, false); a source with no name, or a value of another type,
    // is unreadable.
    public static (
        string? Place,
        ValueSource? Source,
        bool Unreadable
    ) ReadPlace(JsonObject document)
    {
        ArgumentNullException.ThrowIfNull(document);

        bool sourceOk = TryReadEnum(
            document,
            "placeSource",
            out ValueSource? source
        );
        bool nameOk = true;
        string? name = null;
        if (
            document.TryGetPropertyValue("place", out JsonNode? node)
            && node is not null
        )
        {
            nameOk = node is JsonValue json && json.TryGetValue(out name);
        }

        name = SegmentPlaces.OrNull(name);
        return sourceOk && nameOk && (name is null) == (source is null)
            ? (name, source, false)
            : (null, null, true);
    }

    private static bool TryReadEnum<T>(
        JsonObject document,
        string name,
        out T? value
    )
        where T : struct, Enum
    {
        value = null;
        if (
            !document.TryGetPropertyValue(name, out JsonNode? node)
            || node is null
        )
        {
            return true;
        }

        if (
            node is JsonValue json
            && json.TryGetValue(out string? text)
            && Enum.TryParse(text, true, out T parsed)
            && !char.IsDigit(text[0])
            && Enum.IsDefined(parsed)
        )
        {
            value = parsed;
            return true;
        }

        return false;
    }

    // Start and end as epoch milliseconds, or null for each one that is missing
    // or not a number: an old-shape document still lists.
    public static (DateTimeOffset? Start, DateTimeOffset? End) ReadSpan(
        JsonObject document
    )
    {
        ArgumentNullException.ThrowIfNull(document);

        return (ReadInstant(document, "start"), ReadInstant(document, "end"));
    }

    public static DateTimeOffset? ReadInstant(JsonObject document, string name)
    {
        if (
            !document.TryGetPropertyValue(name, out JsonNode? node)
            || node is not JsonValue value
            || !value.TryGetValue(out long milliseconds)
        )
        {
            return null;
        }

        return milliseconds is >= -62_135_596_800_000 and <= 253_402_300_799_999
            ? StoredInstant.FromEpochMilliseconds(milliseconds)
            : null;
    }

    public static Segment FromDocument(string vesselId, JsonObject document)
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

        // A country that is not exactly two upper-case letters reads as absent.
        if (
            body["country"] is { } code
            && !(
                code is JsonValue text
                && text.TryGetValue(out string? letters)
                && SegmentCountries.IsValid(letters)
            )
        )
        {
            body.Remove("country");
        }

        Segment segment;
        try
        {
            segment = body.Deserialize<Segment>(StorageJson.Options)
                ?? throw new InvalidDataException(
                    $"Segment document {id} is empty."
                );
        }
        catch (JsonException refused)
        {
            // A date written as text is refused, never converted.
            throw new InvalidDataException(
                $"In segment document {id} at {refused.Path}: {refused.Message}",
                refused
            );
        }

        // The record's constructor leaves a missing field null or zero; name it
        // rather than carry it.
        if (segment.VesselId != vesselId)
        {
            throw new InvalidDataException(
                $"In segment document {id} at vesselId: expected '{vesselId}'."
            );
        }

        if (segment.StartPosition is null || segment.EndPosition is null)
        {
            throw new InvalidDataException(
                $"In segment document {id} at {(segment.StartPosition is null ? "startPosition" : "endPosition")}: missing."
            );
        }

        if (segment.GpsFixes < 1 || segment.End < segment.Start)
        {
            throw new InvalidDataException(
                $"In segment document {id} at gpsFixes, start or end: not a segment."
            );
        }

        if (segment.Id != id)
        {
            throw new InvalidDataException(
                $"In segment document {id} at id: does not match the segment's kind and start."
            );
        }

        // A Stay with neither field reads as Marina, Default;
        // one with a single field or a value outside the allowed ones is
        // refused, never guessed.
        if (!SegmentChecks.KindFieldsFit(segment))
        {
            throw new InvalidDataException(
                $"In segment document {id} at stayKind or stayKindSource: not allowed here."
            );
        }

        if (!SegmentChecks.PlaceFieldsFit(segment))
        {
            throw new InvalidDataException(
                $"In segment document {id} at place or placeSource: not allowed here."
            );
        }

        return SegmentChecks.ToStoredPrecision(segment);
    }
}
