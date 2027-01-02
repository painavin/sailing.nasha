/*
 * Module Name
 *
 *      UsersReadCommands.cs
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 2
 *      docs/architecture/people/people.md section 5
 *
 * Abstract
 *
 *      The reading users verbs: "users status", "users list" and "users roles".
 *      None of them writes.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.CommandLine;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;

namespace NashaLib.People;

internal static class UsersCommands
{
    public const string Name = "users";

    public static Command Build(NashaCli cli) =>
        new(
            Name,
            "Manage the people of the website in the svnasha Entra tenant (see docs/architecture/people/people.md section 4)."
        )
        {
            UsersStatusCommand.Build(cli),
            UsersListCommand.Build(cli),
            UsersRolesCommand.Build(cli),
            UsersOpenWindowCommand.Build(cli),
            UsersCloseWindowCommand.Build(cli),
            UsersAssignCommand.Build(cli),
            UsersUnassignCommand.Build(cli),
            UsersSetRoleCommand.Build(cli),
            UsersDisableCommand.BuildDisable(cli),
            UsersDisableCommand.BuildEnable(cli),
            UsersCreateCommand.Build(cli),
        };

    public static Option<bool> ApplyOption() =>
        new("--apply")
        {
            Description = "Make the change. Without it this is a dry run.",
        };

    public static Option<string> EmailOption() =>
        new("--email")
        {
            Description = "The person's email address.",
            Required = true,
        };

    public static Option<string> RoleOption() =>
        new("--role")
        {
            Description =
                $"One of {string.Join(", ", UserRules.SiteRoles.Select(role => role.Name))}.",
            Required = true,
        };

    // The verbs have no --env, so naming one is an error rather than something
    // quietly ignored.
    public static Task<Result> Unless(
        NashaCli cli,
        ParseResult parseResult,
        Func<Task<Result>> run
    ) =>
        UsersSession.RefuseEnv(cli, parseResult) is { } refused
            ? Task.FromResult<Result>(refused)
            : run();

    // Validates --email and --role once for every verb that takes them.
    public static Result<(string Email, string Role)> ParsePerson(
        string? email,
        string? role
    )
    {
        if (!UserRules.TryNormaliseEmail(email, out string? normalised))
        {
            return Error.Validation(
                "--email must be a plain address such as name@example.com."
            );
        }

        if (UserRules.RefusalFor(role) is { } refusal)
        {
            return Error.Validation(refusal);
        }

        return UserRules.TryParseRole(role, out string? parsedRole)
            ? (normalised, parsedRole)
            : Error.Validation(
                $"--role must be one of {string.Join(", ", UserRules.SiteRoles.Select(candidate => candidate.Name))}."
            );
    }
}

internal sealed class UsersStatusCommand(
    UsersSession session,
    INashaConsole console
)
{
    public static Command Build(NashaCli cli)
    {
        UsersConnectionOptions connection = new();
        Command verb = new(
            "status",
            "Check the tenant, whether sign-up is open, and how many people hold each role."
        );
        connection.AddTo(verb);
        cli.SetVerbAction<UsersStatusCommand>(
            verb,
            (command, parseResult, cancellationToken) =>
                UsersCommands.Unless(cli, parseResult, () =>
                    command.RunAsync(
                        connection.Read(parseResult),
                        cancellationToken
                    )
                )
        );
        return verb;
    }

    public Task<Result> RunAsync(
        UsersConnection connection,
        CancellationToken cancellationToken
    ) =>
        session.GuardAsync(async () =>
        {
            Result<UsersConnected> connected = await session.ConnectAsync(
                connection,
                cancellationToken
            );
            if (connected.IsFailure)
            {
                return connected;
            }

            Result<SignUpFlow> flow = await connected.Value.People.GetFlowAsync(
                cancellationToken
            );
            Result<PeopleSnapshot> snapshot =
                await connected.Value.People.LoadAsync(cancellationToken);
            if (flow.IsFailure)
            {
                return flow;
            }

            if (snapshot.IsFailure)
            {
                return snapshot;
            }

            if (flow.Value.IsSignUpAllowed)
            {
                await console.Out.WriteLineAsync(
                    "WARNING: sign-up is ON. Anyone can create an account (they still get no access without a role)."
                );
                await console.Out.WriteLineAsync(
                    "         Once the person has signed up and has their role, close it with: NashaApp users close-window --apply"
                );
            }
            else
            {
                await console.Out.WriteLineAsync("Sign-up: OFF");
            }

            await console.Out.WriteLineAsync(
                $"People: {snapshot.Value.Users.Count}"
            );
            foreach (SiteRoleInfo role in UserRules.SiteRoles)
            {
                int count = snapshot.Value.Users.Count(user =>
                    snapshot.Value.RolesOf(user.Id).Contains(role.Name)
                );
                await console.Out.WriteLineAsync($"  {role.Name, -13}{count}");
            }

            List<DirectoryUser> roleless = snapshot
                .Value.Users.Where(user =>
                    snapshot.Value.RolesOf(user.Id).Count == 0
                )
                .ToList();
            await console.Out.WriteLineAsync(
                $"  {UserRules.GuestInfo.Name, -13}{roleless.Count(user => !UserRules.IsTenantAdmin(user))}"
            );
            await console.Out.WriteLineAsync(
                $"  {UserRules.TenantAdminName, -13}{roleless.Count(UserRules.IsTenantAdmin)}"
            );
            return Result.Success();
        });
}

internal sealed class UsersListCommand(
    UsersSession session,
    INashaConsole console
)
{
    public static Command Build(NashaCli cli)
    {
        UsersConnectionOptions connection = new();
        // Always full now; the flag stays so existing scripts keep working.
        Option<bool> showEmail = new("--show-email")
        {
            Description =
                "No effect: whole email addresses are always shown (kept so existing scripts work).",
        };
        Command verb = new(
            "list",
            "List the people: name, created, type, how they sign in, whether the account is enabled, roles."
        )
        {
            showEmail,
        };
        connection.AddTo(verb);
        cli.SetVerbAction<UsersListCommand>(
            verb,
            (command, parseResult, cancellationToken) =>
                UsersCommands.Unless(cli, parseResult, () =>
                    command.RunAsync(
                        connection.Read(parseResult),
                        cancellationToken
                    )
                )
        );
        return verb;
    }

    public Task<Result> RunAsync(
        UsersConnection connection,
        CancellationToken cancellationToken
    ) =>
        session.GuardAsync(async () =>
        {
            Result<UsersConnected> connected = await session.ConnectAsync(
                connection,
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

            List<string[]> rows = snapshot
                .Value.Users.OrderBy(user => user.CreatedAt)
                .Select(user =>
                {
                    string? email = UserRules.EmailOf(user);
                    IReadOnlyList<string> roles = snapshot.Value.RolesOf(
                        user.Id
                    );
                    return new[]
                    {
                        user.DisplayName ?? "(none)",
                        email is null ? "(no email)" : email,
                        user.CreatedAt?.ToString(
                            "yyyy-MM-dd",
                            CultureInfo.InvariantCulture
                        ) ?? "?",
                        user.UserType ?? "?",
                        UserRules.Describe(UserRules.Classify(user)),
                        user.AccountEnabled ? "enabled" : "disabled",
                        roles.Count > 0 ? string.Join(",", roles)
                        : UserRules.IsTenantAdmin(user)
                            ? UserRules.TenantAdminLabel
                        : UserRules.GuestLabel,
                    };
                })
                .ToList();
            string[] header =
            [
                "Name",
                "Email",
                "Created",
                "Type",
                "Sign-in",
                "Account",
                "Roles",
            ];
            int[] widths = header
                .Select(
                    (title, columnIdx) =>
                        Math.Max(
                            title.Length,
                            rows.Select(row => row[columnIdx].Length)
                                .DefaultIfEmpty(0)
                                .Max()
                        )
                )
                .ToArray();
            await console.Out.WriteLineAsync(Line(header, widths));
            foreach (string[]? row in rows)
            {
                await console.Out.WriteLineAsync(Line(row, widths));
            }

            await console.Out.WriteLineAsync(
                $"{rows.Count} people, {rows.Count(row => row[6] == UserRules.GuestLabel)} guests (signed in, no role)."
            );
            return Result.Success();
        });

    private static string Line(
        IReadOnlyList<string> cells,
        IReadOnlyList<int> widths
    ) =>
        string.Join(
                "  ",
                cells.Select(
                    (cell, columnIdx) => cell.PadRight(widths[columnIdx])
                )
            )
            .TrimEnd();
}

// Offline: the roles are fixed by the app, so no sign-in is needed.
internal sealed class UsersRolesCommand(INashaConsole console)
{
    public static Command Build(NashaCli cli)
    {
        Command verb = new(
            "roles",
            "Show the roles a person can be given and what each one means (no sign-in needed)."
        );
        cli.SetVerbAction<UsersRolesCommand>(
            verb,
            (command, parseResult, cancellationToken) =>
                UsersCommands.Unless(cli, parseResult, () =>
                    command.RunAsync(cancellationToken)
                )
        );
        return verb;
    }

    public async Task<Result> RunAsync(CancellationToken cancellationToken)
    {
        foreach (SiteRoleInfo role in UserRules.SiteRoles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await console.Out.WriteLineAsync($"{role.Name, -13}{role.Meaning}");
        }

        await console.Out.WriteLineAsync(
            $"{UserRules.GuestInfo.Name, -13}{UserRules.GuestInfo.Meaning}"
        );

        return Result.Success();
    }
}
