/*
 * Module Name
 *
 *      CosmosExportContainer.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 9
 *
 * Abstract
 *
 *      The Cosmos SDK behind IExportCosmosContainer: one vessel's partition,
 *      read with the stream iterator so a document is kept as stored.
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
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Azure.Cosmos;

namespace NashaLib.Export;

internal sealed class CosmosExportContainer(
    Container container,
    Func<string, PartitionKey> partitionOf
) : IExportCosmosContainer
{
    public const string DocumentsQuery = "SELECT * FROM c";

    public const string CountQuery = "SELECT VALUE COUNT(1) FROM c";

    // The vessel alone, which is the whole key for logbook, content and
    // readings and a prefix of telemetry's (vessel, day).
    public static PartitionKey VesselKey(string vesselId) =>
        new PartitionKeyBuilder().Add(vesselId).Build();

    public async Task<ExportPage> ReadPageAsync(
        string vesselId,
        string? continuation,
        CancellationToken cancellationToken
    )
    {
        using FeedIterator iterator = container.GetItemQueryStreamIterator(
            new QueryDefinition(DocumentsQuery),
            continuation,
            new QueryRequestOptions
            {
                PartitionKey = partitionOf(vesselId),
                MaxItemCount = ExportOptions.ReadPageSize,
            }
        );
        using ResponseMessage response = await iterator.ReadNextAsync(
            cancellationToken
        );
        if (!response.IsSuccessStatusCode)
        {
            return new ExportPage(
                response.StatusCode,
                [],
                continuation,
                response.Headers.RequestCharge,
                RetryAfterOf(response)
            );
        }

        JsonNode? parsed = await JsonNode.ParseAsync(
            response.Content,
            cancellationToken: cancellationToken
        );
        JsonArray documents =
            parsed?["Documents"] as JsonArray
            ?? throw new InvalidDataException("A query page had no Documents.");
        List<JsonObject> found = [];
        foreach (JsonNode? item in documents)
        {
            found.Add(
                item as JsonObject
                    ?? throw new InvalidDataException(
                        "A stored document is not an object."
                    )
            );
        }

        return new ExportPage(
            HttpStatusCode.OK,
            found,
            response.Headers.ContinuationToken,
            response.Headers.RequestCharge,
            null
        );
    }

    private static TimeSpan? RetryAfterOf(ResponseMessage response) =>
        response.Headers.TryGetValue("x-ms-retry-after-ms", out string? text)
        && double.TryParse(
            text,
            System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture,
            out double milliseconds
        )
            ? TimeSpan.FromMilliseconds(milliseconds)
            : null;

    public async Task<ExportCountAnswer> CountAsync(
        string vesselId,
        CancellationToken cancellationToken
    )
    {
        int total = 0;
        double charge = 0;
        try
        {
            using FeedIterator<int> iterator =
                container.GetItemQueryIterator<int>(
                    new QueryDefinition(CountQuery),
                    requestOptions: new QueryRequestOptions
                    {
                        PartitionKey = partitionOf(vesselId),
                    }
                );
            while (iterator.HasMoreResults)
            {
                FeedResponse<int> page = await iterator.ReadNextAsync(
                    cancellationToken
                );
                charge += page.RequestCharge;
                foreach (int part in page)
                {
                    total += part;
                }
            }
        }
        catch (CosmosException exception)
            when (exception.StatusCode == HttpStatusCode.TooManyRequests)
        {
            return new ExportCountAnswer(
                exception.StatusCode,
                0,
                exception.RequestCharge,
                exception.RetryAfter
            );
        }

        return new ExportCountAnswer(HttpStatusCode.OK, total, charge, null);
    }
}
