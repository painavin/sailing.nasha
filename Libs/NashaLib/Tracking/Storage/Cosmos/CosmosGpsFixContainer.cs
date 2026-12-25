/*
 * Module Name
 *
 *      CosmosGpsFixContainer.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/position-data.md section 3
 *
 * Abstract
 *
 *      The Cosmos `telemetry` container for CosmosGpsFixStore: items keyed by
 *      the hierarchical partition /vesselId + /day, over the SDK's stream API.
 *      Expected answers (404, 409, 429) become a GpsFixItemStatus; anything
 *      else throws. The queries are fixed text with parameters.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Azure.Cosmos;

namespace NashaLib.Tracking;

internal enum GpsFixItemStatus
{
    Ok = 1,

    // 409: the id exists in that partition.
    Conflict = 2,

    // 429: wait RetryAfter and try again.
    Throttled = 3,

    // 404.
    NotFound = 4,
}

internal readonly record struct GpsFixItemResult(
    GpsFixItemStatus Status,
    TimeSpan? RetryAfter = null
);

// The raw container operations, so the store's duplicate and retry rules are
// tested without Cosmos.
internal interface IGpsFixContainer
{
    Task<bool> ExistsAsync(CancellationToken cancellationToken);

    Task<GpsFixItemResult> CreateAsync(
        GpsFixDocument document,
        CancellationToken cancellationToken
    );

    // One atomic request creating every document in one partition: Ok (all
    // written), or Conflict (a 409; nothing written), or Throttled.
    Task<GpsFixItemResult> CreateBatchAsync(
        string vesselId,
        string day,
        IReadOnlyList<GpsFixDocument> documents,
        CancellationToken cancellationToken
    );

    // One atomic request that creates the document or replaces the stored
    // one (the import's --overwrite).
    Task<GpsFixItemResult> UpsertAsync(
        GpsFixDocument document,
        CancellationToken cancellationToken
    );

    Task<GpsFixItemResult> DeleteAsync(
        string vesselId,
        string day,
        string id,
        CancellationToken cancellationToken
    );

    // Across all of the vessel's days.
    Task<IReadOnlyList<JsonObject>> QueryAsync(
        string vesselId,
        QueryDefinition query,
        CancellationToken cancellationToken
    );
}

internal sealed class CosmosGpsFixContainer : IGpsFixContainer
{
    private readonly Container _container;

    public CosmosGpsFixContainer(Container container)
    {
        _container = container
            ?? throw new ArgumentNullException(nameof(container));
    }

    // The hierarchical key's values in order: /vesselId then /day.
    public static PartitionKey PartitionKeyOf(string vesselId, string day) =>
        new PartitionKeyBuilder().Add(vesselId).Add(day).Build();

    // A prefix of the key (the vessel only) reaches every day of that vessel.
    public static PartitionKey VesselPrefix(string vesselId) =>
        new PartitionKeyBuilder().Add(vesselId).Build();

    public async Task<bool> ExistsAsync(CancellationToken cancellationToken)
    {
        using ResponseMessage response =
            await _container.ReadContainerStreamAsync(
                cancellationToken: cancellationToken
            );
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return false;
        }

        response.EnsureSuccessStatusCode();
        return true;
    }

    public async Task<GpsFixItemResult> CreateAsync(
        GpsFixDocument document,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(document);

        using MemoryStream content = new(
            JsonSerializer.SerializeToUtf8Bytes(
                document,
                GpsFixDocument.JsonOptions
            ),
            writable: false
        );
        using ResponseMessage response = await _container.CreateItemStreamAsync(
            content,
            PartitionKeyOf(document.VesselId, document.Day),
            new ItemRequestOptions { EnableContentResponseOnWrite = false },
            cancellationToken
        );
        return ToResult(response);
    }

    public async Task<GpsFixItemResult> UpsertAsync(
        GpsFixDocument document,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(document);

        using MemoryStream content = new(
            JsonSerializer.SerializeToUtf8Bytes(
                document,
                GpsFixDocument.JsonOptions
            ),
            writable: false
        );
        using ResponseMessage response = await _container.UpsertItemStreamAsync(
            content,
            PartitionKeyOf(document.VesselId, document.Day),
            new ItemRequestOptions { EnableContentResponseOnWrite = false },
            cancellationToken
        );
        return ToResult(response);
    }

    public async Task<GpsFixItemResult> CreateBatchAsync(
        string vesselId,
        string day,
        IReadOnlyList<GpsFixDocument> documents,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(documents);

        TransactionalBatch batch = _container.CreateTransactionalBatch(
            PartitionKeyOf(vesselId, day)
        );
        foreach (GpsFixDocument document in documents)
        {
            batch.CreateItemStream(
                new MemoryStream(
                    JsonSerializer.SerializeToUtf8Bytes(
                        document,
                        GpsFixDocument.JsonOptions
                    ),
                    writable: false
                ),
                new TransactionalBatchItemRequestOptions
                {
                    EnableContentResponseOnWrite = false,
                }
            );
        }

        using TransactionalBatchResponse response = await batch.ExecuteAsync(
            cancellationToken
        );
        IEnumerable<HttpStatusCode> operationStatuses = response.Select(
            operation => operation.StatusCode
        );
        return ClassifyBatch(
            response.StatusCode,
            operationStatuses,
            response.RetryAfter
        );
    }

    // A failed batch reports the failing operation's status (409 or 429) and
    // 424 for the rest; anything else is a fault.
    public static GpsFixItemResult ClassifyBatch(
        HttpStatusCode batchStatus,
        IEnumerable<HttpStatusCode> operationStatuses,
        TimeSpan? retryAfter
    )
    {
        ArgumentNullException.ThrowIfNull(operationStatuses);

        List<HttpStatusCode> statuses = operationStatuses
            .Append(batchStatus)
            .ToList();
        if ((int)batchStatus is >= 200 and < 300)
        {
            return new GpsFixItemResult(GpsFixItemStatus.Ok);
        }

        if (statuses.Contains(HttpStatusCode.TooManyRequests))
        {
            return new GpsFixItemResult(GpsFixItemStatus.Throttled, retryAfter);
        }

        if (statuses.Contains(HttpStatusCode.Conflict))
        {
            return new GpsFixItemResult(GpsFixItemStatus.Conflict);
        }

        throw new InvalidOperationException(
            $"A telemetry batch failed with status {(int)batchStatus} ({batchStatus})."
        );
    }

    public async Task<GpsFixItemResult> DeleteAsync(
        string vesselId,
        string day,
        string id,
        CancellationToken cancellationToken
    )
    {
        using ResponseMessage response = await _container.DeleteItemStreamAsync(
            id,
            PartitionKeyOf(vesselId, day),
            cancellationToken: cancellationToken
        );
        return ToResult(response);
    }

    public async Task<IReadOnlyList<JsonObject>> QueryAsync(
        string vesselId,
        QueryDefinition query,
        CancellationToken cancellationToken
    )
    {
        List<JsonObject> items = new();
        using FeedIterator iterator = _container.GetItemQueryStreamIterator(
            query,
            requestOptions: new QueryRequestOptions
            {
                PartitionKey = VesselPrefix(vesselId),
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
                    "A telemetry query page had no Documents."
                );
            foreach (JsonNode? item in documents)
            {
                items.Add(
                    item as JsonObject
                        ?? throw new InvalidDataException(
                            "A telemetry query returned something other than an object."
                        )
                );
            }
        }

        return items;
    }

    // Fixed text with parameters only; the vessel is the partition key prefix,
    // so it isn't in the text.
    public static QueryDefinition BuildReadQuery(GpsFixRangeQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);

        string text = query.Source is null
            ? "SELECT * FROM c WHERE c.time >= @from AND c.time < @to ORDER BY c.time"
            : "SELECT * FROM c WHERE c.time >= @from AND c.time < @to AND c.source = @source ORDER BY c.time";
        QueryDefinition definition = new QueryDefinition(text)
            .WithParameter("@from", query.From.ToUnixTimeMilliseconds())
            .WithParameter("@to", query.To.ToUnixTimeMilliseconds());
        return query.Source is null
            ? definition
            : definition.WithParameter("@source", query.Source);
    }

    // day is not indexed, so this is a projection scan with the grouping done
    // by the caller.
    public static QueryDefinition BuildCountQuery(string? source) =>
        source is null
            ? new QueryDefinition("SELECT c.source, c.day FROM c")
            : new QueryDefinition(
                "SELECT c.source, c.day FROM c WHERE c.source = @source"
            ).WithParameter("@source", source);

    public static QueryDefinition BuildCountUpToQuery(DateTimeOffset end) =>
        new QueryDefinition(
            "SELECT COUNT(1) AS n FROM c WHERE c.time <= @end"
        ).WithParameter("@end", end.ToUnixTimeMilliseconds());

    // One row each, from the time index.
    public static QueryDefinition BuildOldestQuery() =>
        new("SELECT TOP 1 c.time FROM c ORDER BY c.time ASC");

    public static QueryDefinition BuildNewestQuery() =>
        new("SELECT TOP 1 c.time FROM c ORDER BY c.time DESC");

    public static QueryDefinition BuildIdsQuery() =>
        new("SELECT c.id, c.day FROM c");

    // The service's wait, in milliseconds, in x-ms-retry-after-ms; null when it
    // sent none.
    private static TimeSpan? RetryAfterOf(ResponseMessage response) =>
        double.TryParse(
            response.Headers["x-ms-retry-after-ms"],
            NumberStyles.Float,
            CultureInfo.InvariantCulture,
            out double milliseconds
        )
            ? TimeSpan.FromMilliseconds(milliseconds)
            : null;

    private static GpsFixItemResult ToResult(ResponseMessage response)
    {
        switch (response.StatusCode)
        {
            case HttpStatusCode.Conflict:
                return new GpsFixItemResult(GpsFixItemStatus.Conflict);
            case HttpStatusCode.NotFound:
                return new GpsFixItemResult(GpsFixItemStatus.NotFound);
            case HttpStatusCode.TooManyRequests:
                return new GpsFixItemResult(
                    GpsFixItemStatus.Throttled,
                    RetryAfterOf(response)
                );
            default:
                response.EnsureSuccessStatusCode();
                return new GpsFixItemResult(GpsFixItemStatus.Ok);
        }
    }
}
