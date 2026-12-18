/*
 * Module Name
 *
 *      UsersRoleCommands.cs
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 2
 *
 * Abstract
 *
 *      "users assign", "users unassign" and "users set-role": a person's app
 *      role assignments on svnasha-web. The last Owner can't lose the Owner
 *      role.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.CommandLine;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;

namespace NashaLib.People;

internal sealed class RoleChangeRequest(
    UsersConnection connection,
    string email,
    string role,
    string wording
)
{
    public UsersConnection Connection { get; } = connection;

    public string Email { get; } = email;

    public string Role { get; } = role;

    // "assign", "unassign" or "set the only role of", for the plan line.
    public string Wording { get; } = wording;

    public bool Apply { get; init; }

    public required Func<
        PeopleSnapshot,
        DirectoryUser,
        string,
        Result<RoleChange>
    > Plan { get; init; }
}

internal sealed class RoleChanger(UsersSession session, INashaConsole console)
{
    public Task<Result> RunAsync(
        RoleChangeRequest request,
        CancellationToken cancellationToken
    )
    {
        Result<(string Email, string Role)> person = UsersCommands.ParsePerson(
            request.Email,
            request.Role
        );
        if (person.IsFailure)
        {
            return Task.FromResult<Result>(person.Error);
        }

        return session.GuardAsync(async () =>
        {
            Result<UsersConnected> connected = await session.ConnectAsync(
                request.Connection,
                cancellationToken
            );
            if (connected.IsFailure)
            {
                return connected;
            }

            Result<PeopleSnapshot> snapshot =
                await connected.Value.People.LoadAsync(cancellationToken);
            if (snapshot.IsFailure)
            {
                return snapshot;
            }

            Result<DirectoryUser> user = PeopleAdmin.FindPerson(
                snapshot.Value.Users,
                person.Value.Email
            );
            if (user.IsFailure)
            {
                return user;
            }

            Result<RoleChange> change = request.Plan(
                snapshot.Value,
                user.Value,
                person.Value.Role
            );
            if (change.IsFailure)
            {
                return change;
            }

            IReadOnlyList<string> current = snapshot.Value.RolesOf(
                user.Value.Id
            );
            await console.Out.WriteLineAsync(
                $"{person.Value.Email} has: {(current.Count == 0 ? UserRules.GuestLabel : string.Join(", ", current))}"
            );
            await console.Out.WriteLineAsync(
                change.Value.IsEmpty
                    ? "Nothing to change."
                    : $"Would add: {Join(change.Value.Add)}; would remove: {Join(change.Value.Remove.Select(assignment => snapshot.Value.App.Roles.FirstOrDefault(role => role.Id == assignment.AppRoleId)?.Value ?? assignment.AppRoleId))}."
            );
            if (change.Value.IsEmpty)
            {
                return Result.Success();
            }

            if (!request.Apply)
            {
                await console.Out.WriteLineAsync(
                    "Dry run: nothing was changed. Add --apply to change it."
                );
                return Result.Success();
            }

            await connected.Value.People.ApplyAsync(
                snapshot.Value,
                user.Value,
                change.Value,
                cancellationToken
            );
            await console.Out.WriteLineAsync(
                "Done. Their current session keeps the old roles until they sign in again."
            );
            return Result.Success();
        });
    }

    private static string Join(
        System.Collections.Generic.IEnumerable<string> roles
    )
    {
        List<string> list = roles.ToList();
        return list.Count == 0 ? "nothing" : string.Join(", ", list);
    }
}

internal sealed class UsersAssignCommand(
    UsersSession session,
    INashaConsole console
)
{
    public static Command Build(NashaCli cli) =>
        RoleVerb.Build<UsersAssignCommand>(
            cli,
            "assign",
            "Give a person a role, keeping any they have (dry run unless --apply).",
            (command, request, cancellationToken) =>
                command.RunAsync(request, cancellationToken)
        );

    public Task<Result> RunAsync(
        RoleVerbInput input,
        CancellationToken cancellationToken
    ) =>
        new RoleChanger(session, console).RunAsync(
            new RoleChangeRequest(
                input.Connection,
                input.Email,
                input.Role,
                "give a role to"
            )
            {
                Apply = input.Apply,
                Plan = PeopleAdmin.PlanAssign,
            },
            cancellationToken
        );
}

internal sealed class UsersUnassignCommand(
    UsersSession session,
    INashaConsole console
)
{
    public static Command Build(NashaCli cli) =>
        RoleVerb.Build<UsersUnassignCommand>(
            cli,
            "unassign",
            "Take one role away from a person; refuses to remove the last Owner (dry run unless --apply).",
            (command, request, cancellationToken) =>
                command.RunAsync(request, cancellationToken)
        );

    public Task<Result> RunAsync(
        RoleVerbInput input,
        CancellationToken cancellationToken
    ) =>
        new RoleChanger(session, console).RunAsync(
            new RoleChangeRequest(
                input.Connection,
                input.Email,
                input.Role,
                "take a role from"
            )
            {
                Apply = input.Apply,
                Plan = PeopleAdmin.PlanUnassign,
            },
            cancellationToken
        );
}

internal sealed class UsersSetRoleCommand(
    UsersSession session,
    INashaConsole console
)
{
    public static Command Build(NashaCli cli) =>
        RoleVerb.Build<UsersSetRoleCommand>(
            cli,
            "set-role",
            "Replace all of a person's roles with this one; refuses to demote the last Owner (dry run unless --apply).",
            (command, request, cancellationToken) =>
                command.RunAsync(request, cancellationToken)
        );

    public Task<Result> RunAsync(
        RoleVerbInput input,
        CancellationToken cancellationToken
    ) =>
        new RoleChanger(session, console).RunAsync(
            new RoleChangeRequest(
                input.Connection,
                input.Email,
                input.Role,
                "replace all roles of"
            )
            {
                Apply = input.Apply,
                Plan = PeopleAdmin.PlanSet,
            },
            cancellationToken
        );
}

internal sealed record RoleVerbInput(
    UsersConnection Connection,
    string Email,
    string Role,
    bool Apply
);

internal static class RoleVerb
{
    public static Command Build<TVerb>(
        NashaCli cli,
        string name,
        string description,
        Func<TVerb, RoleVerbInput, CancellationToken, Task<Result>> run
    )
        where TVerb : notnull
    {
        UsersConnectionOptions connection = new();
        Option<string> email = UsersCommands.EmailOption();
        Option<string> role = UsersCommands.RoleOption();
        Option<bool> apply = UsersCommands.ApplyOption();
        Command verb = new(name, description) { email, role, apply };
        connection.AddTo(verb);
        cli.SetVerbAction<TVerb>(
            verb,
            (command, parseResult, cancellationToken) =>
                UsersCommands.Unless(cli, parseResult, () =>
                    run(
                        command,
                        new RoleVerbInput(
                            connection.Read(parseResult),
                            parseResult.GetValue(email) ?? string.Empty,
                            parseResult.GetValue(role) ?? string.Empty,
                            parseResult.GetValue(apply)
                        ),
                        cancellationToken
                    )
                ),
            writes: parseResult => parseResult.GetValue(apply)
        );
        return verb;
    }
}
