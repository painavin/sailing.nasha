/*
 * Module Name
 *
 *      ProfileCredential.cs
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 2
 *
 * Abstract
 *
 *      A TokenCredential that points the Azure CLI at one login profile
 *      (AZURE_CONFIG_DIR) while it fetches a token. The variable is
 *      process-wide, so a lock covers the fetch and the old value is always put
 *      back.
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

namespace NashaLib.People.Sources.Entra;

public sealed class ProfileCredential(string? configDir, TokenCredential inner)
    : TokenCredential
{
    public const string ConfigDirVariable = "AZURE_CONFIG_DIR";

    private static readonly SemaphoreSlim _gate = new(1, 1);

    // A null configDir is the Azure CLI's default profile: the variable is
    // cleared for the fetch.
    public override AccessToken GetToken(
        TokenRequestContext requestContext,
        CancellationToken cancellationToken
    )
    {
        _gate.Wait(cancellationToken);
        string? previous = Environment.GetEnvironmentVariable(
            ConfigDirVariable
        );
        try
        {
            Environment.SetEnvironmentVariable(ConfigDirVariable, configDir);
            return inner.GetToken(requestContext, cancellationToken);
        }
        finally
        {
            Environment.SetEnvironmentVariable(ConfigDirVariable, previous);
            _gate.Release();
        }
    }

    public override async ValueTask<AccessToken> GetTokenAsync(
        TokenRequestContext requestContext,
        CancellationToken cancellationToken
    )
    {
        await _gate.WaitAsync(cancellationToken);
        string? previous = Environment.GetEnvironmentVariable(
            ConfigDirVariable
        );
        try
        {
            Environment.SetEnvironmentVariable(ConfigDirVariable, configDir);
            return await inner.GetTokenAsync(requestContext, cancellationToken);
        }
        finally
        {
            Environment.SetEnvironmentVariable(ConfigDirVariable, previous);
            _gate.Release();
        }
    }
}
