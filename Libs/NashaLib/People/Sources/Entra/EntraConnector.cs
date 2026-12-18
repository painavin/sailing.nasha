/*
 * Module Name
 *
 *      EntraConnector.cs
 *
 * Abstract
 *
 *      Signs in to the svnasha tenant with the Owner's own Azure CLI login,
 *      kept in a separate profile folder, and checks the token belongs to that
 *      tenant before anything is read or written. Never prints a token.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Azure.Core;
using Azure.Identity;
using Microsoft.IdentityModel.JsonWebTokens;
using NashaLib.Common;
using NashaLib.Settings;

namespace NashaLib.People.Sources.Entra;

public sealed class EntraConnector(
    IPause pause,
    TimeProvider timeProvider,
    Func<string, string, TokenCredential>? credentialFactory = null
) : IEntraConnector
{
    public const string GraphScope = "https://graph.microsoft.com/.default";

    [FixedLimit(
        FixedLimitArea.Retries,
        "Longest wait for an Azure sign-in token or a directory call"
    )]
    public static readonly TimeSpan SignInTimeout = TimeSpan.FromSeconds(30);

    [FixedLimit(
        FixedLimitArea.Retries,
        "A cached directory token is renewed this long before it expires"
    )]
    private static readonly TimeSpan _refreshBefore = TimeSpan.FromMinutes(5);

    public static string LoginHelp(string configDir) =>
        $"Sign in to the svnasha tenant first, in its own profile folder:{Environment.NewLine}"
        + $"  bash:        AZURE_CONFIG_DIR={configDir} az login --allow-no-subscriptions --tenant <svnasha tenant id>{Environment.NewLine}"
        + $"  PowerShell:  $env:AZURE_CONFIG_DIR='{configDir}'; az login --allow-no-subscriptions --tenant <svnasha tenant id>{Environment.NewLine}"
        + $"Then pass --tenant or set {EntraOptions.TenantIdKey}.";

    // The token's tid must equal the tenant asked for; the ids are never put in
    // the message.
    public static Result CheckTenant(JsonWebToken token, string expectedTenant)
    {
        ArgumentNullException.ThrowIfNull(token);

        string? actual = token.TryGetPayloadValue("tid", out string? tid)
            ? tid
            : null;
        return string.Equals(
            actual,
            expectedTenant,
            StringComparison.OrdinalIgnoreCase
        )
            ? Result.Success()
            : Error.Forbidden(
                "The Azure CLI is signed in to a different tenant than the one asked for; nothing was done. Log in again with the svnasha tenant."
            );
    }

    public async Task<Result<IEntraDirectory>> ConnectAsync(
        UsersConnection connection,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(connection);

        string configDir = CliPaths.Expand(
            string.IsNullOrWhiteSpace(connection.ConfigDir)
                ? EntraOptions.DefaultConfigDir
                : connection.ConfigDir
        );
        if (!System.IO.Directory.Exists(configDir))
        {
            return Error.Forbidden(
                $"The Azure CLI profile folder '{configDir}' does not exist. {LoginHelp(configDir)}"
            );
        }

        if (string.IsNullOrWhiteSpace(connection.TenantId))
        {
            return Error.Validation(
                $"Say which tenant: pass --tenant or set {EntraOptions.TenantIdKey} (the svnasha tenant's id). {LoginHelp(configDir)}"
            );
        }

        string tenant = connection.TenantId.Trim();
        TokenCredential credential = credentialFactory?.Invoke(
            tenant,
            configDir
        ) ?? CreateCredential(tenant, configDir);
        AccessToken token;
        using CancellationTokenSource timeout =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(SignInTimeout);
        try
        {
            token = await credential.GetTokenAsync(
                new TokenRequestContext([GraphScope], tenantId: tenant),
                timeout.Token
            );
        }
        catch (OperationCanceledException)
            when (!cancellationToken.IsCancellationRequested)
        {
            return Error.Forbidden(
                $"Timed out after {SignInTimeout.TotalSeconds:0} seconds getting your sign-in token. {LoginHelp(configDir)}"
            );
        }
        catch (Exception exception)
            when (exception is not OperationCanceledException)
        {
            return Error.Forbidden(
                $"Could not get a Graph token from the Azure CLI profile '{configDir}'. {LoginHelp(configDir)}"
            );
        }

        JsonWebToken parsed = new JsonWebTokenHandler().ReadJsonWebToken(
            token.Token
        );
        Result checkedTenant = CheckTenant(parsed, tenant);
        if (checkedTenant.IsFailure)
        {
            return checkedTenant.Error;
        }

        SignedInAdmin admin = new(
            tenant,
            parsed.TryGetPayloadValue("oid", out string? oid)
                ? oid ?? string.Empty
                : string.Empty,
            parsed.TryGetPayloadValue("name", out string? name)
                ? name ?? string.Empty
                : string.Empty
        );
        CachedToken cache = new(credential, tenant, timeProvider);

#pragma warning disable CA2000 // Lives as long as the process: the verb ends it.
        HttpClient http = new() { Timeout = SignInTimeout };
#pragma warning restore CA2000
        return Result.Success<IEntraDirectory>(
            new GraphEntraDirectory(
                http,
                cache.GetAsync,
                admin,
                pause,
                timeProvider
            )
        );
    }

    private static TokenCredential CreateCredential(
        string tenant,
        string configDir
    ) =>
        new ProfileCredential(
            configDir,
            new AzureCliCredential(
                new AzureCliCredentialOptions
                {
                    TenantId = tenant,
                    ProcessTimeout = SignInTimeout,
                }
            )
        );

    // `az` costs a second per call, so a token is reused until five minutes
    // before it expires.
    private sealed class CachedToken(
        TokenCredential credential,
        string tenant,
        TimeProvider timeProvider
    )
    {
        private AccessToken _token;

        public async Task<string> GetAsync(CancellationToken cancellationToken)
        {
            if (
                string.IsNullOrEmpty(_token.Token)
                || _token.ExpiresOn - _refreshBefore <= timeProvider.GetUtcNow()
            )
            {
                _token = await credential.GetTokenAsync(
                    new TokenRequestContext([GraphScope], tenantId: tenant),
                    cancellationToken
                );
            }

            return _token.Token;
        }
    }
}

// Pauses between polls and retries: real time in NashaApp, instant in tests.
public sealed class TimeProviderPause(TimeProvider timeProvider) : IPause
{
    public Task PauseAsync(
        TimeSpan duration,
        CancellationToken cancellationToken
    ) => Task.Delay(duration, timeProvider, cancellationToken);
}
