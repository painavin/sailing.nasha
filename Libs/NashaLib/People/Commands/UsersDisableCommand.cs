/*
 * Module Name
 *
 *      UsersDisableCommand.cs
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 2
 *      docs/architecture/people/people.md section 3
 *
 * Abstract
 *
 *      "users disable" and "users enable": switch a person's Entra account
 *      off or on and mirror it on their person document. An account is never
 *      deleted; the role assignments stay, so enabling restores the person.
 *      Refuses the last enabled Owner and the signed-in account.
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
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NashaLib.Common;
using NashaLib.Logbook;

namespace NashaLib.People;

// Mirrors the account state on the person document; a seam so tests need no
// production services.
internal interface IPersonDisabledMirror
{
    Task<Result> SetAsync(
        SetPersonDisabledOptions options,
        CancellationToken cancellationToken
    );
}

// The users verbs have no --env, so mirroring builds production services
// itself and runs the same typed prod guard as `--env prod`.
internal sealed class ProductionPersonDisabledMirror(NashaCli cli)
    : IPersonDisabledMirror
{
    public async Task<Result> SetAsync(
        SetPersonDisabledOptions options,
        CancellationToken cancellationToken
    )
    {
        IServiceProvider services = cli.BuildServices(NashaEnvironment.Prod);
        try
        {
            await services
                .GetRequiredService<IAsyncStartupValidator>()
                .ValidateAsync(cancellationToken);
            NashaEnvironment configured = services
                .GetRequiredService<IOptions<NashaOptions>>()
                .Value.Environment;
            if (configured != NashaEnvironment.Prod)
            {
                throw new InvalidOperationException(
                    $"The host configured {configured}, but production was asked for."
                );
            }

            Result confirmed = await services
                .GetRequiredService<ProductionGuard>()
                .ConfirmAsync(
                    NashaEnvironment.Prod,
                    options.Apply,
                    cancellationToken
                );
            return confirmed.IsFailure
                ? confirmed
                : await services
                    .GetRequiredService<SetPersonDisabledCommand>()
                    .RunAsync(options, cancellationToken);
        }
        finally
        {
            if (services is IAsyncDisposable asyncDisposable)
            {
                await asyncDisposable.DisposeAsync();
            }
            else if (services is IDisposable disposable)
            {
                disposable.Dispose();
            }
        }
    }
}

internal sealed class DisableOptions(
    UsersConnection connection,
    string email,
    bool disable,
    IPersonDisabledMirror mirror
)
{
    public UsersConnection Connection { get; } = connection;

    public string Email { get; } = email;

    public bool Disable { get; } = disable;

    public bool Apply { get; init; }

    public IPersonDisabledMirror Mirror { get; } = mirror;

    // --no-mirror: change Entra only.
    public bool NoMirror { get; init; }
}

internal sealed class UsersDisableCommand(
    UsersSession session,
    INashaConsole console
)
{
    public static string MirrorCommandFor(string email, bool disable) =>
        $"NashaApp users {(disable ? "disable" : "enable")} --email {email} --apply";

    public static Command BuildDisable(NashaCli cli) =>
        Build(
            cli,
            disable: true,
            "disable",
            "Disable a person's account (never deleted) and mark them disabled in the production logbook; you type their email to confirm (dry run unless --apply)."
        );

    public static Command BuildEnable(NashaCli cli) =>
        Build(
            cli,
            disable: false,
            "enable",
            "Enable a person's account again and mark them enabled in the production logbook (dry run unless --apply)."
        );

    private static Command Build(
        NashaCli cli,
        bool disable,
        string name,
        string description
    )
    {
        UsersConnectionOptions connection = new();
        Option<string> email = UsersCommands.EmailOption();
        Option<bool> apply = UsersCommands.ApplyOption();
        Option<bool> noMirror = new("--no-mirror")
        {
            Description = "Change Entra only; leave the logbook person alone.",
        };
        Command verb = new(name, description) { email, apply, noMirror };
        connection.AddTo(verb);
        cli.SetVerbAction<UsersDisableCommand>(
            verb,
            (command, parseResult, cancellationToken) =>
                UsersCommands.Unless(cli, parseResult, () =>
                    command.RunAsync(
                        new DisableOptions(
                            connection.Read(parseResult),
                            parseResult.GetValue(email) ?? string.Empty,
                            disable,
                            new ProductionPersonDisabledMirror(cli)
                        )
                        {
                            Apply = parseResult.GetValue(apply),
                            NoMirror = parseResult.GetValue(noMirror),
                        },
                        cancellationToken
                    )
                ),
            writes: parseResult => parseResult.GetValue(apply)
        );
        return verb;
    }

    public Task<Result> RunAsync(
        DisableOptions options,
        CancellationToken cancellationToken
    )
    {
        if (!UserRules.TryNormaliseEmail(options.Email, out string? email))
        {
            return Task.FromResult<Result>(
                Error.Validation(
                    "--email must be a plain address such as name@example.com."
                )
            );
        }

        return session.GuardAsync(async () =>
        {
            Result<UsersConnected> connected = await session.ConnectAsync(
                options.Connection,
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

            Result<DirectoryUser> found = PeopleAdmin.FindPerson(
                snapshot.Value.Users,
                email
            );
            if (found.IsFailure)
            {
                return found;
            }

            DirectoryUser user = found.Value;
            string word = options.Disable ? "disable" : "enable";
            if (options.Disable)
            {
                Error? refused = Refuse(
                    snapshot.Value,
                    user,
                    connected.Value.Context.AdminObjectId
                );
                if (refused is not null)
                {
                    return refused;
                }
            }

            bool isGuest = !UserRules.HoldsSiteRole(
                snapshot.Value.RolesOf(user.Id)
            );
            await console.Out.WriteLineAsync(
                $"Would {word}: {user.DisplayName ?? "(no name)"}, {email}, sign-in {UserRules.Describe(UserRules.Classify(user))}, account now {(user.AccountEnabled ? "enabled" : "disabled")}. Their roles are kept and nothing is deleted."
            );
            if (!options.Apply)
            {
                if (!isGuest && !options.NoMirror)
                {
                    // Reads production, so the typed prod confirmation applies
                    // to a dry run too.
                    await console.Out.WriteLineAsync(
                        "Then the production logbook would mark them the same; preview:"
                    );
                    Result preview = await options.Mirror.SetAsync(
                        new SetPersonDisabledOptions(user.Id, options.Disable),
                        cancellationToken
                    );
                    if (preview.IsFailure)
                    {
                        await console.Out.WriteLineAsync(
                            NoRecordOrFailure(preview.Error, email, options)
                        );
                    }
                }

                await console.Out.WriteLineAsync(
                    $"Dry run: nothing was changed. Add --apply to {word} them."
                );
                return Result.Success();
            }

            Result confirmed = await session.ConfirmAsync(
                options.Disable
                    ? "This disables the person's account."
                    : "This enables the person's account.",
                email,
                cancellationToken
            );
            if (confirmed.IsFailure)
            {
                return confirmed;
            }

            await connected.Value.People.Directory.SetAccountEnabledAsync(
                user.Id,
                !options.Disable,
                cancellationToken
            );
            await console.Out.WriteLineAsync(
                options.Disable ? "Disabled." : "Enabled."
            );

            // Only now is the logbook changed, so a failed Entra call never
            // leaves the person marked while the account still works.
            if (isGuest)
            {
                await console.Out.WriteLineAsync(
                    "Guest: no logbook person to mark."
                );
                return Result.Success();
            }

            if (options.NoMirror)
            {
                await console.Out.WriteLineAsync(
                    $"Entra only (--no-mirror). The logbook still treats them as before; to mark them run `{MirrorCommandFor(email, options.Disable)}` without --no-mirror."
                );
                return Result.Success();
            }

            Result mirrored = await options.Mirror.SetAsync(
                new SetPersonDisabledOptions(user.Id, options.Disable)
                {
                    Apply = true,
                },
                cancellationToken
            );
            if (mirrored.IsSuccess)
            {
                return mirrored;
            }

            if (mirrored.Error.Kind == ErrorKind.NotFound)
            {
                await console.Out.WriteLineAsync(
                    NoRecordOrFailure(mirrored.Error, email, options)
                );
                return Result.Success();
            }

            // Fail loudly: the account changed but the logbook did not.
            string message =
                $"The Entra account IS {(options.Disable ? "disabled" : "enabled")} but {email} is NOT marked in the logbook ({mirrored.Error.Message}) "
                + $"Run `{MirrorCommandFor(email, options.Disable)}` again to finish.";
            await console.Error.WriteLineAsync($"WARNING: {message}");
            return Error.Conflict(message);
        });
    }

    // The signed-in account and the last enabled Owner can't be disabled.
    private static Error? Refuse(
        PeopleSnapshot snapshot,
        DirectoryUser user,
        string adminObjectId
    )
    {
        if (
            string.Equals(
                user.Id,
                adminObjectId,
                StringComparison.OrdinalIgnoreCase
            )
        )
        {
            return Error.Forbidden(
                "That is the account you are signed in with; it can't disable itself."
            );
        }

        IReadOnlySet<string> owners = snapshot.OwnerIds();
        int enabledOwners = snapshot.Users.Count(other =>
            other.AccountEnabled && owners.Contains(other.Id)
        );
        return
            owners.Contains(user.Id)
            && user.AccountEnabled
            && enabledOwners == 1
            ? Error.Forbidden(
                "That is the last enabled Owner; give another person the Owner role first."
            )
            : null;
    }

    // NotFound means no person record (they never signed in to the site):
    // nothing to mark, which is fine.
    private static string NoRecordOrFailure(
        Error error,
        string email,
        DisableOptions options
    ) =>
        error.Kind == ErrorKind.NotFound
            ? $"No logbook person record for {email}, so there is nothing to mark."
            : $"Could not preview marking {email}: {error.Message} Mark them after with `{MirrorCommandFor(email, options.Disable)}`.";
}
