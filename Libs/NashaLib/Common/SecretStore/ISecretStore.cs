/*
 * Module Name
 *
 *      ISecretStore.cs
 *
 * Abstract
 *
 *      Where the site keeps a secret (the Pushover application token): Key
 *      Vault in Azure, a table in the local database for development, memory in
 *      tests. A secret is never returned to a browser or written to a log or
 *      the audit.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Threading;
using System.Threading.Tasks;

namespace NashaLib.Common;

public static class SecretNames
{
    public const string PushoverToken = "pushover-token";
}

public interface ISecretStore
{
    // A secret that was never set is a success with a null value; a store that
    // cannot be read is a failure.
    Task<Result<string?>> GetAsync(
        string name,
        CancellationToken cancellationToken
    );

    Task<Result> SetAsync(
        string name,
        string value,
        CancellationToken cancellationToken
    );
}
