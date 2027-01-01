/*
 * Module Name
 *
 *      StorageOptions.cs
 *
 * Reference
 *
 *      docs/architecture/tech-stack.md section 8
 *      docs/architecture/tracking/position-data.md section 3
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *      docs/architecture/tracking/position-data.md section 9
 *      docs/architecture/common/storage.md section 1
 *
 * Abstract
 *
 *      Where each environment keeps its data: the provider (Memory or Sqlite
 *      for Local, Cosmos for Test and Prod), the Cosmos account and database,
 *      the storage account's blob endpoint and the Local SQLite file. Bound
 *      from Nasha:Storage (app settings Nasha__Storage__*, functionApp.bicep),
 *      validated at startup. Access to Azure is by managed identity, never
 *      keys.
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

namespace NashaLib.Common;

public enum StorageProvider
{
    Memory = 1,

    // A file on this machine; Local only.
    Sqlite = 2,
    Cosmos = 3,
}

public sealed class StorageOptions
{
    public const string SectionName = NashaOptions.SectionName + ":Storage";

    public const string DefaultCosmosDatabase = "nasha";

    // Container names are fixed by Infra/modules/cosmos.bicep and
    // storage.bicep, so they aren't settings.
    public const string LogbookContainer = "logbook";

    // Posts (blog, journal, recipes).
    public const string ContentContainer = "content";

    // Readings of counters and sensors (default time-to-live on).
    public const string ReadingsContainer = "readings";

    // GPS fixes.
    public const string TelemetryContainer = "telemetry";

    // The write-once blob container that is the record.
    public const string AuditContainer = "audit";

    // The Cosmos copy the audit search reads (filled again from the blobs).
    public const string AuditIndexContainer = "audit";

    // The private container for photos and PDFs.
    public const string MediaContainer = "media";

    // Raw payloads of position data, private and content-addressed.
    public const string RawContainer = "raw";

    public const string DefaultRawPath = LocalDbFolder + "/raw";

    public const string DefaultMediaPath = LocalDbFolder + "/media";

    // Defaults and the Sqlite rule: storage section 1.
    public const string DefaultSqlitePath = LocalDbFolder + "/nasha.db";

    // The private working folder, git-ignored.
    private const string LocalDbFolder =
        NashaDataFolder.Name + "/" + NashaDataFolder.LocalDbName;

    // Unset means the environment's default (Local: Memory; Test and Prod:
    // Cosmos). A string, so an unknown value is a validation failure.
    public string? Provider { get; set; }

    // Relative paths are under the repo root, so NashaWeb and NashaApp open the
    // same file from any folder.
    public string SqlitePath { get; set; } = DefaultSqlitePath;

    // Local with Sqlite: where the media files go; relative paths are under the
    // repo root like SqlitePath.
    public string MediaPath { get; set; } = DefaultMediaPath;

    // Local with Sqlite: where raw payloads go; relative paths are under the
    // repo root.
    public string RawPath { get; set; } = DefaultRawPath;

    // For example https://svnasha-cosmos.documents.azure.com:443/
    public Uri? CosmosEndpoint { get; set; }

    public string CosmosDatabase { get; set; } = DefaultCosmosDatabase;

    // For example https://svnashastorage.blob.core.windows.net/
    public Uri? BlobEndpoint { get; set; }

    // For example https://svnashastorage.queue.core.windows.net/ ; unset means
    // the blob endpoint's host with "queue" for "blob".
    public Uri? QueueEndpoint { get; set; }
}

public static class StorageProviders
{
    // Null when the text names no provider; an unset one is the environment's
    // default.
    public static StorageProvider? Resolve(
        string? text,
        NashaEnvironment? environment
    )
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return environment == NashaEnvironment.Local
                ? StorageProvider.Memory
                : StorageProvider.Cosmos;
        }

        foreach (StorageProvider candidate in Enum.GetValues<StorageProvider>())
        {
            if (
                string.Equals(
                    candidate.ToString(),
                    text.Trim(),
                    StringComparison.OrdinalIgnoreCase
                )
            )
            {
                return candidate;
            }
        }

        return null;
    }
}

public sealed class StorageOptionsValidator : IValidateOptions<StorageOptions>
{
    // The production accounts' names (Infra/main.bicep); only Prod may use them
    // (design rule 2).
    public const string ProductionCosmosAccount = "svnasha-cosmos";

    public const string ProductionStorageAccount = "svnashastorage";

    // Every Azure region name has one of these, and an environment name (the
    // Bicep suffix) must not.
    private static readonly string[] _regionWords =
    [
        "east",
        "west",
        "north",
        "south",
        "central",
    ];

    private readonly NashaEnvironment? _environment;

    // Null when the environment didn't parse: then it's treated as not Prod.
    public StorageOptionsValidator(NashaEnvironment? environment)
    {
        _environment = environment;
    }

    public ValidateOptionsResult Validate(string? name, StorageOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        List<string> failures = new();
        string providerKey =
            $"{StorageOptions.SectionName}:{nameof(StorageOptions.Provider)}";
        StorageProvider? provider = StorageProviders.Resolve(
            options.Provider,
            _environment
        );
        if (provider is null)
        {
            failures.Add(
                $"{providerKey} '{options.Provider}' isn't one of Memory, Sqlite or Cosmos."
            );
        }
        else if (_environment == NashaEnvironment.Local)
        {
            // Design rule 2: Local never reaches Azure.
            if (provider == StorageProvider.Cosmos)
            {
                failures.Add(
                    $"{providerKey} can't be Cosmos in Local (design rule 2); use Memory or Sqlite."
                );
            }

            if (
                provider == StorageProvider.Sqlite
                && string.IsNullOrWhiteSpace(options.SqlitePath)
            )
            {
                failures.Add(
                    $"{StorageOptions.SectionName}:{nameof(StorageOptions.SqlitePath)} must name the database file."
                );
            }

            if (
                provider == StorageProvider.Sqlite
                && string.IsNullOrWhiteSpace(options.MediaPath)
            )
            {
                failures.Add(
                    $"{StorageOptions.SectionName}:{nameof(StorageOptions.MediaPath)} must name the media folder."
                );
            }

            if (
                provider == StorageProvider.Sqlite
                && string.IsNullOrWhiteSpace(options.RawPath)
            )
            {
                failures.Add(
                    $"{StorageOptions.SectionName}:{nameof(StorageOptions.RawPath)} must name the raw payload folder."
                );
            }

            return failures.Count == 0
                ? ValidateOptionsResult.Success
                : ValidateOptionsResult.Fail(failures);
        }
        else if (provider != StorageProvider.Cosmos)
        {
            // Never a fallback to memory, and never a file on the host.
            failures.Add(
                $"{providerKey} '{provider}' is only for Local; Test and Prod use Cosmos."
            );
        }

        if (!IsHttpsEndpoint(options.CosmosEndpoint))
        {
            failures.Add(
                $"{StorageOptions.SectionName}:{nameof(StorageOptions.CosmosEndpoint)} must be the Cosmos account's https endpoint."
            );
        }
        else if (
            _environment != NashaEnvironment.Prod
            && IsProductionCosmos(options.CosmosEndpoint!)
        )
        {
            failures.Add(
                $"{StorageOptions.SectionName}:{nameof(StorageOptions.CosmosEndpoint)} is production's account; only Prod may use it."
            );
        }

        if (string.IsNullOrWhiteSpace(options.CosmosDatabase))
        {
            failures.Add(
                $"{StorageOptions.SectionName}:{nameof(StorageOptions.CosmosDatabase)} must name the database."
            );
        }

        if (!IsHttpsEndpoint(options.BlobEndpoint))
        {
            failures.Add(
                $"{StorageOptions.SectionName}:{nameof(StorageOptions.BlobEndpoint)} must be the storage account's https blob endpoint."
            );
        }
        else if (
            _environment != NashaEnvironment.Prod
            && IsProductionStorage(options.BlobEndpoint!)
        )
        {
            failures.Add(
                $"{StorageOptions.SectionName}:{nameof(StorageOptions.BlobEndpoint)} is production's account; only Prod may use it."
            );
        }

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }

    // The account itself, or one of its regional endpoints
    // (svnasha-cosmos-eastus2).
    public static bool IsProductionCosmos(Uri endpoint)
    {
        ArgumentNullException.ThrowIfNull(endpoint);

        string account = AccountOf(endpoint);
        if (account == ProductionCosmosAccount)
        {
            return true;
        }

        string? region = account.StartsWith(
            ProductionCosmosAccount + "-",
            StringComparison.Ordinal
        )
            ? account[(ProductionCosmosAccount.Length + 1)..]
            : null;
        // A region is one token of letters and digits (eastus2), so
        // svnasha-cosmos-test-eastus2 isn't one.
        return region is not null
            && region.All(char.IsAsciiLetterOrDigit)
            && _regionWords.Any(word =>
                region.Contains(word, StringComparison.Ordinal)
            );
    }

    // The account itself, or its read-only secondary.
    public static bool IsProductionStorage(Uri endpoint)
    {
        ArgumentNullException.ThrowIfNull(endpoint);

        string account = AccountOf(endpoint);
        return account == ProductionStorageAccount
            || account == ProductionStorageAccount + "-secondary";
    }

    private static string AccountOf(Uri endpoint) =>
        endpoint.Host.Split('.')[0].ToLowerInvariant();

    private static bool IsHttpsEndpoint(Uri? endpoint) =>
        endpoint is { IsAbsoluteUri: true }
        && endpoint.Scheme == Uri.UriSchemeHttps
        && endpoint.AbsolutePath == "/"
        && string.IsNullOrEmpty(endpoint.Query);
}
