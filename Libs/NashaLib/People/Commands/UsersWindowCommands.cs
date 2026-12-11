/*
 * Module Name
 *
 *      UsersWindowCommands.cs
 *
 * Abstract
 *
 *      "users open-window" and "users close-window": turn sign-up on or off in the svnasha-signin user flow, read it back
 *      and report what the tenant now says (decision #55).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.CommandLine;
using System.Threading;
using System.Threading.Tasks;

using NashaLib.Common;


namespace NashaLib.People;

internal sealed class WindowRequest(UsersConnection connection, bool open)
{
    public UsersConnection Connection { get; } = connection;

    public bool Open { get; } = open;

    public bool Apply { get; init; }

    public bool Yes { get; init; }
}

internal sealed class WindowToggle(UsersSession session, INashaConsole console)
{
    public async Task<Result> RunAsync(WindowRequest request, CancellationToken cancellationToken)
    {
        (UsersConnection? connection, bool open, bool apply, bool yes) = (request.Connection, request.Open, request.Apply, request.Yes);
        string word = open ? "ON" : "OFF";
        return await session.GuardAsync(async () =>
        {
            Result<UsersConnected> connected = await session.ConnectAsync(connection, cancellationToken);
            if (connected.IsFailure)
            {
                return connected;
            }

            Result<SignUpFlow> flow = await connected.Value.People.GetFlowAsync(cancellationToken);
            if (flow.IsFailure)
            {
                return flow;
            }

            await console.Out.WriteLineAsync($"Sign-up is now {(flow.Value.IsSignUpAllowed ? "ON" : "OFF")}; this would turn it {word}.");
            if (!apply)
            {
                await console.Out.WriteLineAsync("Dry run: nothing was changed. Add --apply to change it.");
                return Result.Success();
            }

            // Closing never asks: leaving it open is the risk.
            Result confirmed = open ? await session.ConfirmAsync($"This opens sign-up to anyone.", "yes", yes, cancellationToken) : Result.Success();
            if (confirmed.IsFailure)
            {
                return confirmed;
            }

            Result<SignUpFlow> changed = await connected.Value.People.SetWindowAsync(open, cancellationToken);
            if (changed.IsFailure)
            {
                return changed;
            }

            await console.Out.WriteLineAsync($"Sign-up is {word} (checked by reading it back).");
            if (open)
            {
                await console.Out.WriteLineAsync("Remember to close it again: NashaApp users close-window --apply");
            }

            return Result.Success();
        });
    }
}

internal sealed class UsersOpenWindowCommand(UsersSession session, INashaConsole console)
{
    public static Command Build(NashaCli cli)
    {
        UsersConnectionOptions connection = new();
        Option<bool> apply = UsersCommands.ApplyOption();
        Option<bool> yes = UsersCommands.YesOption();
        Command verb = new("open-window", "Turn sign-up ON in the svnasha-signin user flow (dry run unless --apply).") { apply, yes };
        connection.AddTo(verb);
        cli.SetVerbAction<UsersOpenWindowCommand>(
            verb,
            (command, parseResult, cancellationToken) => UsersCommands.Unless(
                cli, parseResult, () => command.RunAsync(connection.Read(parseResult), parseResult.GetValue(apply), parseResult.GetValue(yes), cancellationToken)),
            writes: parseResult => parseResult.GetValue(apply));
        return verb;
    }

    public Task<Result> RunAsync(UsersConnection connection, bool apply, bool yes, CancellationToken cancellationToken) =>
        new WindowToggle(session, console).RunAsync(new WindowRequest(connection, open: true) { Apply = apply, Yes = yes }, cancellationToken);
}

internal sealed class UsersCloseWindowCommand(UsersSession session, INashaConsole console)
{
    public static Command Build(NashaCli cli)
    {
        UsersConnectionOptions connection = new();
        Option<bool> apply = UsersCommands.ApplyOption();
        Command verb = new("close-window", "Turn sign-up OFF in the svnasha-signin user flow (dry run unless --apply).") { apply };
        connection.AddTo(verb);
        cli.SetVerbAction<UsersCloseWindowCommand>(
            verb,
            (command, parseResult, cancellationToken) => UsersCommands.Unless(
                cli, parseResult, () => command.RunAsync(connection.Read(parseResult), parseResult.GetValue(apply), cancellationToken)),
            writes: parseResult => parseResult.GetValue(apply));
        return verb;
    }

    public Task<Result> RunAsync(UsersConnection connection, bool apply, CancellationToken cancellationToken) =>
        new WindowToggle(session, console).RunAsync(new WindowRequest(connection, open: false) { Apply = apply, Yes = true }, cancellationToken);
}
