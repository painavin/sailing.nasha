/*
 * Module Name
 *
 *      CosmosLogbookStoreContractFacts.cs
 *
 * Abstract
 *
 *      The Cosmos store keeps the shared store contract: always over the fake
 *      container, and against a real Cosmos container when
 *      NASHA_COSMOS_TEST_ENDPOINT is set (CI has no emulator, so it skips
 *      there).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Azure.Identity;
using Microsoft.Azure.Cosmos;
using NashaLib.Common;
using NashaLib.Logbook;

namespace NashaLib.Tests;

public class CosmosLogbookStoreContractFacts : LogbookStoreContract
{
    protected override ILogbookStore CreateStore() =>
        new CosmosLogbookStore(new FakeLogbookDocuments(), TimeProvider.System);
}

// Signs in as you (az login); the container must already exist (cosmos.bicep),
// with your Cosmos data role on it.
[RequiresEnvironmentVariable(EndpointVariable)]
public sealed class LiveCosmosLogbookStoreContractFacts
    : LogbookStoreContract,
        IDisposable
{
    public const string EndpointVariable = "NASHA_COSMOS_TEST_ENDPOINT";

    public const string DatabaseVariable = "NASHA_COSMOS_TEST_DATABASE";

    public const string ContainerVariable = "NASHA_COSMOS_TEST_CONTAINER";

    // Production data never hosts test records (design rule 2), so anything
    // named like it is refused.
    private const string ProductionAccountPrefix = "svnasha-cosmos";

    private readonly string _run = $"test-{LogbookIds.NewId()}";

    private CosmosClient? _client;

    protected override string Real => $"{_run}-nasha";

    protected override string Simulated => $"{_run}-sim";

    protected override ILogbookStore CreateStore()
    {
        Uri endpoint = new(
            Environment.GetEnvironmentVariable(EndpointVariable)!
        );
        if (IsRefused(endpoint))
        {
            throw new InvalidOperationException(
                $"{EndpointVariable} looks like production ({ProductionAccountPrefix}*); use a test account."
            );
        }

        _client = new CosmosClient(
            endpoint.AbsoluteUri,
            new DefaultAzureCredential()
        );
        Container container = _client.GetContainer(
            Environment.GetEnvironmentVariable(DatabaseVariable)
                ?? StorageOptions.DefaultCosmosDatabase,
            Environment.GetEnvironmentVariable(ContainerVariable)
                ?? StorageOptions.LogbookContainer
        );
        return new CosmosLogbookStore(
            new CosmosLogbookContainer(container),
            TimeProvider.System
        );
    }

    // Every record a test made is in this run's two vessel partitions; deleting
    // their projects removes the rest.
    public override async Task DisposeAsync()
    {
        if (_client is null)
        {
            return;
        }

        foreach (string? vesselId in new[] { Real, Simulated })
        {
            foreach (
                Versioned<Project> project in await Store.ListProjectsAsync(
                    vesselId,
                    CancellationToken.None
                )
            )
            {
                await Store.DeleteProjectAsync(
                    vesselId,
                    project.Value.Id,
                    project.ETag,
                    CancellationToken.None
                );
            }
        }
    }

    public void Dispose() => _client?.Dispose();

    // Any svnasha-cosmos* account: production, its regional endpoints, and the
    // copies the Bicep would make.
    internal static bool IsRefused(Uri endpoint) =>
        endpoint.Host.StartsWith(
            ProductionAccountPrefix,
            StringComparison.OrdinalIgnoreCase
        );
}
