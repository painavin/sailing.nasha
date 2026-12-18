/*
 * Module Name
 *
 *      UsersRemoveCommand.cs
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 2
 *      docs/architecture/people/people.md section 3
 *
 * Abstract
 *
 *      "users remove": deletes a person and their role assignments, then purges
 *      the account from deleted items. Refuses the last Owner and the signed-in
 *      account.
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
using NashaLib.Settings;

namespace NashaLib.People;

// Retires the logbook person after the Entra account is gone; a seam so tests
// need no production services.
internal interface IPersonRetirer
{
    Task<Result> RetireAsync(
        RetirePersonOptions options,
        CancellationToken cancellationToken
    );
}

// The users verbs have no --env, so retiring builds production services itself
// and runs the same typed prod guard as `--env prod`.
internal sealed class ProductionPersonRetirer(NashaCli cli) : IPersonRetirer
{
    public async Task<Result> RetireAsync(
        RetirePersonOptions options,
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
                    .GetRequiredService<RetirePersonCommand>()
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

internal sealed class RemoveOptions(
    UsersConnection connection,
    string email,
    IPersonRetirer retirer
)
{
    public UsersConnection Connection { get; } = connection;

    public string Email { get; } = email;

    public bool Apply { get; init; }

    public bool NoPurge { get; init; }

    public IPersonRetirer Retirer { get; } = retirer;

    // --no-retire: remove from Entra only.
    public bool NoRetire { get; init; }
}

internal sealed class UsersRemoveCommand(
    UsersSession session,
    INashaConsole console,
    IPause pause
)
{
    [FixedLimit(
        FixedLimitArea.CommandLine,
        "Tries to purge a removed person while the directory still answers not found",
        "attempts"
    )]
    public const int PurgeTries = 4;

    public static string RetireCommandFor(string email) =>
        $"NashaApp logbook retire-person --person {email} --env prod --apply";

    [FixedLimit(FixedLimitArea.CommandLine, "Wait between purge tries")]
    public static readonly TimeSpan PurgeWait = TimeSpan.FromSeconds(5);

    public static Command Build(NashaCli cli)
    {
        UsersConnectionOptions connection = new();
        Option<string> email = UsersCommands.EmailOption();
        Option<bool> apply = UsersCommands.ApplyOption();
        Option<bool> noPurge = new("--no-purge")
        {
            Description =
                "Leave the deleted account in Entra's deleted items (kept 30 days).",
        };
        Option<bool> noRetire = new("--no-retire")
        {
            Description = "Don't also mark them as former in the logbook.",
        };
        Command verb = new(
            "remove",
            "Delete a person and their roles, then mark them as former in the production logbook; you type their email to confirm (dry run unless --apply)."
        )
        {
            email,
            apply,
            noPurge,
            noRetire,
        };
        connection.AddTo(verb);
        cli.SetVerbAction<UsersRemoveCommand>(
            verb,
            (command, parseResult, cancellationToken) =>
                UsersCommands.Unless(cli, parseResult, () =>
                    command.RunAsync(
                        new RemoveOptions(
                            connection.Read(parseResult),
                            parseResult.GetValue(email) ?? string.Empty,
                            new ProductionPersonRetirer(cli)
                        )
                        {
                            Apply = parseResult.GetValue(apply),
                            NoPurge = parseResult.GetValue(noPurge),
                            NoRetire = parseResult.GetValue(noRetire),
                        },
                        cancellationToken
                    )
                ),
            writes: parseResult => parseResult.GetValue(apply)
        );
        return verb;
    }

    public Task<Result> RunAsync(
        RemoveOptions options,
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
            if (
                string.Equals(
                    user.Id,
                    connected.Value.Context.AdminObjectId,
                    StringComparison.OrdinalIgnoreCase
                )
            )
            {
                return Error.Forbidden(
                    "That is the account you are signed in with; it can't remove itself."
                );
            }

            List<RoleAssignment> assignments = snapshot
                .Value.Assignments.Where(assignment =>
                    assignment.PrincipalId == user.Id
                )
                .ToList();
            if (
                PeopleAdmin.GuardLastOwner(snapshot.Value, user, assignments) is
                { } lastOwner
            )
            {
                return lastOwner;
            }

            IReadOnlyList<string> roles = snapshot.Value.RolesOf(user.Id);
            await console.Out.WriteLineAsync(
                $"Would remove: {user.DisplayName ?? "(no name)"}, {email}, sign-in {UserRules.Describe(UserRules.Classify(user))}, "
                    + $"roles {(roles.Count == 0 ? "none" : string.Join(", ", roles))}; {(options.NoPurge ? "kept in deleted items" : "then purged from deleted items")}."
            );
            // Read before the delete: a Guest (no site role) can't have made
            // entries or been assigned work, so there is nothing to retire.
            bool isGuest = !UserRules.HoldsSiteRole(roles);
            string retireCommand = RetireCommandFor(email);
            if (!options.Apply)
            {
                if (isGuest)
                {
                    await console.Out.WriteLineAsync(
                        "Guest: nothing to retire."
                    );
                }
                else if (options.NoRetire)
                {
                    await console.Out.WriteLineAsync(
                        "Would not mark them as former (--no-retire)."
                    );
                }
                else
                {
                    // Reads production, so the typed prod confirmation applies
                    // to a dry run too.
                    await console.Out.WriteLineAsync(
                        "Then they would be marked as former in the production logbook; preview:"
                    );
                    Result preview = await options.Retirer.RetireAsync(
                        new RetirePersonOptions(user.Id),
                        cancellationToken
                    );
                    if (preview.IsFailure)
                    {
                        await console.Out.WriteLineAsync(
                            NoRecordOrFailure(preview.Error, email)
                        );
                    }
                }

                await console.Out.WriteLineAsync(
                    "Dry run: nothing was changed. Add --apply to remove them."
                );
                return Result.Success();
            }

            Result confirmed = await session.ConfirmAsync(
                "This deletes the person.",
                email,
                cancellationToken
            );
            if (confirmed.IsFailure)
            {
                return confirmed;
            }

            IEntraDirectory directory = connected.Value.People.Directory;
            foreach (RoleAssignment assignment in assignments)
            {
                await directory.RemoveAssignmentAsync(
                    snapshot.Value.App.ServicePrincipalId,
                    assignment.Id,
                    cancellationToken
                );
            }

            await directory.DeleteUserAsync(user.Id, cancellationToken);
            await console.Out.WriteLineAsync("Deleted.");
            Result purged = options.NoPurge
                ? Result.Success()
                : await PurgeAsync(directory, user.Id, cancellationToken);

            // Only now is the person retired, so a failed delete never leaves a
            // retired person with a live account.
            if (isGuest)
            {
                await console.Out.WriteLineAsync("Guest: nothing to retire.");
                return purged;
            }

            if (options.NoRetire)
            {
                await console.Out.WriteLineAsync(
                    $"Removed from Entra only (--no-retire). Their name still reads on their tasks and notes; to mark them as former run `{retireCommand}`."
                );
                return purged;
            }

            Result retired = await options.Retirer.RetireAsync(
                new RetirePersonOptions(user.Id) { Apply = true },
                cancellationToken
            );
            if (retired.IsSuccess)
            {
                return purged;
            }

            if (retired.Error.Kind == ErrorKind.NotFound)
            {
                await console.Out.WriteLineAsync(
                    NoRecordOrFailure(retired.Error, email)
                );
                return purged;
            }

            // Fail loudly: the account is gone but the person is not retired.
            string message =
                $"The Entra account IS deleted but {email} is NOT retired in the logbook ({retired.Error.Message}) "
                + $"Run `{retireCommand}` to finish.";
            await console.Error.WriteLineAsync($"WARNING: {message}");
            return purged.IsFailure ? purged : Error.Conflict(message);
        });
    }

    // NotFound means no person record (they never signed in to the site):
    // nothing to retire, which is fine.
    private static string NoRecordOrFailure(Error error, string email) =>
        error.Kind == ErrorKind.NotFound
            ? $"No logbook person record for {email}, so there is nothing to retire."
            : $"Could not preview retiring {email}: {error.Message} Retire them after with `{RetireCommandFor(email)}`.";

    // The deleted item can take a moment to appear, so a not-found waits and
    // tries again.
    private async Task<Result> PurgeAsync(
        IEntraDirectory directory,
        string userId,
        CancellationToken cancellationToken
    )
    {
        for (int attemptIdx = 1; ; attemptIdx++)
        {
            try
            {
                await directory.PurgeDeletedUserAsync(
                    userId,
                    cancellationToken
                );
                await console.Out.WriteLineAsync("Purged from deleted items.");
                return Result.Success();
            }
            catch (EntraDirectoryException exception)
                when (exception.StatusCode == 404 && attemptIdx < PurgeTries)
            {
                await pause.PauseAsync(PurgeWait, cancellationToken);
            }
            catch (EntraDirectoryException exception)
            {
                return Error.Conflict(
                    $"The person is deleted but could not be purged: {exception.Message} They stay in Entra's deleted items for 30 days."
                );
            }
        }
    }
}
