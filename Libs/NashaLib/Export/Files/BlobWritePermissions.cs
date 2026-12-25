/*
 * Module Name
 *
 *      BlobWritePermissions.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 13
 *
 * Abstract
 *
 *      Reads, before the import writes anything, whether the signed-in
 *      account may write blobs to the containers it will write to.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Azure;
using Azure.Core;
using Azure.ResourceManager;
using Azure.ResourceManager.Authorization;
using Azure.ResourceManager.Authorization.Models;
using Azure.ResourceManager.Resources;
using Microsoft.Extensions.Options;
using NashaLib.Common;

namespace NashaLib.Export;

// Containers the account cannot write to; Unreadable is true when the
// permissions could not be read at all (then Missing is empty).
public sealed record BlobWriteCheck(
    IReadOnlyList<string> Missing,
    bool Unreadable = false
);

public interface IBlobPermissionReader
{
    Task<BlobWriteCheck> CheckWriteAsync(
        IReadOnlyList<string> containers,
        CancellationToken cancellationToken
    );
}

// Local providers: nothing to check.
internal sealed class NoBlobPermissionReader : IBlobPermissionReader
{
    public Task<BlobWriteCheck> CheckWriteAsync(
        IReadOnlyList<string> containers,
        CancellationToken cancellationToken
    ) => Task.FromResult(new BlobWriteCheck([]));
}

internal static class BlobPermissionRules
{
    public const string WriteAction =
        "Microsoft.Storage/storageAccounts/blobServices/containers/blobs/write";

    // A data action is allowed when one permission lists a pattern that
    // matches it and the same permission's not-patterns do not.
    public static bool Allows(
        IEnumerable<(
            IEnumerable<string> Allowed,
            IEnumerable<string> Denied
        )> permissions,
        string action
    ) =>
        permissions.Any(permission =>
            permission.Allowed.Any(pattern => Matches(pattern, action))
            && !permission.Denied.Any(pattern => Matches(pattern, action))
        );

    // "*" matches any run of characters, case-insensitively.
    public static bool Matches(string pattern, string action)
    {
        string[] parts = pattern.Split('*');
        if (parts.Length == 1)
        {
            return string.Equals(
                pattern,
                action,
                StringComparison.OrdinalIgnoreCase
            );
        }

        if (!action.StartsWith(parts[0], StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        int at = parts[0].Length;
        for (int partIdx = 1; partIdx < parts.Length - 1; partIdx++)
        {
            int found = action.IndexOf(
                parts[partIdx],
                at,
                StringComparison.OrdinalIgnoreCase
            );
            if (found < 0)
            {
                return false;
            }

            at = found + parts[partIdx].Length;
        }

        string last = parts[^1];
        return action.Length - at >= last.Length
            && action.EndsWith(last, StringComparison.OrdinalIgnoreCase);
    }
}

// ARM "Permissions - List For Resource" through the official
// Azure.ResourceManager.Authorization package, one call per container.
internal sealed class AzureBlobPermissionReader(
    TokenCredential credential,
    IOptions<StorageOptions> storage
) : IBlobPermissionReader
{
    public async Task<BlobWriteCheck> CheckWriteAsync(
        IReadOnlyList<string> containers,
        CancellationToken cancellationToken
    )
    {
        string? account = storage.Value.BlobEndpoint?.Host.Split('.')[0];
        if (account is null)
        {
            return new BlobWriteCheck([], Unreadable: true);
        }

        try
        {
            ArmClient arm = new(credential);
            ResourceGroupResource? group = await FindGroupAsync(
                arm,
                account,
                cancellationToken
            );
            if (group is null)
            {
                return new BlobWriteCheck([], Unreadable: true);
            }

            List<string> missing = [];
            foreach (string container in containers)
            {
                List<(IEnumerable<string>, IEnumerable<string>)> permissions =
                [];
                await foreach (
                    RoleDefinitionPermission permission in group.GetAzurePermissionsForResourcesAsync(
                        "Microsoft.Storage",
                        $"storageAccounts/{account}/blobServices/default",
                        "containers",
                        container,
                        cancellationToken
                    )
                )
                {
                    permissions.Add(
                        (permission.DataActions, permission.NotDataActions)
                    );
                }

                if (
                    !BlobPermissionRules.Allows(
                        permissions,
                        BlobPermissionRules.WriteAction
                    )
                )
                {
                    missing.Add(container);
                }
            }

            return new BlobWriteCheck(missing);
        }
        catch (RequestFailedException exception)
            when (exception.Status is 401 or 403 or 404)
        {
            return new BlobWriteCheck([], Unreadable: true);
        }
    }

    private static async Task<ResourceGroupResource?> FindGroupAsync(
        ArmClient arm,
        string account,
        CancellationToken cancellationToken
    )
    {
        await foreach (
            SubscriptionResource subscription in arm.GetSubscriptions()
                .GetAllAsync(cancellationToken)
        )
        {
            await foreach (
                GenericResource resource in subscription.GetGenericResourcesAsync(
                    filter: $"name eq '{account}'",
                    cancellationToken: cancellationToken
                )
            )
            {
                string? group = resource.Id.ResourceGroupName;
                if (group is not null)
                {
                    return arm.GetResourceGroupResource(
                        ResourceGroupResource.CreateResourceIdentifier(
                            subscription.Data.SubscriptionId,
                            group
                        )
                    );
                }
            }
        }

        return null;
    }
}
