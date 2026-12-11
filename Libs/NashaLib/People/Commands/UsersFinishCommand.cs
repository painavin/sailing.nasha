/*
 * Module Name
 *
 *      UsersFinishCommand.cs
 *
 * Abstract
 *
 *      "users finish": after a detached "users invite", gives the person their role and closes sign-up. Also holds the
 *      shared close routine (decisions #55, #59).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.CommandLine;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

using NashaLib.Common;


namespace NashaLib.People;

internal static class SignUpCloser
{
    public static readonly TimeSpan CloseLimit = TimeSpan.FromSeconds(60);

    // Always runs on a fresh token with its own limit, so Ctrl+C and timeouts can't stop the close.
    public static async Task<Result> CloseAsync(INashaConsole console, PeopleAdmin people)
    {
        await console.Out.WriteLineAsync("Closing sign-up...");
        using CancellationTokenSource limit = new(CloseLimit);
        Error? failure = null;
        try
        {
            Result<SignUpFlow> closed = await people.SetWindowAsync(false, limit.Token);
            if (closed.IsSuccess)
            {
                await console.Out.WriteLineAsync("Sign-up is OFF (checked by reading it back).");
                return Result.Success();
            }

            failure = closed.Error;
        }
        catch (Exception exception) when (exception is EntraDirectoryException or OperationCanceledException or HttpRequestException)
        {
            failure = Error.Conflict(exception.Message);
        }

        await console.Error.WriteLineAsync("WARNING: SIGN-UP MAY STILL BE ON. Close it now with: NashaApp users close-window --apply");
        return Error.Conflict($"Could not confirm that sign-up is closed ({failure.Message})");
    }
}

internal sealed class FinishOptions(UsersConnection connection, string email, string role)
{
    public UsersConnection Connection { get; } = connection;

    public string Email { get; } = email;

    public string Role { get; } = role;

    public bool Apply { get; init; }

    public bool Yes { get; init; }

    public bool KeepOpen { get; init; }
}

internal sealed class UsersFinishCommand(UsersSession session, INashaConsole console)
{
    public static Command Build(NashaCli cli)
    {
        UsersConnectionOptions connection = new();
        Option<string> email = UsersCommands.EmailOption();
        Option<string> role = UsersCommands.RoleOption();
        Option<bool> apply = UsersCommands.ApplyOption();
        Option<bool> yes = UsersCommands.YesOption();
        Option<bool> keepOpen = new("--keep-open") { Description = "Give the role but leave sign-up ON (for inviting several people)." };
        Command verb = new("finish", "After 'users invite': give the person their role and close sign-up (dry run unless --apply).")
        {
            email,
            role,
            apply,
            yes,
            keepOpen,
        };
        connection.AddTo(verb);
        cli.SetVerbAction<UsersFinishCommand>(
            verb,
            (command, parseResult, cancellationToken) => UsersCommands.Unless(
                cli,
                parseResult,
                () => command.RunAsync(
                    new FinishOptions(connection.Read(parseResult), parseResult.GetValue(email) ?? string.Empty, parseResult.GetValue(role) ?? string.Empty)
                    {
                        Apply = parseResult.GetValue(apply),
                        Yes = parseResult.GetValue(yes),
                        KeepOpen = parseResult.GetValue(keepOpen),
                    },
                    cancellationToken)),
            writes: parseResult => parseResult.GetValue(apply));
        return verb;
    }

    public Task<Result> RunAsync(FinishOptions options, CancellationToken cancellationToken)
    {
        Result<(string Email, string Role)> person = UsersCommands.ParsePerson(options.Email, options.Role);
        if (person.IsFailure)
        {
            return Task.FromResult<Result>(person.Error);
        }

        return session.GuardAsync(async () =>
        {
            Result<UsersConnected> connected = await session.ConnectAsync(options.Connection, cancellationToken);
            if (connected.IsFailure)
            {
                return connected;
            }

            Result<PeopleSnapshot> snapshot = await connected.Value.People.LoadAsync(cancellationToken);
            Result<SignUpFlow> flow = await connected.Value.People.GetFlowAsync(cancellationToken);
            if (snapshot.IsFailure)
            {
                return snapshot;
            }

            if (flow.IsFailure)
            {
                return flow;
            }

            if (snapshot.Value.RoleId(person.Value.Role) is null)
            {
                return Error.NotFound($"'{UserRules.WebAppName}' has no app role '{person.Value.Role}'.");
            }

            string emailText = person.Value.Email;
            if (!snapshot.Value.Users.Any(candidate => UserRules.HasEmail(candidate, person.Value.Email)))
            {
                await console.Out.WriteLineAsync($"{emailText} has not signed up yet. Nothing was changed.");
                await console.Out.WriteLineAsync("  Run 'users finish' again once they have signed up, or give up with: NashaApp users close-window --apply");
                await PrintStateAsync(flow.Value.IsSignUpAllowed);
                return Result.Success();
            }

            Result<DirectoryUser> user = PeopleAdmin.FindPerson(snapshot.Value.Users, person.Value.Email);
            if (user.IsFailure)
            {
                return user;
            }

            Result<RoleChange> change = PeopleAdmin.PlanAssign(snapshot.Value, user.Value, person.Value.Role);
            if (change.IsFailure)
            {
                return change;
            }

            string held = change.Value.IsEmpty ? $"they already hold '{person.Value.Role}'" : $"give them '{person.Value.Role}'";
            string closing = options.KeepOpen ? "leave sign-up as it is (--keep-open)" : "close sign-up";
            await console.Out.WriteLineAsync($"{emailText} has signed up. Plan: {held}, then {closing}.");
            if (!options.Apply)
            {
                await console.Out.WriteLineAsync("Dry run: nothing was changed. Add --apply to finish.");
                await PrintStateAsync(flow.Value.IsSignUpAllowed);
                return Result.Success();
            }

            return await ApplyAsync(options, (person.Value.Role, emailText), connected.Value, (snapshot.Value, user.Value, change.Value), flow.Value, cancellationToken);
        });
    }

    private async Task<Result> ApplyAsync(
        FinishOptions options, (string Role, string Email) person, UsersConnected connected, (PeopleSnapshot Snapshot, DirectoryUser User, RoleChange Change) plan,
        SignUpFlow flow, CancellationToken cancellationToken)
    {
        if (!plan.Change.IsEmpty)
        {
            Result confirmed = await session.ConfirmAsync($"This will give a role to {person.Email}.", "yes", options.Yes, cancellationToken);
            if (confirmed.IsFailure)
            {
                await PrintStateAsync(flow.IsSignUpAllowed);
                return confirmed;
            }

            try
            {
                await connected.People.ApplyAsync(plan.Snapshot, plan.User, plan.Change, cancellationToken);
            }
            catch (EntraDirectoryException exception)
            {
                await console.Error.WriteLineAsync($"error: {exception.Message}");
                await PrintStateAsync(flow.IsSignUpAllowed);
                return UsersSession.ToError(exception);
            }

            await console.Out.WriteLineAsync($"Role '{person.Role}' given.");
        }
        else
        {
            await console.Out.WriteLineAsync($"They already hold '{person.Role}'; nothing to give.");
        }

        if (options.KeepOpen)
        {
            await PrintStateAsync(flow.IsSignUpAllowed);
            return Result.Success();
        }

        Result closed = await SignUpCloser.CloseAsync(console, connected.People);
        if (closed.IsFailure)
        {
            return closed;
        }

        await console.Out.WriteLineAsync($"Tell {person.Email} to sign in again at {UserRules.AccountUrl}.");
        await PrintStateAsync(false);
        return Result.Success();
    }

    private Task PrintStateAsync(bool on) =>
        console.Out.WriteLineAsync(on ? "Sign-up is ON. Close it with: NashaApp users close-window --apply" : "Sign-up is OFF.");
}
