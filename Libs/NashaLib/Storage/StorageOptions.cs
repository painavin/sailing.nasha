/*
 * Module Name
 *
 *      StorageOptions.cs
 *
 * Abstract
 *
 *      Where Test and Prod keep their data: the Cosmos account and database, and the storage account's blob
 *      endpoint. Bound from Nasha:Storage (app settings Nasha__Storage__*, functionApp.bicep), validated at startup.
 *      Endpoints only: access is by managed identity, never keys.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;

using Microsoft.Extensions.Options;

namespace NashaLib.Storage;

public sealed class StorageOptions
{
    public const string SectionName = NashaOptions.SectionName + ":Storage";

    public const string DefaultCosmosDatabase = "nasha";

    // Container names are fixed by Infra/modules/cosmos.bicep and storage.bicep, so they aren't settings.
    public const string LogbookContainer = "logbook";

    public const string AuditContainer = "audit";

    // For example https://svnasha-cosmos.documents.azure.com:443/
    public Uri? CosmosEndpoint { get; set; }

    public string CosmosDatabase { get; set; } = DefaultCosmosDatabase;

    // For example https://svnashastorage.blob.core.windows.net/
    public Uri? BlobEndpoint { get; set; }
}

public sealed class StorageOptionsValidator : IValidateOptions<StorageOptions>
{
    // The production accounts' names (Infra/main.bicep); only Prod may use them (design rule 2).
    public const string ProductionCosmosAccount = "svnasha-cosmos";

    public const string ProductionStorageAccount = "svnashastorage";

    // Every Azure region name has one of these, and an environment name (the Bicep suffix) must not.
    private static readonly string[] _regionWords = ["east", "west", "north", "south", "central"];

    private readonly NashaEnvironment? _environment;

    // Null when the environment didn't parse: then it's treated as not Prod.
    public StorageOptionsValidator(NashaEnvironment? environment)
    {
        _environment = environment;
    }

    public ValidateOptionsResult Validate(string? name, StorageOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();
        if (!IsHttpsEndpoint(options.CosmosEndpoint))
        {
            failures.Add($"{StorageOptions.SectionName}:{nameof(StorageOptions.CosmosEndpoint)} must be the Cosmos account's https endpoint.");
        }
        else if (_environment != NashaEnvironment.Prod && IsProductionCosmos(options.CosmosEndpoint!))
        {
            failures.Add($"{StorageOptions.SectionName}:{nameof(StorageOptions.CosmosEndpoint)} is production's account; only Prod may use it.");
        }

        if (string.IsNullOrWhiteSpace(options.CosmosDatabase))
        {
            failures.Add($"{StorageOptions.SectionName}:{nameof(StorageOptions.CosmosDatabase)} must name the database.");
        }

        if (!IsHttpsEndpoint(options.BlobEndpoint))
        {
            failures.Add($"{StorageOptions.SectionName}:{nameof(StorageOptions.BlobEndpoint)} must be the storage account's https blob endpoint.");
        }
        else if (_environment != NashaEnvironment.Prod && IsProductionStorage(options.BlobEndpoint!))
        {
            failures.Add($"{StorageOptions.SectionName}:{nameof(StorageOptions.BlobEndpoint)} is production's account; only Prod may use it.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    // The account itself, or one of its regional endpoints (svnasha-cosmos-eastus2).
    public static bool IsProductionCosmos(Uri endpoint)
    {
        ArgumentNullException.ThrowIfNull(endpoint);

        var account = AccountOf(endpoint);
        if (account == ProductionCosmosAccount)
        {
            return true;
        }

        var region = account.StartsWith(ProductionCosmosAccount + "-", StringComparison.Ordinal)
            ? account[(ProductionCosmosAccount.Length + 1)..]
            : null;
        // A region is one token of letters and digits (eastus2), so svnasha-cosmos-test-eastus2 isn't one.
        return region is not null
            && region.All(char.IsAsciiLetterOrDigit)
            && _regionWords.Any(word => region.Contains(word, StringComparison.Ordinal));
    }

    // The account itself, or its read-only secondary.
    public static bool IsProductionStorage(Uri endpoint)
    {
        ArgumentNullException.ThrowIfNull(endpoint);

        var account = AccountOf(endpoint);
        return account == ProductionStorageAccount || account == ProductionStorageAccount + "-secondary";
    }

    private static string AccountOf(Uri endpoint) =>
        endpoint.Host.Split('.')[0].ToLowerInvariant();

    private static bool IsHttpsEndpoint(Uri? endpoint) =>
        endpoint is { IsAbsoluteUri: true } && endpoint.Scheme == Uri.UriSchemeHttps && endpoint.AbsolutePath == "/"
            && string.IsNullOrEmpty(endpoint.Query);
}
