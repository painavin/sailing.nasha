/*
 * Module Name
 *
 *      CosmosReadingContainer.cs
 *
 * Reference
 *
 *      docs/architecture/readings/readings.md section 3
 *
 * Abstract
 *
 *      IReadingDocuments over the Cosmos `readings` container with the stream
 *      API: expected answers (404, 409, 412) become a status, anything else
 *      throws. Query text is fixed with parameters only. The container's
 *      default time-to-live is on in Bicep; only reading documents carry a
 *      `ttl`.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Azure.Cosmos;
using NashaLib.Common;

namespace NashaLib.Readings;

internal sealed class CosmosReadingContainer : IReadingDocuments
{
    private readonly Container _container;

    public CosmosReadingContainer(Container container)
    {
        _container = container
            ?? throw new ArgumentNullException(nameof(container));
    }

    public async Task<StoredReadingDocument?> ReadAsync(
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
                $"Readings document {id} isn't a JSON object."
            );
        return new StoredReadingDocument(
            body,
            response.Headers.ETag
                ?? throw new InvalidDataException(
                    $"Readings document {id} came back without an ETag."
                )
        );
    }

    public async Task<ReadingWriteStatus> CreateAsync(
        string vesselId,
        JsonObject document,
        CancellationToken cancellationToken
    )
    {
        using MemoryStream content = ToStream(document);
        using ResponseMessage response = await _container.CreateItemStreamAsync(
            content,
            new PartitionKey(vesselId),
            WriteOptions(null),
            cancellationToken
        );
        return response.StatusCode == HttpStatusCode.Conflict
            ? ReadingWriteStatus.AlreadyExists
            : Written(response);
    }

    public async Task<ReadingWriteStatus> ReplaceAsync(
        string vesselId,
        JsonObject document,
        string version,
        CancellationToken cancellationToken
    )
    {
        string id = document[ReadingDocumentMapping.IdProperty]
            ?.GetValue<string>()
            ?? throw new ArgumentException(
                "A readings document needs an id.",
                nameof(document)
            );
        using MemoryStream content = ToStream(document);
        using ResponseMessage response =
            await _container.ReplaceItemStreamAsync(
                content,
                id,
                new PartitionKey(vesselId),
                WriteOptions(version),
                cancellationToken
            );
        return Written(response);
    }

    public async Task<ReadingWriteStatus> DeleteAsync(
        string vesselId,
        string id,
        CancellationToken cancellationToken
    )
    {
        using ResponseMessage response = await _container.DeleteItemStreamAsync(
            id,
            new PartitionKey(vesselId),
            WriteOptions(null),
            cancellationToken
        );
        return Written(response);
    }

    public async Task DeleteBatchAsync(
        string vesselId,
        IReadOnlyList<string> ids,
        CancellationToken cancellationToken
    )
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(
            ids.Count,
            IReadingDocuments.MaxBatch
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
            return;
        }

        // One of them expired between the query and now: the batch deleted
        // nothing, so go one by one; a missing one is already what we want.
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            foreach (string id in ids)
            {
                await DeleteAsync(vesselId, id, cancellationToken);
            }

            return;
        }

        throw new CosmosException(
            $"Deleting {ids.Count} readings failed: {response.ErrorMessage}",
            response.StatusCode,
            0,
            response.ActivityId,
            response.RequestCharge
        );
    }

    public async Task<IReadOnlyList<StoredReadingDocument>> QueryAsync(
        ReadingDocQuery query,
        CancellationToken cancellationToken
    )
    {
        List<StoredReadingDocument> found = [];
        using FeedIterator iterator = _container.GetItemQueryStreamIterator(
            BuildQuery(query),
            requestOptions: new QueryRequestOptions
            {
                PartitionKey = new PartitionKey(query.VesselId),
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
                    "A readings query page had no Documents."
                );
            foreach (JsonNode? item in documents)
            {
                found.Add(
                    new StoredReadingDocument(
                        item?.DeepClone() as JsonObject
                            ?? throw new InvalidDataException(
                                "A readings query returned a non-document."
                            ),
                        string.Empty
                    )
                );
            }
        }

        return found;
    }

    // Fixed text with parameters only, so nothing a caller sends can change
    // the query. ORDER BY at, id needs the composite index in cosmos.bicep.
    internal static QueryDefinition BuildQuery(ReadingDocQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (query.Kind == ReadingQueryKind.Series)
        {
            return new QueryDefinition(
                "SELECT * FROM c WHERE c.type = @type"
            ).WithParameter("@type", ReadingDocumentMapping.SeriesType);
        }

        string series = query.SeriesId
            ?? throw new ArgumentException(
                $"A {query.Kind} query needs a series id.",
                nameof(query)
            );
        if (query.Kind == ReadingQueryKind.ReadingIds)
        {
            return new QueryDefinition(
                "SELECT TOP @limit c.id FROM c WHERE c.type = @type AND c.seriesId = @series"
            )
                .WithParameter("@limit", query.Limit)
                .WithParameter("@type", ReadingDocumentMapping.ReadingType)
                .WithParameter("@series", series);
        }

        StringBuilder text = new(
            "SELECT TOP @limit * FROM c WHERE c.type = @type AND c.seriesId = @series"
        );
        if (query.From is not null)
        {
            text.Append(" AND c[\"at\"] >= @from");
        }

        if (query.To is not null)
        {
            text.Append(" AND c[\"at\"] <= @to");
        }

        bool after = query.AfterAt is not null && query.AfterId is not null;
        if (after)
        {
            text.Append(
                " AND (c[\"at\"] < @afterAt OR (c[\"at\"] = @afterAt AND c.id < @afterId))"
            );
        }

        text.Append(" ORDER BY c[\"at\"] DESC, c.id DESC");
        QueryDefinition definition = new QueryDefinition(text.ToString())
            .WithParameter("@limit", query.Limit)
            .WithParameter("@type", ReadingDocumentMapping.ReadingType)
            .WithParameter("@series", series);
        if (query.From is { } from)
        {
            definition = definition.WithParameter(
                "@from",
                from.ToUnixTimeMilliseconds()
            );
        }

        if (query.To is { } to)
        {
            definition = definition.WithParameter(
                "@to",
                to.ToUnixTimeMilliseconds()
            );
        }

        return after
            ? definition
                .WithParameter(
                    "@afterAt",
                    query.AfterAt!.Value.ToUnixTimeMilliseconds()
                )
                .WithParameter("@afterId", query.AfterId)
            : definition;
    }

    // The ETag comes back in a header, so the body isn't needed.
    private static ItemRequestOptions WriteOptions(string? ifMatch) =>
        new() { IfMatchEtag = ifMatch, EnableContentResponseOnWrite = false };

    private static MemoryStream ToStream(JsonObject document) =>
        new(
            JsonSerializer.SerializeToUtf8Bytes(document, StorageJson.Options),
            writable: false
        );

    private static ReadingWriteStatus Written(ResponseMessage response) =>
        response.StatusCode switch
        {
            HttpStatusCode.NotFound => ReadingWriteStatus.NotFound,
            HttpStatusCode.PreconditionFailed =>
                ReadingWriteStatus.VersionChanged,
            _ => Ok(response),
        };

    private static ReadingWriteStatus Ok(ResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        return ReadingWriteStatus.Ok;
    }
}
