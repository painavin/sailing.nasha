/*
 * Module Name
 *
 *      PeopleAdmin.cs
 *
 * Abstract
 *
 *      The users verbs' shared operations over IEntraDirectory: reading the
 *      people and their roles, the sign-up window, and role changes with the
 *      last-Owner guard.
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
using NashaLib.Common;

namespace NashaLib.People;

public sealed record PeopleSnapshot(
    IReadOnlyList<DirectoryUser> Users,
    WebApp App,
    IReadOnlyList<RoleAssignment> Assignments
)
{
    public string? RoleId(string role) =>
        App.Roles.FirstOrDefault(candidate => candidate.Value == role)?.Id;

    // Role values, sorted; an id the app no longer defines is shown as the id.
    public IReadOnlyList<string> RolesOf(string userId) =>
        Assignments
            .Where(assignment => assignment.PrincipalId == userId)
            .Select(assignment =>
                App.Roles.FirstOrDefault(role =>
                    role.Id == assignment.AppRoleId
                )?.Value
                ?? assignment.AppRoleId
            )
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();

    public IReadOnlySet<string> OwnerIds()
    {
        string? ownerRoleId = RoleId("owner");
        return Assignments
            .Where(assignment => assignment.AppRoleId == ownerRoleId)
            .Select(assignment => assignment.PrincipalId)
            .ToHashSet();
    }
}

public sealed record RoleChange(
    IReadOnlyList<string> Add,
    IReadOnlyList<RoleAssignment> Remove
)
{
    public bool IsEmpty => Add.Count == 0 && Remove.Count == 0;
}

public sealed class PeopleAdmin(IEntraDirectory directory)
{
    public IEntraDirectory Directory { get; } = directory;

    public async Task<Result<PeopleSnapshot>> LoadAsync(
        CancellationToken cancellationToken
    )
    {
        WebApp? app = await Directory.FindWebAppAsync(
            UserRules.WebAppName,
            cancellationToken
        );
        if (app is null)
        {
            return Error.NotFound(
                $"The app registration '{UserRules.WebAppName}' was not found in the tenant."
            );
        }

        IReadOnlyList<DirectoryUser> users = await Directory.ListUsersAsync(
            cancellationToken
        );
        IReadOnlyList<RoleAssignment> assignments =
            await Directory.ListAssignmentsAsync(
                app.ServicePrincipalId,
                cancellationToken
            );
        return new PeopleSnapshot(users, app, assignments);
    }

    public async Task<Result<SignUpFlow>> GetFlowAsync(
        CancellationToken cancellationToken
    )
    {
        SignUpFlow? flow = await Directory.FindSignUpFlowAsync(
            UserRules.SignUpFlowName,
            cancellationToken
        );
        return flow is null
            ? Error.NotFound(
                $"The user flow '{UserRules.SignUpFlowName}' was not found in the tenant."
            )
            : flow;
    }

    // Sets the flag, then reads it back: the result says what the tenant now
    // says, never what was asked.
    public async Task<Result<SignUpFlow>> SetWindowAsync(
        bool open,
        CancellationToken cancellationToken
    )
    {
        Result<SignUpFlow> flow = await GetFlowAsync(cancellationToken);
        if (flow.IsFailure)
        {
            return flow;
        }

        await Directory.SetSignUpAllowedAsync(
            flow.Value.Id,
            open,
            cancellationToken
        );
        Result<SignUpFlow> reread = await GetFlowAsync(cancellationToken);
        if (reread.IsSuccess && reread.Value.IsSignUpAllowed != open)
        {
            return Error.Conflict(
                $"Sign-up is still {(reread.Value.IsSignUpAllowed ? "ON" : "OFF")} after asking for {(open ? "ON" : "OFF")}."
            );
        }

        return reread;
    }

    // One person, by email; none or several is an error.
    public static Result<DirectoryUser> FindPerson(
        IEnumerable<DirectoryUser> users,
        string email
    )
    {
        List<DirectoryUser> matches = users
            .Where(user => UserRules.HasEmail(user, email))
            .ToList();
        return matches.Count switch
        {
            1 => matches[0],
            0 => Error.NotFound("No one in the tenant has that email."),
            _ => Error.Validation(
                $"{matches.Count} accounts match that email; remove the extra ones in the Entra admin center first."
            ),
        };
    }

    public static Result<RoleChange> PlanAssign(
        PeopleSnapshot snapshot,
        DirectoryUser user,
        string role
    )
    {
        string? roleId = snapshot.RoleId(role);
        if (roleId is null)
        {
            return Error.NotFound(
                $"'{UserRules.WebAppName}' has no app role '{role}'."
            );
        }

        bool has = snapshot.Assignments.Any(assignment =>
            assignment.PrincipalId == user.Id && assignment.AppRoleId == roleId
        );
        return new RoleChange(has ? [] : [role], []);
    }

    public static Result<RoleChange> PlanUnassign(
        PeopleSnapshot snapshot,
        DirectoryUser user,
        string role
    )
    {
        string? roleId = snapshot.RoleId(role);
        if (roleId is null)
        {
            return Error.NotFound(
                $"'{UserRules.WebAppName}' has no app role '{role}'."
            );
        }

        List<RoleAssignment> mine = snapshot
            .Assignments.Where(assignment =>
                assignment.PrincipalId == user.Id
                && assignment.AppRoleId == roleId
            )
            .ToList();
        if (mine.Count == 0)
        {
            return Error.Validation(
                $"That person doesn't have the role '{role}'."
            );
        }

        return GuardLastOwner(snapshot, user, mine) is { } refused
            ? refused
            : new RoleChange([], mine);
    }

    public static Result<RoleChange> PlanSet(
        PeopleSnapshot snapshot,
        DirectoryUser user,
        string role
    )
    {
        string? roleId = snapshot.RoleId(role);
        if (roleId is null)
        {
            return Error.NotFound(
                $"'{UserRules.WebAppName}' has no app role '{role}'."
            );
        }

        List<RoleAssignment> mine = snapshot
            .Assignments.Where(assignment => assignment.PrincipalId == user.Id)
            .ToList();
        bool hasWanted = mine.Any(assignment => assignment.AppRoleId == roleId);
        List<RoleAssignment> drop = mine.Where(assignment =>
                assignment.AppRoleId != roleId
            )
            .ToList();
        return GuardLastOwner(snapshot, user, drop) is { } refused
            ? refused
            : new RoleChange(hasWanted ? [] : [role], drop);
    }

    // Refuses when the assignments being removed include the Owner role of the
    // only Owner; null means fine.
    public static Error? GuardLastOwner(
        PeopleSnapshot snapshot,
        DirectoryUser user,
        IEnumerable<RoleAssignment> removing
    )
    {
        string? ownerRoleId = snapshot.RoleId("owner");
        bool dropsOwner =
            ownerRoleId is not null
            && removing.Any(assignment => assignment.AppRoleId == ownerRoleId);
        IReadOnlySet<string> owners = snapshot.OwnerIds();
        return dropsOwner && owners.Contains(user.Id) && owners.Count == 1
            ? Error.Forbidden(
                "That is the last Owner; give another person the Owner role first."
            )
            : null;
    }

    // Adds before removing, so a failure part-way never leaves the person with
    // no role they had.
    public async Task<Result> ApplyAsync(
        PeopleSnapshot snapshot,
        DirectoryUser user,
        RoleChange change,
        CancellationToken cancellationToken
    )
    {
        foreach (string role in change.Add)
        {
            await Directory.AddAssignmentAsync(
                snapshot.App.ServicePrincipalId,
                user.Id,
                snapshot.RoleId(role)!,
                cancellationToken
            );
        }

        foreach (RoleAssignment assignment in change.Remove)
        {
            await Directory.RemoveAssignmentAsync(
                snapshot.App.ServicePrincipalId,
                assignment.Id,
                cancellationToken
            );
        }

        return Result.Success();
    }
}
