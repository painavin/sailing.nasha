/*
 * Module Name
 *
 *      IEntraDirectory.cs
 *
 * Abstract
 *
 *      The seam between the users verbs and Microsoft Graph, so verbs never see
 *      HTTP and tests use a fake.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;

namespace NashaLib.People;

// Methods throw EntraDirectoryException for Graph failures; "not found" lookups
// return null.
public interface IEntraDirectory
{
    Task<TenantContext> GetContextAsync(CancellationToken cancellationToken);

    Task<SignUpFlow?> FindSignUpFlowAsync(
        string displayName,
        CancellationToken cancellationToken
    );

    Task SetSignUpAllowedAsync(
        string flowId,
        bool allowed,
        CancellationToken cancellationToken
    );

    Task<IReadOnlyList<DirectoryUser>> ListUsersAsync(
        CancellationToken cancellationToken
    );

    Task<DirectoryUser> CreateUserAsync(
        NewMember member,
        CancellationToken cancellationToken
    );

    // Disables or enables the account; nothing in this interface deletes one.
    Task SetAccountEnabledAsync(
        string userId,
        bool enabled,
        CancellationToken cancellationToken
    );

    Task<WebApp?> FindWebAppAsync(
        string displayName,
        CancellationToken cancellationToken
    );

    Task<IReadOnlyList<RoleAssignment>> ListAssignmentsAsync(
        string servicePrincipalId,
        CancellationToken cancellationToken
    );

    Task<RoleAssignment> AddAssignmentAsync(
        string servicePrincipalId,
        string userId,
        string appRoleId,
        CancellationToken cancellationToken
    );

    Task RemoveAssignmentAsync(
        string servicePrincipalId,
        string assignmentId,
        CancellationToken cancellationToken
    );
}

// Where, and as whom, the verbs talk to the tenant. Null values fall back to
// the options and then the defaults.
public sealed record UsersConnection(string? TenantId, string? ConfigDir);

public interface IEntraConnector
{
    Task<Result<IEntraDirectory>> ConnectAsync(
        UsersConnection connection,
        CancellationToken cancellationToken
    );
}

// Pauses between polls; real time in NashaApp, instant in tests.
public interface IPause
{
    Task PauseAsync(TimeSpan duration, CancellationToken cancellationToken);
}
