/*
 * Module Name
 *
 *      UsersInviteCommand.cs
 *
 * Abstract
 *
 *      "users invite": the proven way to add a person (trials, T2 results). Opens the sign-up window, emails the person a link
 *      and returns; "users finish" gives the role and closes the window (decisions #55, #59). --wait keeps the old
 *      wait-assign-close behaviour, closing the window on every way out.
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
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Options;

using NashaLib.Common;
using NashaLib.Logbook;
using NashaLib.Settings;


namespace NashaLib.People;

internal sealed class InviteOptions(UsersConnection connection, string email, string role)
{
    public const int DefaultWindowMinutes = 30;

    public const int LongestWindowMinutes = 60;

    public UsersConnection Connection { get; } = connection;

    public string Email { get; } = email;

    public string Role { get; } = role;

    public int WindowMinutes { get; init; } = DefaultWindowMinutes;

    public bool Apply { get; init; }

    public bool Yes { get; init; }

    public bool NoEmail { get; init; }

    public bool Wait { get; init; }
}

internal sealed class UsersInviteCommand(
    UsersSession session,
    INashaConsole console,
    TimeProvider timeProvider,
    IPause pause,
    IInviteMailer mailer,
    IOptionsMonitor<LogbookOptions> logbook,
    ISettingsReader ownerSettings)
{
    public static readonly TimeSpan PollEvery = TimeSpan.FromSeconds(10);

    private const int AssignTries = 4;

    public static Command Build(NashaCli cli)
    {
        UsersConnectionOptions connection = new();
        Option<string> email = UsersCommands.EmailOption();
        Option<string> role = UsersCommands.RoleOption();
        Option<int> minutes = new("--window-minutes")
        {
            Description = $"How long sign-up stays open, 1 to {InviteOptions.LongestWindowMinutes}.",
            DefaultValueFactory = _ => InviteOptions.DefaultWindowMinutes,
        };
        Option<bool> apply = UsersCommands.ApplyOption();
        Option<bool> yes = UsersCommands.YesOption();
        Option<bool> noEmail = new("--no-email") { Description = "Don't send the invitation email; the link is printed to share by hand." };
        Option<bool> wait = new("--wait") { Description = "Stay and wait for them to sign up, then give the role and close sign-up (default: return, then run 'users finish')." };
        Command verb = new("invite", "Invite a person: open sign-up and email them a link; then run 'users finish' (dry run unless --apply).")
        {
            email,
            role,
            minutes,
            apply,
            yes,
            noEmail,
            wait,
        };
        connection.AddTo(verb);
        cli.SetVerbAction<UsersInviteCommand>(
            verb,
            (command, parseResult, cancellationToken) => UsersCommands.Unless(
                cli,
                parseResult,
                () => command.RunAsync(
                    new InviteOptions(connection.Read(parseResult), parseResult.GetValue(email) ?? string.Empty, parseResult.GetValue(role) ?? string.Empty)
                    {
                        WindowMinutes = parseResult.GetValue(minutes),
                        Apply = parseResult.GetValue(apply),
                        Yes = parseResult.GetValue(yes),
                        NoEmail = parseResult.GetValue(noEmail),
                        Wait = parseResult.GetValue(wait),
                    },
                    cancellationToken)),
            writes: parseResult => parseResult.GetValue(apply));
        return verb;
    }

    public Task<Result> RunAsync(InviteOptions options, CancellationToken cancellationToken)
    {
        Result<(string Email, string Role)> person = UsersCommands.ParsePerson(options.Email, options.Role);
        if (person.IsFailure)
        {
            return Task.FromResult<Result>(person.Error);
        }

        if (options.WindowMinutes is < 1 or > InviteOptions.LongestWindowMinutes)
        {
            return Task.FromResult<Result>(Error.Validation($"--window-minutes must be from 1 to {InviteOptions.LongestWindowMinutes}."));
        }

        // Settings are checked before the window opens, so a missing one never leaves it open for nothing.
        Result settings = options.NoEmail || !options.Apply ? Result.Success() : mailer.CheckSettings();
        if (settings.IsFailure)
        {
            return Task.FromResult(settings);
        }

        return session.GuardAsync(async () =>
        {
            // The email states the link deadline in the boat time zone, which the owner may have changed.
            await ownerSettings.RefreshAsync(cancellationToken);
            Result<UsersConnected> connected = await session.ConnectAsync(options.Connection, cancellationToken);
            if (connected.IsFailure)
            {
                return connected;
            }

            Result<PeopleSnapshot> snapshot = await connected.Value.People.LoadAsync(cancellationToken);
            if (snapshot.IsFailure)
            {
                return snapshot;
            }

            if (snapshot.Value.RoleId(person.Value.Role) is null)
            {
                return Error.NotFound($"'{UserRules.WebAppName}' has no app role '{person.Value.Role}'.");
            }

            if (snapshot.Value.Users.Any(user => UserRules.HasEmail(user, person.Value.Email)))
            {
                return Error.Validation("Someone in the tenant already has that email; use 'users assign' or 'users set-role' instead.");
            }

            Result<SignUpFlow> flow = await connected.Value.People.GetFlowAsync(cancellationToken);
            if (flow.IsFailure)
            {
                return flow;
            }

            InviteEmailRequest request = new(
                person.Value.Role,
                connected.Value.Context.AdminName,
                timeProvider.GetUtcNow().AddMinutes(options.WindowMinutes),
                TimeZoneInfo.FindSystemTimeZoneById(logbook.CurrentValue.BoatTimeZone));
            InviteEmail email = InviteEmailBuilder.Build(person.Value.Email, request);
            await PrintPlanAsync(options, person.Value, flow.Value, email, cancellationToken);
            if (!options.Apply)
            {
                await console.Out.WriteLineAsync("Dry run: nothing was changed or sent. Add --apply to invite.");
                return Result.Success();
            }

            Result confirmed = await session.ConfirmAsync("This opens sign-up to anyone for a while.", "yes", options.Yes, cancellationToken);
            if (confirmed.IsFailure)
            {
                return confirmed;
            }

            return await RunWindowAsync(options, person.Value, connected.Value, snapshot.Value, cancellationToken);
        });
    }

    private async Task PrintPlanAsync(
        InviteOptions options, (string Email, string Role) person, SignUpFlow flow, InviteEmail email, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await console.Out.WriteLineAsync($"Plan: invite {person.Email} as {person.Role}.");
        await console.Out.WriteLineAsync($"  1. Open sign-up for up to {options.WindowMinutes} minutes (it is {(flow.IsSignUpAllowed ? "ON already" : "OFF now")}).");
        await console.Out.WriteLineAsync(options.NoEmail ? $"  2. No email (--no-email): you share {UserRules.SignUpUrl}" : "  2. Email them the sign-up link.");
        if (options.Wait)
        {
            await console.Out.WriteLineAsync($"  3. Wait for them to sign up, check every {PollEvery.TotalSeconds:0} seconds.");
            await console.Out.WriteLineAsync($"  4. Give them the role '{person.Role}', then close sign-up and check it is OFF.");
        }
        else
        {
            await console.Out.WriteLineAsync("  3. Return at once. Sign-up stays ON until you run 'users finish' (or 'users close-window').");
            await console.Out.WriteLineAsync($"  4. Later, 'users finish' gives them the role '{person.Role}', then closes sign-up and checks it is OFF.");
        }

        if (options.NoEmail)
        {
            return;
        }

        Result settings = mailer.CheckSettings();
        if (settings.IsFailure)
        {
            await console.Out.WriteLineAsync($"  (The email can't be sent yet: {settings.Error.Message})");
        }

        await console.Out.WriteLineAsync(options.Apply ? $"Email subject: {email.Subject}" : $"Email, NOT sent (dry run) unless you add --apply. Subject: {email.Subject}");
        await console.Out.WriteLineAsync(email.PlainText);
    }

    private async Task<Result> RunWindowAsync(
        InviteOptions options, (string Email, string Role) person, UsersConnected connected, PeopleSnapshot snapshot, CancellationToken cancellationToken)
    {
        if (!options.Wait)
        {
            return await RunDetachedAsync(options, person, connected, cancellationToken);
        }

        Result outcome;
        Result closed;
        try
        {
            // The close is owed from here: even a failed open may have gone through.
            Result<SignUpFlow> opened = await connected.People.SetWindowAsync(true, cancellationToken);
            if (opened.IsFailure)
            {
                outcome = opened;
            }
            else
            {
                DateTimeOffset expiresAt = timeProvider.GetUtcNow().AddMinutes(options.WindowMinutes);
                await console.Out.WriteLineAsync($"Sign-up is ON until about {expiresAt:HH:mm} UTC at the latest; it will be closed afterwards.");
                await SendInviteAsync(options, person, connected, expiresAt, cancellationToken);
                await console.Out.WriteLineAsync(
                    $"Tell them (if you haven't): go to {UserRules.AccountUrl}, sign up with {person.Email} and the emailed code. "
                    + "They will then see AADSTS50105; that is expected.");
                outcome = await WaitAndAssignAsync(person, connected, snapshot, expiresAt, options.WindowMinutes, cancellationToken);
            }
        }
        catch (EntraDirectoryException exception)
        {
            outcome = UsersSession.ToError(exception);
        }
        catch (OperationCanceledException)
        {
            outcome = Error.Conflict("Cancelled.");
        }
        finally
        {
            closed = await SignUpCloser.CloseAsync(console, connected.People);
        }

        if (closed.IsFailure)
        {
            if (outcome.IsFailure)
            {
                await console.Error.WriteLineAsync($"error ({outcome.Error.Kind}): {outcome.Error.Message}");
            }

            return closed;
        }

        if (outcome.IsSuccess)
        {
            await console.Out.WriteLineAsync($"Done. Tell {person.Email} to sign in again at {UserRules.AccountUrl}.");
        }

        return outcome;
    }

    // Opens, emails, returns. The close is owed only if the open or the send step fails; otherwise "users finish" closes it.
    private async Task<Result> RunDetachedAsync(
        InviteOptions options, (string Email, string Role) person, UsersConnected connected, CancellationToken cancellationToken)
    {
        try
        {
            Result<SignUpFlow> opened = await connected.People.SetWindowAsync(true, cancellationToken);
            if (opened.IsFailure)
            {
                await SignUpCloser.CloseAsync(console, connected.People);
                return opened;
            }

            DateTimeOffset expiresAt = timeProvider.GetUtcNow().AddMinutes(options.WindowMinutes);
            DateTimeOffset deadline = TimeZoneInfo.ConvertTime(expiresAt, TimeZoneInfo.FindSystemTimeZoneById(logbook.CurrentValue.BoatTimeZone));
            await console.Out.WriteLineAsync($"Sign-up is ON. It should be closed by {deadline:HH:mm} boat time ({options.WindowMinutes} minutes).");
            await SendInviteAsync(options, person, connected, expiresAt, cancellationToken);
            await console.Out.WriteLineAsync(
                $"Tell them: go to {UserRules.AccountUrl}, sign up with {person.Email} and the emailed code. They will then see AADSTS50105; that is expected.");
            await console.Out.WriteLineAsync($"Once they have signed up, run: NashaApp users finish --email <their email, {person.Email}> --role {person.Role} --apply");
            await console.Out.WriteLineAsync("Sign-up is ON until you do. To give up instead: NashaApp users close-window --apply");
            return Result.Success();
        }
        catch (Exception exception) when (exception is EntraDirectoryException or OperationCanceledException)
        {
            await SignUpCloser.CloseAsync(console, connected.People);
            return exception is EntraDirectoryException directoryFailure ? UsersSession.ToError(directoryFailure) : Error.Conflict("Cancelled.");
        }
    }

    // Email failures never stop the invitation: the window stays open and the link is printed to share by hand.
    private async Task SendInviteAsync(
        InviteOptions options, (string Email, string Role) person, UsersConnected connected, DateTimeOffset expiresAt, CancellationToken cancellationToken)
    {
        if (options.NoEmail)
        {
            await console.Out.WriteLineAsync($"No email sent (--no-email). Share this link: {UserRules.SignUpUrl}");
            return;
        }

        InviteEmail email = InviteEmailBuilder.Build(
            person.Email,
            new InviteEmailRequest(person.Role, connected.Context.AdminName, expiresAt, TimeZoneInfo.FindSystemTimeZoneById(logbook.CurrentValue.BoatTimeZone)));
        await console.Out.WriteLineAsync($"Sending the invitation to {person.Email}...");
        Result sent;
        try
        {
            sent = await mailer.SendAsync(email, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            sent = Error.Conflict("The email could not be sent (" + exception.GetType().Name + ").");
        }

        if (sent.IsSuccess)
        {
            await console.Out.WriteLineAsync("Invitation sent.");
            return;
        }

        await console.Error.WriteLineAsync($"WARNING: the invitation email was NOT sent: {sent.Error.Message}");
        await console.Out.WriteLineAsync($"The window stays open. Share this link yourself: {UserRules.SignUpUrl}");
    }

    private async Task<Result> WaitAndAssignAsync(
        (string Email, string Role) person, UsersConnected connected, PeopleSnapshot snapshot, DateTimeOffset expiresAt, int windowMinutes,
        CancellationToken cancellationToken)
    {
        DirectoryUser user;
        while (true)
        {
            List<DirectoryUser> matches = (await connected.People.Directory.ListUsersAsync(cancellationToken))
                .Where(candidate => UserRules.HasEmail(candidate, person.Email))
                .ToList();
            if (matches.Count > 1)
            {
                return Error.Validation($"{matches.Count} accounts have that email now; sort that out in the Entra admin center.");
            }

            if (matches.Count == 1)
            {
                user = matches[0];
                break;
            }

            if (timeProvider.GetUtcNow() >= expiresAt)
            {
                return Error.Conflict($"Timed out after {windowMinutes} minutes: nobody signed up with that email.");
            }

            await pause.PauseAsync(PollEvery, cancellationToken);
        }

        await console.Out.WriteLineAsync("They signed up. Giving the role...");
        Result<RoleChange> change = PeopleAdmin.PlanAssign(snapshot, user, person.Role);
        if (change.IsFailure)
        {
            return change;
        }

        // A new account can take a moment to be visible to the assignment call.
        for (int attemptIdx = 1; ; attemptIdx++)
        {
            try
            {
                await connected.People.ApplyAsync(snapshot, user, change.Value, cancellationToken);
                await console.Out.WriteLineAsync($"Role '{person.Role}' given.");
                return Result.Success();
            }
            catch (EntraDirectoryException exception) when (exception.StatusCode is 400 or 404 && attemptIdx < AssignTries)
            {
                await pause.PauseAsync(PollEvery, cancellationToken);
            }
        }
    }
}
