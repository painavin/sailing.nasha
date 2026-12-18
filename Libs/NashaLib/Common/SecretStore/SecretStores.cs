/*
 * Module Name
 *
 *      SecretStores.cs
 *
 * Reference
 *
 *      docs/architecture/tech-stack.md section 8
 *
 * Abstract
 *
 *      The three secret stores: Key Vault in Azure, a `secrets` table in the
 *      local SQLite database for development (never production), memory for
 *      tests. A missing secret is a success with a null value; an unreadable
 *      store is a failure. A secret is never written to a log, an error or the
 *      audit.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Azure;
using Azure.Core;
using Azure.Identity;
using Azure.Security.KeyVault.Secrets;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;
using NashaLib.Settings;

namespace NashaLib.Common;

public sealed class SecretStoreOptions
{
    public const string SectionName = NashaOptions.SectionName + ":SecretStore";

    // The Key Vault's name (svnasha-kv...), not its address; set by
    // Infra/modules/functionApp.bicep as Nasha__SecretStore__VaultName.
    public string? VaultName { get; set; }
}

public sealed partial class SecretStoreOptionsValidator
    : IValidateOptions<SecretStoreOptions>
{
    // Key Vault names are 3 to 24 letters, digits and hyphens.
    [GeneratedRegex("^[A-Za-z][A-Za-z0-9-]{1,22}[A-Za-z0-9]$")]
    private static partial Regex VaultNamePattern();

    public ValidateOptionsResult Validate(
        string? name,
        SecretStoreOptions options
    )
    {
        ArgumentNullException.ThrowIfNull(options);

        return
            !string.IsNullOrWhiteSpace(options.VaultName)
            && VaultNamePattern().IsMatch(options.VaultName.Trim())
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(
                $"{SecretStoreOptions.SectionName}:{nameof(SecretStoreOptions.VaultName)} must be the Key Vault's name (3 to 24 letters, digits and hyphens)."
            );
    }
}

public sealed class InMemorySecretStore : ISecretStore
{
    private readonly object _gate = new();

    private readonly Dictionary<string, string> _values = new(
        StringComparer.Ordinal
    );

    public Task<Result<string?>> GetAsync(
        string name,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        Error? invalid = SecretNameChecks.Check(name);
        if (invalid is not null)
        {
            return Task.FromResult<Result<string?>>(invalid);
        }

        lock (_gate)
        {
            return Task.FromResult(
                Result.Success<string?>(_values.GetValueOrDefault(name))
            );
        }
    }

    public Task<Result> SetAsync(
        string name,
        string value,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        Error? invalid = SecretNameChecks.Check(name)
            ?? SecretNameChecks.CheckValue(value);
        if (invalid is not null)
        {
            return Task.FromResult<Result>(invalid);
        }

        lock (_gate)
        {
            _values[name] = value;
        }

        return Task.FromResult(Result.Success());
    }
}

internal static class SecretNameChecks
{
    // Key Vault's own rule for a secret name, applied to every store so a name
    // that works locally works in Azure.
    private static readonly Regex _name = new(
        "^[A-Za-z0-9-]{1,127}$",
        RegexOptions.CultureInvariant
    );

    public static Error? Check(string name) =>
        !string.IsNullOrEmpty(name) && _name.IsMatch(name)
            ? null
            : Error.Validation(
                "A secret's name is 1 to 127 letters, digits and hyphens."
            );

    public static Error? CheckValue(string value) =>
        string.IsNullOrWhiteSpace(value)
            ? Error.Validation("A secret's value cannot be empty.")
            : null;
}

// Local development only: the value is plain text in the developer's own
// database file, never in Test or Prod.
internal sealed class SqliteSecretStore(
    SqliteDatabase database,
    TimeProvider timeProvider
) : ISecretStore
{
    public async Task<Result<string?>> GetAsync(
        string name,
        CancellationToken cancellationToken
    )
    {
        Error? invalid = SecretNameChecks.Check(name);
        if (invalid is not null)
        {
            return invalid;
        }

        await using SqliteConnection connection = await database.OpenAsync(
            cancellationToken
        );
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM secrets WHERE name = $name";
        command.Parameters.AddWithValue("$name", name);
        object? found = await command.ExecuteScalarAsync(cancellationToken);
        return Result.Success<string?>(found as string);
    }

    public async Task<Result> SetAsync(
        string name,
        string value,
        CancellationToken cancellationToken
    )
    {
        Error? invalid = SecretNameChecks.Check(name)
            ?? SecretNameChecks.CheckValue(value);
        if (invalid is not null)
        {
            return invalid;
        }

        await using SqliteConnection connection = await database.OpenAsync(
            cancellationToken
        );
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText =
            "INSERT INTO secrets (name, value, updated_at) VALUES ($name, $value, $at) ON CONFLICT(name) DO UPDATE SET value = $value, updated_at = $at";
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$value", value);
        command.Parameters.AddWithValue(
            "$at",
            timeProvider
                .GetUtcNow()
                .ToUnixTimeMilliseconds()
                .ToString(CultureInfo.InvariantCulture)
        );
        await command.ExecuteNonQueryAsync(cancellationToken);
        return Result.Success();
    }
}

// The app's managed identity reads it (Key Vault Secrets User) and writes it
// with a custom set-secret-only role (Infra/modules/functionAppRoles.bicep).
public sealed class KeyVaultSecretStore : ISecretStore
{
    [FixedLimit(
        FixedLimitArea.Requests,
        "How long a secret read from Key Vault is kept in memory before it is read again",
        "seconds"
    )]
    public const int CacheSeconds = 60;

    private static readonly TimeSpan _cacheLifetime = TimeSpan.FromSeconds(
        CacheSeconds
    );

    private readonly SecretClient _client;

    private readonly TimeProvider _timeProvider;

    private readonly object _gate = new();

    private readonly Dictionary<
        string,
        (string? Value, DateTimeOffset At)
    > _cache = new(StringComparer.Ordinal);

    public KeyVaultSecretStore(
        IOptions<SecretStoreOptions> options,
        TokenCredential credential,
        TimeProvider timeProvider
    )
        : this(
            new SecretClient(VaultUri(options.Value), credential),
            timeProvider
        ) { }

    // For a test that supplies a client with a fake transport.
    internal KeyVaultSecretStore(SecretClient client, TimeProvider timeProvider)
    {
        _client = client;
        _timeProvider = timeProvider;
    }

    public async Task<Result<string?>> GetAsync(
        string name,
        CancellationToken cancellationToken
    )
    {
        Error? invalid = SecretNameChecks.Check(name);
        if (invalid is not null)
        {
            return invalid;
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        lock (_gate)
        {
            // A clock that went back makes the entry look new forever, so it
            // counts as expired.
            if (
                _cache.TryGetValue(
                    name,
                    out (string? Value, DateTimeOffset At) cached
                )
                && now >= cached.At
                && now - cached.At < _cacheLifetime
            )
            {
                return Result.Success<string?>(cached.Value);
            }
        }

        try
        {
            Response<KeyVaultSecret> response = await _client.GetSecretAsync(
                name,
                cancellationToken: cancellationToken
            );
            Remember(name, response.Value.Value, now);
            return Result.Success<string?>(response.Value.Value);
        }
        catch (RequestFailedException missing) when (missing.Status == 404)
        {
            Remember(name, null, now);
            return Result.Success<string?>(null);
        }
        catch (RequestFailedException failed)
        {
            // The status and Azure's code, never the response body.
            return Error.Conflict(
                $"The secret store (Key Vault) could not be read (HTTP {failed.Status}, {failed.ErrorCode})."
            );
        }
        catch (AuthenticationFailedException failed)
        {
            // The identity could not get a token: a failure result like any
            // other, never a throw out of an alarm path.
            return Error.Conflict(
                $"The secret store (Key Vault) could not be read: the identity could not sign in ({failed.GetType().Name})."
            );
        }
    }

    public async Task<Result> SetAsync(
        string name,
        string value,
        CancellationToken cancellationToken
    )
    {
        Error? invalid = SecretNameChecks.Check(name)
            ?? SecretNameChecks.CheckValue(value);
        if (invalid is not null)
        {
            return invalid;
        }

        try
        {
            await _client.SetSecretAsync(name, value, cancellationToken);
        }
        catch (RequestFailedException failed)
        {
            return Error.Conflict(
                $"The secret could not be saved to Key Vault (HTTP {failed.Status}, {failed.ErrorCode})."
            );
        }
        catch (AuthenticationFailedException failed)
        {
            return Error.Conflict(
                $"The secret could not be saved to Key Vault: the identity could not sign in ({failed.GetType().Name})."
            );
        }
        finally
        {
            // Cleared even on a failure, so a half-applied write is never
            // served from memory.
            lock (_gate)
            {
                _cache.Remove(name);
            }
        }

        return Result.Success();
    }

    private static Uri VaultUri(SecretStoreOptions options) =>
        new($"https://{options.VaultName?.Trim()}.vault.azure.net/");

    private void Remember(string name, string? value, DateTimeOffset at)
    {
        lock (_gate)
        {
            _cache[name] = (value, at);
        }
    }
}
