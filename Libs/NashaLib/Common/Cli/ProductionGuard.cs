/*
 * Module Name
 *
 *      ProductionGuard.cs
 *
 * Abstract
 *
 *      Makes a person type "prod" before any NashaApp verb runs against
 *      production (design rule 2), and, for a verb that writes, checks that the
 *      signed-in Azure identity is the owner's (NASHA_OWNER_OBJECT_ID).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Threading;
using System.Threading.Tasks;
using Azure.Core;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;

namespace NashaLib.Common;

// OwnerObjectId is the owner's Entra object id
// (`az ad signed-in-user show --query id -o tsv`); NashaApp binds it from
// NASHA_OWNER_OBJECT_ID.
public sealed class ProductionGuardOptions
{
    public const string OwnerObjectIdKey = "NASHA_OWNER_OBJECT_ID";

    public string? OwnerObjectId { get; set; }

    // Longest wait for the Azure sign-in token.
    public TimeSpan AzureTimeout { get; set; } = TimeSpan.FromSeconds(30);
}

public sealed class ProductionGuard(
    INashaConsole console,
    TokenCredential credential,
    IOptions<ProductionGuardOptions> options
)
{
    public const string ConfirmationWord = "prod";

    private static readonly string[] _identityScopes =
    [
        "https://management.azure.com/.default",
    ];

    // The object id of the identity that passed the owner check this run; null
    // until a writing Prod run passes it.
    public string? VerifiedObjectId { get; private set; }

    public Task<Result> ConfirmAsync(
        NashaEnvironment environment,
        CancellationToken cancellationToken
    ) => ConfirmAsync(environment, writes: false, cancellationToken);

    // A writing verb on Prod must also run as the owner: a local sanity check
    // of the token's oid, not authorization (Azure RBAC is).
    public async Task<Result> ConfirmAsync(
        NashaEnvironment environment,
        bool writes,
        CancellationToken cancellationToken
    )
    {
        if (environment != NashaEnvironment.Prod)
        {
            return Result.Success();
        }

        if (!console.IsInputInteractive)
        {
            return Error.Forbidden(
                "--env prod needs an interactive confirmation, but input is redirected."
            );
        }

        await console.Out.WriteAsync(
            $"This acts on PRODUCTION data. Type '{ConfirmationWord}' to continue: "
        );
        string? answer = await console.ReadLineAsync(cancellationToken);

        if (
            !string.Equals(
                answer?.Trim(),
                ConfirmationWord,
                StringComparison.Ordinal
            )
        )
        {
            return Error.Forbidden(
                "Production was not confirmed; nothing was done."
            );
        }

        // The prompt comes first, so a slow sign-in never looks like a hang
        // before it.
        return writes
            ? await CheckIdentityAsync(cancellationToken)
            : Result.Success();
    }

    // Neither the expected id nor the signed-in one is ever put in a message.
    private async Task<Result> CheckIdentityAsync(
        CancellationToken cancellationToken
    )
    {
        string? expected = options.Value.OwnerObjectId?.Trim();
        if (string.IsNullOrEmpty(expected))
        {
            return Error.Forbidden(
                $"Writing to production needs {ProductionGuardOptions.OwnerObjectIdKey} set to your Entra object id (az ad signed-in-user show --query id -o tsv)."
            );
        }

        await console.Out.WriteLineAsync("Checking your Azure sign-in...");
        string? signedIn;
        using CancellationTokenSource timeout =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(options.Value.AzureTimeout);
        try
        {
            AccessToken token = await credential.GetTokenAsync(
                new TokenRequestContext(_identityScopes),
                timeout.Token
            );
            signedIn = new JsonWebTokenHandler()
                .ReadJsonWebToken(token.Token)
                .TryGetPayloadValue("oid", out string? oid)
                ? oid
                : null;
        }
        catch (OperationCanceledException)
            when (!cancellationToken.IsCancellationRequested)
        {
            return Error.Forbidden(
                $"Timed out after {options.Value.AzureTimeout.TotalSeconds:0} seconds getting your Azure sign-in token. Check that you ran 'az login' and that the Azure CLI responds."
            );
        }
        catch (Exception exception)
            when (exception is not OperationCanceledException)
        {
            return Error.Forbidden(
                "Could not read your Azure sign-in. Check that the Azure CLI ('az') is installed and that you ran 'az login'."
            );
        }

        if (
            string.Equals(
                signedIn,
                expected,
                StringComparison.OrdinalIgnoreCase
            )
        )
        {
            VerifiedObjectId = signedIn;
            await console.Out.WriteLineAsync("Done.");
            return Result.Success();
        }

        return Error.Forbidden(
            $"The signed-in Azure identity is not the owner in {ProductionGuardOptions.OwnerObjectIdKey}; nothing was done."
        );
    }
}
