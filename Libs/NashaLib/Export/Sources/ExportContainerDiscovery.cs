/*
 * Module Name
 *
 *      ExportContainerDiscovery.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 4.1
 *
 * Abstract
 *
 *      The containers that really exist, asked of Cosmos and Blob Storage
 *      (Test and Prod), or taken from the catalog (Local has no others).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Azure.Cosmos;

namespace NashaLib.Export;

internal sealed class AzureExportContainerDiscovery(
    CosmosClient cosmos,
    string database,
    BlobServiceClient blobs
) : IExportContainerDiscovery
{
    public async Task<IReadOnlyList<string>> ListCosmosContainersAsync(
        CancellationToken cancellationToken
    )
    {
        List<string> names = [];
        using FeedIterator<ContainerProperties> iterator = cosmos
            .GetDatabase(database)
            .GetContainerQueryIterator<ContainerProperties>();
        while (iterator.HasMoreResults)
        {
            foreach (
                ContainerProperties found in await iterator.ReadNextAsync(
                    cancellationToken
                )
            )
            {
                names.Add(found.Id);
            }
        }

        return names;
    }

    public async Task<IReadOnlyList<string>> ListBlobContainersAsync(
        CancellationToken cancellationToken
    )
    {
        List<string> names = [];
        await foreach (
            BlobContainerItem found in blobs.GetBlobContainersAsync(
                cancellationToken: cancellationToken
            )
        )
        {
            names.Add(found.Name);
        }

        return names;
    }
}

// Local has only the containers the catalog names.
internal sealed class LocalExportContainerDiscovery : IExportContainerDiscovery
{
    public Task<IReadOnlyList<string>> ListCosmosContainersAsync(
        CancellationToken cancellationToken
    ) =>
        Task.FromResult<IReadOnlyList<string>>(
            ExportCatalog.Included(CatalogStore.Cosmos).ToList()
        );

    public Task<IReadOnlyList<string>> ListBlobContainersAsync(
        CancellationToken cancellationToken
    ) =>
        Task.FromResult<IReadOnlyList<string>>(
            ExportCatalog.Included(CatalogStore.Blob).ToList()
        );
}

// A test double with the containers it is given.
public sealed class FixedExportContainerDiscovery(
    IReadOnlyList<string> cosmos,
    IReadOnlyList<string> blobs
) : IExportContainerDiscovery
{
    public Task<IReadOnlyList<string>> ListCosmosContainersAsync(
        CancellationToken cancellationToken
    ) => Task.FromResult(cosmos);

    public Task<IReadOnlyList<string>> ListBlobContainersAsync(
        CancellationToken cancellationToken
    ) => Task.FromResult(blobs);
}
