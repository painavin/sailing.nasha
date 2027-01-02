/*
 * Module Name
 *
 *      CosmosLogbookContainer.cs
 *
 * Abstract
 *
 *      ILogbookDocuments over the Cosmos SDK's stream API: expected answers
 *      (404, 409, 412) become a DocumentStatus, anything else throws (fail
 *      loudly). Documents are written with System.Text.Json
 *      (CosmosDocumentMapping), so the SDK's own serializer is never used.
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
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Azure.Cosmos;
using NashaLib.Common;

namespace NashaLib.Logbook;

internal sealed class CosmosLogbookContainer : ILogbookDocuments
{
    private readonly Container _container;

    public CosmosLogbookContainer(Container container)
    {
        _container = container
            ?? throw new ArgumentNullException(nameof(container));
    }

    public async Task<StoredDocument?> ReadAsync(
        string vesselId,
        string id,
        CancellationToken cancellationToken
    )
    {
        using ResponseMessage response = await _container.ReadItemStreamAsync(
            id,
            new PartitionKey(vesselId),
            cancellationToken: cancellationToken
        );
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        JsonObject body =
            await JsonNode.ParseAsync(
                response.Content,
                cancellationToken: cancellationToken
            ) as JsonObject
            ?? throw new InvalidDataException(
                $"Logbook document {id} isn't a JSON object."
            );
        return new StoredDocument(
            body,
            response.Headers.ETag
                ?? throw new InvalidDataException(
                    $"Logbook document {id} came back without an ETag."
                )
        );
    }

    public async Task<DocumentWrite> CreateAsync(
        string vesselId,
        JsonObject document,
        CancellationToken cancellationToken
    )
    {
        using MemoryStream content = ToStream(document);
        using ResponseMessage response = await _container.CreateItemStreamAsync(
            content,
            new PartitionKey(vesselId),
            WriteOptions(ifMatch: null),
            cancellationToken
        );
        return response.StatusCode switch
        {
            HttpStatusCode.Conflict => new DocumentWrite(
                DocumentStatus.AlreadyExists
            ),
            _ => Written(response),
        };
    }

    public async Task<DocumentWrite> ReplaceAsync(
        string vesselId,
        JsonObject document,
        string ifMatch,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(document);

        string id = document[CosmosDocumentMapping.IdProperty]
            ?.GetValue<string>()
            ?? throw new ArgumentException(
                "A logbook document needs an id.",
                nameof(document)
            );
        using MemoryStream content = ToStream(document);
        using ResponseMessage response =
            await _container.ReplaceItemStreamAsync(
                content,
                id,
                new PartitionKey(vesselId),
                WriteOptions(ifMatch),
                cancellationToken
            );
        return Written(response);
    }

    public async Task<DocumentWrite> DeleteAsync(
        string vesselId,
        string id,
        string? ifMatch,
        CancellationToken cancellationToken
    )
    {
        using ResponseMessage response = await _container.DeleteItemStreamAsync(
            id,
            new PartitionKey(vesselId),
            WriteOptions(ifMatch),
            cancellationToken
        );
        return Written(response);
    }

    public async Task<BatchWrite> ReplaceAndCreateAsync(
        string vesselId,
        JsonObject replacement,
        string ifMatch,
        IReadOnlyList<JsonObject> creations,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(replacement);
        ArgumentNullException.ThrowIfNull(ifMatch);
        ArgumentNullException.ThrowIfNull(creations);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(
            creations.Count + 1,
            ILogbookDocuments.MaxBatchOperations
        );

        string id = replacement[CosmosDocumentMapping.IdProperty]
            ?.GetValue<string>()
            ?? throw new ArgumentException(
                "A logbook document needs an id.",
                nameof(replacement)
            );
        List<MemoryStream> bodies = [ToStream(replacement)];
        bodies.AddRange(creations.Select(ToStream));
        try
        {
            TransactionalBatch batch = _container
                .CreateTransactionalBatch(new PartitionKey(vesselId))
                .ReplaceItemStream(
                    id,
                    bodies[0],
                    new TransactionalBatchItemRequestOptions
                    {
                        IfMatchEtag = ifMatch,
                    }
                );
            foreach (MemoryStream body in bodies.Skip(1))
            {
                batch = batch.CreateItemStream(body);
            }

            using TransactionalBatchResponse response =
                await batch.ExecuteAsync(cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                return new BatchWrite(
                    DocumentStatus.Ok,
                    [
                        .. Enumerable
                            .Range(0, bodies.Count)
                            .Select(opIdx =>
                                response[opIdx].ETag
                                ?? throw new InvalidDataException(
                                    "A logbook batch write came back without an ETag."
                                )
                            ),
                    ]
                );
            }

            // The failing operation's status; the others report 424 and
            // nothing was written.
            return response.StatusCode switch
            {
                HttpStatusCode.NotFound => new BatchWrite(
                    DocumentStatus.NotFound
                ),
                HttpStatusCode.PreconditionFailed => new BatchWrite(
                    DocumentStatus.PreconditionFailed
                ),
                HttpStatusCode.Conflict => new BatchWrite(
                    DocumentStatus.AlreadyExists
                ),
                _ => throw new CosmosException(
                    $"Writing {bodies.Count} logbook documents failed: {response.ErrorMessage}",
                    response.StatusCode,
                    0,
                    response.ActivityId,
                    response.RequestCharge
                ),
            };
        }
        finally
        {
            foreach (MemoryStream body in bodies)
            {
                body.Dispose();
            }
        }
    }

    public async Task<DocumentWrite> DeleteBatchAsync(
        string vesselId,
        IReadOnlyList<string> ids,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(
            ids.Count,
            ILogbookDocuments.MaxBatchOperations
        );

        TransactionalBatch batch = _container.CreateTransactionalBatch(
            new PartitionKey(vesselId)
        );
        foreach (string id in ids)
        {
            batch.DeleteItem(id);
        }

        using TransactionalBatchResponse response = await batch.ExecuteAsync(
            cancellationToken
        );
        if (response.IsSuccessStatusCode)
        {
            return new DocumentWrite(DocumentStatus.Ok);
        }

        // A failed batch reports the failing operation's status; the rest are
        // 424 and nothing was deleted.
        return response.StatusCode == HttpStatusCode.NotFound
            ? new DocumentWrite(DocumentStatus.NotFound)
            : throw new CosmosException(
                $"Deleting {ids.Count} logbook documents failed: {response.ErrorMessage}",
                response.StatusCode,
                0,
                response.ActivityId,
                response.RequestCharge
            );
    }

    public async Task<IReadOnlyList<StoredDocument>> QueryAsync(
        string vesselId,
        LogbookQuery query,
        CancellationToken cancellationToken
    )
    {
        List<StoredDocument> documents = new();
        foreach (
            JsonNode? item in await QueryPagesAsync(
                vesselId,
                BuildQuery(query),
                cancellationToken
            )
        )
        {
            documents.Add(ToStoredDocument(item, query.Kind));
        }

        return documents;
    }

    // Only the sweep's id-only query has no _etag; anywhere else a missing one
    // would be a broken If-Match later.
    internal static StoredDocument ToStoredDocument(
        JsonNode? item,
        LogbookQueryKind kind
    )
    {
        JsonObject body =
            item as JsonObject
            ?? throw new InvalidDataException(
                "A logbook query returned something other than a document."
            );
        string etag =
            body["_etag"] is JsonValue value
            && value.TryGetValue<string>(out string? text)
            && !string.IsNullOrEmpty(text)
                ? text
            : IsProjection(kind) ? string.Empty
            : throw new InvalidDataException(
                $"Logbook document {body[CosmosDocumentMapping.IdProperty]} came back without an _etag."
            );
        return new StoredDocument(body, etag);
    }

    // Projections carry no _etag.
    internal static bool IsProjection(LogbookQueryKind kind) =>
        kind
            is LogbookQueryKind.Children
                or LogbookQueryKind.ProjectRows
                or LogbookQueryKind.NoteTallies
                or LogbookQueryKind.TasksDueBefore
                or LogbookQueryKind.NoteSearchRows
                or LogbookQueryKind.NoteCosts;

    public async Task<int> CountAsync(
        string vesselId,
        LogbookQuery query,
        CancellationToken cancellationToken
    )
    {
        int count = 0;
        foreach (
            JsonNode? item in await QueryPagesAsync(
                vesselId,
                BuildCountQuery(query),
                cancellationToken
            )
        )
        {
            count += item?.GetValue<int>()
                ?? throw new InvalidDataException(
                    "A logbook count returned nothing."
                );
        }

        return count;
    }

    // Fixed text with parameters only, so nothing a caller sends can change the
    // query.
    internal static QueryDefinition BuildQuery(LogbookQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);

        return query.Kind switch
        {
            LogbookQueryKind.Projects => WithFilter(
                    "SELECT * FROM c WHERE c.type = @type AND NOT IS_DEFINED(c.deleting)",
                    " ORDER BY c.id",
                    query
                )
                .WithParameter("@type", CosmosDocumentMapping.ProjectType),
            LogbookQueryKind.ProjectRows => WithFilter(
                    "SELECT c.projectId, c.status, c.priority, c.completedDate, c.stamp.updatedAt AS updatedAt FROM c WHERE c.type = @type AND NOT IS_DEFINED(c.deleting)",
                    string.Empty,
                    query
                )
                .WithParameter("@type", CosmosDocumentMapping.ProjectType),
            LogbookQueryKind.ProjectsByIds => WithIds(
                    "SELECT * FROM c WHERE c.type = @type AND NOT IS_DEFINED(c.deleting) AND c.projectId",
                    " ORDER BY c.id",
                    query
                )
                .WithParameter("@type", CosmosDocumentMapping.ProjectType),
            LogbookQueryKind.TasksOfProjects => WithIds(
                    "SELECT * FROM c WHERE c.type = @type AND c.projectId",
                    string.Empty,
                    query
                )
                .WithParameter("@type", CosmosDocumentMapping.TaskType),
            LogbookQueryKind.NoteTallies => WithIds(
                    "SELECT c.projectId, c.attachments, c.cost FROM c WHERE c.type = @type AND c.projectId",
                    string.Empty,
                    query
                )
                .WithParameter("@type", CosmosDocumentMapping.NoteType),
            LogbookQueryKind.TasksOfVessel => new QueryDefinition(
                "SELECT * FROM c WHERE c.type = @type"
            ).WithParameter("@type", CosmosDocumentMapping.TaskType),
            LogbookQueryKind.NoteSearchRows => new QueryDefinition(
                "SELECT c.projectId, c.text, c.attachments, c.cost FROM c WHERE c.type = @type"
            ).WithParameter("@type", CosmosDocumentMapping.NoteType),
            LogbookQueryKind.NoteCosts => new QueryDefinition(
                "SELECT c.projectId, c.recordedAt, c.spentOn, c.cost FROM c WHERE c.type = @type AND IS_NUMBER(c.cost)"
            ).WithParameter("@type", CosmosDocumentMapping.NoteType),
            LogbookQueryKind.TasksDueBefore => new QueryDefinition(
                "SELECT c.projectId FROM c WHERE c.type = @type AND c.status != @done AND IS_NUMBER(c.dueDate) AND c.dueDate < @beforeMs"
            )
                .WithParameter("@type", CosmosDocumentMapping.TaskType)
                .WithParameter("@done", ProjectTaskStatus.Done.ToString())
                .WithParameter(
                    "@beforeMs",
                    StoredInstant.ToEpochMilliseconds(
                        query.Before
                            ?? throw new ArgumentException(
                                "A TasksDueBefore query needs a cutoff.",
                                nameof(query)
                            )
                    )
                ),
            LogbookQueryKind.Tasks => new QueryDefinition(
                "SELECT * FROM c WHERE c.type = @type AND c.projectId = @projectId ORDER BY c.id"
            )
                .WithParameter("@type", CosmosDocumentMapping.TaskType)
                .WithParameter("@projectId", RequireProjectId(query)),
            LogbookQueryKind.Notes => new QueryDefinition(
                "SELECT * FROM c WHERE c.type = @type AND c.projectId = @projectId ORDER BY c.recordedAt DESC, c.id DESC"
            )
                .WithParameter("@type", CosmosDocumentMapping.NoteType)
                .WithParameter("@projectId", RequireProjectId(query)),
            LogbookQueryKind.People => new QueryDefinition(
                "SELECT * FROM c WHERE c.type = @type ORDER BY c.id"
            ).WithParameter("@type", CosmosDocumentMapping.PersonType),
            LogbookQueryKind.All => new QueryDefinition(
                "SELECT * FROM c ORDER BY c.id"
            ),
            LogbookQueryKind.Segments => BuildSegmentQuery(query),
            LogbookQueryKind.Spares => new QueryDefinition(
                "SELECT * FROM c WHERE c.type = @type"
            ).WithParameter("@type", "spare"),
            LogbookQueryKind.Children => new QueryDefinition(
                "SELECT c.id FROM c WHERE (c.type = @task OR c.type = @note) AND c.projectId = @projectId"
            )
                .WithParameter("@task", CosmosDocumentMapping.TaskType)
                .WithParameter("@note", CosmosDocumentMapping.NoteType)
                .WithParameter("@projectId", RequireProjectId(query)),
            _ => throw new ArgumentOutOfRangeException(
                nameof(query),
                query.Kind,
                "Unknown logbook query."
            ),
        };
    }

    // Segments overlapping the range, by start; the clauses are fixed text and
    // the times are parameters.
    private static QueryDefinition BuildSegmentQuery(LogbookQuery query)
    {
        StringBuilder text = new("SELECT * FROM c WHERE c.type = @type");
        if (query.From is not null)
        {
            text.Append(" AND c[\"end\"] >= @fromMs");
        }

        if (query.Until is not null)
        {
            text.Append(" AND c[\"start\"] < @untilMs");
        }

        QueryDefinition definition = new QueryDefinition(
            text.Append(" ORDER BY c[\"start\"]").ToString()
        ).WithParameter("@type", NashaLib.Tracking.Segment.DocumentType);
        if (query.From is { } from)
        {
            definition = definition.WithParameter(
                "@fromMs",
                StoredInstant.ToEpochMilliseconds(from)
            );
        }

        return query.Until is { } until
            ? definition.WithParameter(
                "@untilMs",
                StoredInstant.ToEpochMilliseconds(until)
            )
            : definition;
    }

    internal static QueryDefinition BuildCountQuery(LogbookQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (query.Kind == LogbookQueryKind.Projects)
        {
            return WithFilter(
                    "SELECT VALUE COUNT(1) FROM c WHERE c.type = @type AND NOT IS_DEFINED(c.deleting)",
                    string.Empty,
                    query
                )
                .WithParameter("@type", CosmosDocumentMapping.ProjectType);
        }

        string type = query.Kind switch
        {
            LogbookQueryKind.Tasks => CosmosDocumentMapping.TaskType,
            LogbookQueryKind.Notes => CosmosDocumentMapping.NoteType,
            _ => throw new ArgumentOutOfRangeException(
                nameof(query),
                query.Kind,
                "Only projects, tasks and notes are counted."
            ),
        };
        return new QueryDefinition(
            "SELECT VALUE COUNT(1) FROM c WHERE c.type = @type AND c.projectId = @projectId"
        )
            .WithParameter("@type", type)
            .WithParameter("@projectId", RequireProjectId(query));
    }

    // The clauses are fixed text chosen by the filter's shape; every value is a
    // parameter (@s0, @only, @except, @kind, @series). No filter at all means
    // every kind; a filter sees one (an older document has no kind: Project).
    private static QueryDefinition WithFilter(
        string select,
        string orderBy,
        LogbookQuery query
    )
    {
        ProjectFilter? asked = query.Filter;
        ProjectFilter filter = asked ?? ProjectFilter.Any;
        StringBuilder text = new(select);
        if (asked is not null)
        {
            text.Append(
                filter.Kind == ProjectKind.Project
                    ? " AND (NOT IS_DEFINED(c.kind) OR c.kind = @kind)"
                    : " AND c.kind = @kind"
            );
        }

        if (filter.SeriesId is not null)
        {
            text.Append(" AND c.maintenance.seriesId = @series");
        }

        if (filter.MeterId is not null)
        {
            text.Append(" AND c.maintenance.meterId = @meter");
        }

        List<string> statuses = filter
            .Statuses.Select(status => status.ToString())
            .ToList();
        if (statuses.Count > 0)
        {
            text.Append(" AND c.status IN (")
                .AppendJoin(
                    ", ",
                    statuses.Select((_, statusIdx) => $"@s{statusIdx}")
                )
                .Append(')');
        }

        if (filter.Only is not null)
        {
            text.Append(" AND c.priority = @only");
        }

        if (filter.Except is not null)
        {
            text.Append(" AND c.priority != @except");
        }

        QueryDefinition definition = new(text.Append(orderBy).ToString());
        if (asked is not null)
        {
            definition = definition.WithParameter(
                "@kind",
                filter.Kind.ToString()
            );
        }

        if (filter.SeriesId is { } series)
        {
            definition = definition.WithParameter("@series", series);
        }

        if (filter.MeterId is { } meter)
        {
            definition = definition.WithParameter("@meter", meter);
        }
        for (int statusIdx = 0; statusIdx < statuses.Count; statusIdx++)
        {
            definition = definition.WithParameter(
                $"@s{statusIdx}",
                statuses[statusIdx]
            );
        }

        if (filter.Only is { } only)
        {
            definition = definition.WithParameter("@only", only.ToString());
        }

        return filter.Except is { } except
            ? definition.WithParameter("@except", except.ToString())
            : definition;
    }

    // `column` ends where the IN list goes: "... AND c.projectId" becomes "...
    // AND c.projectId IN (@p0, @p1)".
    private static QueryDefinition WithIds(
        string select,
        string orderBy,
        LogbookQuery query
    )
    {
        IReadOnlyList<string> ids = query.ProjectIds
            ?? throw new ArgumentException(
                $"A {query.Kind} query needs project ids.",
                nameof(query)
            );
        QueryDefinition definition = new(
            $"{select} IN ({string.Join(", ", ids.Select((_, idIdx) => $"@p{idIdx}"))}){orderBy}"
        );
        for (int idIdx = 0; idIdx < ids.Count; idIdx++)
        {
            definition = definition.WithParameter($"@p{idIdx}", ids[idIdx]);
        }

        return definition;
    }

    private async Task<List<JsonNode?>> QueryPagesAsync(
        string vesselId,
        QueryDefinition query,
        CancellationToken cancellationToken
    )
    {
        List<JsonNode?> items = new();
        using FeedIterator iterator = _container.GetItemQueryStreamIterator(
            query,
            requestOptions: new QueryRequestOptions
            {
                PartitionKey = new PartitionKey(vesselId),
            }
        );
        while (iterator.HasMoreResults)
        {
            using ResponseMessage page = await iterator.ReadNextAsync(
                cancellationToken
            );
            page.EnsureSuccessStatusCode();
            JsonNode? parsed = await JsonNode.ParseAsync(
                page.Content,
                cancellationToken: cancellationToken
            );
            JsonArray documents =
                parsed?["Documents"] as JsonArray
                ?? throw new InvalidDataException(
                    "A logbook query page had no Documents."
                );
            foreach (JsonNode? item in documents)
            {
                items.Add(item?.DeepClone());
            }
        }

        return items;
    }

    private static string RequireProjectId(LogbookQuery query) =>
        query.ProjectId
        ?? throw new ArgumentException(
            $"A {query.Kind} query needs a project id.",
            nameof(query)
        );

    // The ETag comes back in a header, so the body isn't needed.
    private static ItemRequestOptions WriteOptions(string? ifMatch) =>
        new() { IfMatchEtag = ifMatch, EnableContentResponseOnWrite = false };

    private static MemoryStream ToStream(JsonObject document) =>
        new(
            JsonSerializer.SerializeToUtf8Bytes(document, StorageJson.Options),
            writable: false
        );

    private static DocumentWrite Written(ResponseMessage response) =>
        response.StatusCode switch
        {
            HttpStatusCode.NotFound => new DocumentWrite(
                DocumentStatus.NotFound
            ),
            HttpStatusCode.PreconditionFailed => new DocumentWrite(
                DocumentStatus.PreconditionFailed
            ),
            _ => new DocumentWrite(
                DocumentStatus.Ok,
                response.EnsureSuccessStatusCode().Headers.ETag
            ),
        };
}
