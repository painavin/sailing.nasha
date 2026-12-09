/*
 * Module Name
 *
 *      CosmosWarmUp.cs
 *
 * Abstract
 *
 *      First use of the singleton CosmosClient measured 6-9 s in production (2026-12-09); this pays it at host start.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Azure.Cosmos;

namespace NashaLib.Storage.Cosmos;

internal sealed class CosmosWarmUp(Container container) : IStorageWarmUp
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        // Token, account and container metadata, then a one-row query to open the data connections.
        await container.ReadContainerAsync(cancellationToken: cancellationToken);
        using var feed = container.GetItemQueryStreamIterator(
            new QueryDefinition("SELECT TOP 1 c.id FROM c"), requestOptions: new QueryRequestOptions { MaxItemCount = 1 });
        using var response = await feed.ReadNextAsync(cancellationToken);
        response.EnsureSuccessStatusCode();
    }
}
