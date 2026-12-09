/*
 * Module Name
 *
 *      UsersCreateCommand.cs
 *
 * Abstract
 *
 *      "users create" (EXPERIMENTAL): creates a person without the sign-up window, in the shape of someone who signed up by
 *      code, copying the UPN pattern from an existing code account. Unproven; it may yield a password account (decision #55).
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

using NashaLib.Users;

namespace NashaLib.Commands;

internal sealed class CreateOptions(UsersConnection connection, string email, string displayName, string role)
{
    public UsersConnection Connection { get; } = connection;

    public string Email { get; } = email;

    public string DisplayName { get; } = displayName;

    public string Role { get; } = role;

    public bool Experimental { get; init; }

    public bool Apply { get; init; }

    public bool Yes { get; init; }
}

internal sealed class UsersCreateCommand(UsersSession session, INashaConsole console, IGuidSource guids)
{
    public static Command Build(NashaCli cli)
    {
        var connection = new UsersConnectionOptions();
        var email = UsersCommands.EmailOption();
        var displayName = new Option<string>("--display-name") { Description = "The person's name.", Required = true };
        var role = UsersCommands.RoleOption();
        var experimental = new Option<bool>("--experimental") { Description = "Required: you accept this method is unproven." };
        var apply = UsersCommands.ApplyOption();
        var yes = UsersCommands.YesOption();
        var verb = new Command("create", "EXPERIMENTAL: create a person without the sign-up window (dry run unless --apply).")
        {
            email,
            displayName,
            role,
            experimental,
            apply,
            yes,
        };
        connection.AddTo(verb);
        cli.SetVerbAction<UsersCreateCommand>(
            verb,
            (command, parseResult, cancellationToken) => UsersCommands.Unless(
                cli,
                parseResult,
                () => command.RunAsync(
                    new CreateOptions(
                        connection.Read(parseResult), parseResult.GetValue(email) ?? string.Empty, parseResult.GetValue(displayName) ?? string.Empty,
                        parseResult.GetValue(role) ?? string.Empty)
                    {
                        Experimental = parseResult.GetValue(experimental),
                        Apply = parseResult.GetValue(apply),
                        Yes = parseResult.GetValue(yes),
                    },
                    cancellationToken)),
            writes: parseResult => parseResult.GetValue(apply));
        return verb;
    }

    public Task<Result> RunAsync(CreateOptions options, CancellationToken cancellationToken)
    {
        if (!options.Experimental)
        {
            return Task.FromResult<Result>(Error.Validation(
                "users create is EXPERIMENTAL and unproven (it may make a password account that keeps asking for a password). "
                + "Use 'users invite' instead, or pass --experimental to try it."));
        }

        var person = UsersCommands.ParsePerson(options.Email, options.Role);
        if (person.IsFailure)
        {
            return Task.FromResult<Result>(person.Error);
        }

        var name = options.DisplayName.Trim();
        if (name.Length == 0 || name.Length > 100)
        {
            return Task.FromResult<Result>(Error.Validation("--display-name must be from 1 to 100 characters."));
        }

        return session.GuardAsync(async () =>
        {
            await console.Out.WriteLineAsync("EXPERIMENTAL: this method is unproven and may produce an email-with-password account.");
            var connected = await session.ConnectAsync(options.Connection, cancellationToken);
            if (connected.IsFailure)
            {
                return connected;
            }

            var snapshot = await connected.Value.People.LoadAsync(cancellationToken);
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
                return Error.Validation("Someone in the tenant already has that email; use 'users assign' or 'users set-role'.");
            }

            var pattern = DerivePattern(snapshot.Value.Users, connected.Value.Context.DefaultDomain);
            if (pattern.IsFailure)
            {
                return pattern.Error;
            }

            var upn = UserRules.ApplyUpnPattern(pattern.Value.Pattern, person.Value.Email, guids.NewGuid());
            await console.Out.WriteLineAsync($"Sign-in name pattern copied from {UserRules.MaskEmail(pattern.Value.SampleEmail)}: {pattern.Value.Pattern}");
            await console.Out.WriteLineAsync($"Would create: {name}, Member, enabled, no password, identities: federated/mail (the email) and userPrincipalName/{connected.Value.Context.DefaultDomain} (sign-in name in the shape {UserRules.MaskUpnShape(upn)}), then give the role '{person.Value.Role}'.");
            if (!options.Apply)
            {
                await console.Out.WriteLineAsync("Dry run: nothing was created. Add --apply to create.");
                return Result.Success();
            }

            var confirmed = await session.ConfirmAsync("This creates an account by an unproven method.", "yes", options.Yes, cancellationToken);
            if (confirmed.IsFailure)
            {
                return confirmed;
            }

            var directory = connected.Value.People.Directory;
            var created = await directory.CreateUserAsync(
                new NewMember(
                    name,
                    [
                        new DirectoryIdentity("federated", "mail", person.Value.Email),
                        new DirectoryIdentity("userPrincipalName", connected.Value.Context.DefaultDomain, upn),
                    ]),
                cancellationToken);
            var change = PeopleAdmin.PlanAssign(snapshot.Value, created, person.Value.Role);
            if (change.IsFailure)
            {
                return change;
            }

            await connected.Value.People.ApplyAsync(snapshot.Value, created, change.Value, cancellationToken);
            await console.Out.WriteLineAsync("Created, with the role.");
            await console.Out.WriteLineAsync("Now test it: open a private browser window, with sign-up OFF, at " + UserRules.AccountUrl);
            await console.Out.WriteLineAsync("  Success: it emails a code to that address.");
            await console.Out.WriteLineAsync("  Failure: it asks for a password, or says the account doesn't exist. Then clean up with:");
            await console.Out.WriteLineAsync("  NashaApp users remove --email <that address> --apply, and use 'users invite' instead.");
            return Result.Success();
        });
    }

    // Tries each code account in turn until one's UPN yields a pattern that reproduces it.
    private static Result<(string Pattern, string SampleEmail)> DerivePattern(IEnumerable<DirectoryUser> users, string defaultDomain)
    {
        string? firstShape = null;
        foreach (var user in users.Where(candidate => UserRules.Classify(candidate) == IdentityKind.CodeAccount))
        {
            var email = user.Identities.FirstOrDefault(identity => identity.SignInType == "federated" && identity.Issuer == "mail")?.IssuerAssignedId;
            var upn = user.Identities.FirstOrDefault(identity => identity.SignInType == "userPrincipalName")?.IssuerAssignedId;
            if (email is null || upn is null)
            {
                continue;
            }

            firstShape ??= UserRules.MaskUpnShape(upn);
            if (UserRules.TryDeriveGuidPattern(upn, defaultDomain, out var guidPattern))
            {
                return (guidPattern, email);
            }

            if (UserRules.TryDeriveUpnPattern(email, upn, out var pattern))
            {
                return (pattern, email);
            }
        }

        return firstShape is null
            ? Error.Validation("No code account exists in the tenant, so there is nothing safe to copy. Use 'users invite' for the first one.")
            : Error.Validation($"A code account exists, but its sign-in name has a shape I can't copy (shape: {firstShape}). Use 'users invite'.");
    }
}
