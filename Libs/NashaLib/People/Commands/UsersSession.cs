/*
 * Module Name
 *
 *      UsersSession.cs
 *
 * Abstract
 *
 *      What every users verb shares: the connection options, the sign-in with
 *      visible steps, the tenant check, the Graph-error-to-Result mapping and
 *      the typed confirmations.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.CommandLine;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using NashaLib.Common;

namespace NashaLib.People;

internal sealed record UsersConnected(
    PeopleAdmin People,
    TenantContext Context
);

// The two options every verb takes, and the --env refusal: these verbs act on
// the real tenant only.
internal sealed class UsersConnectionOptions
{
    private readonly Option<string?> _tenant = new("--tenant")
    {
        Description =
            $"The svnasha tenant id (else {EntraOptions.TenantIdKey}).",
    };

    private readonly Option<string?> _configDir = new("--config-dir")
    {
        Description =
            $"The Azure CLI profile folder for the tenant (else {EntraOptions.ConfigDirKey}, else {EntraOptions.DefaultConfigDir}).",
    };

    public void AddTo(Command verb)
    {
        verb.Options.Add(_tenant);
        verb.Options.Add(_configDir);
    }

    public UsersConnection Read(ParseResult parseResult) =>
        new(parseResult.GetValue(_tenant), parseResult.GetValue(_configDir));
}

internal sealed class UsersSession(
    IEntraConnector connector,
    IOptions<EntraOptions> options,
    INashaConsole console
)
{
    public static Error? RefuseEnv(NashaCli cli, ParseResult parseResult) =>
        parseResult.GetResult(cli.EnvOption) is { Implicit: false }
            ? Error.Validation(
                "The users verbs have no --env: they always act on the real svnasha tenant. Leave --env out."
            )
            : null;

    public async Task<Result<UsersConnected>> ConnectAsync(
        UsersConnection fromCommandLine,
        CancellationToken cancellationToken
    )
    {
        string? tenant = Pick(fromCommandLine.TenantId, options.Value.TenantId);
        UsersConnection connection = new(
            tenant,
            Pick(fromCommandLine.ConfigDir, options.Value.ConfigDir)
        );

        await console.Out.WriteLineAsync(
            "Signing in to the svnasha tenant with your Azure CLI profile..."
        );
        Result<IEntraDirectory> directory = await connector.ConnectAsync(
            connection,
            cancellationToken
        );
        if (directory.IsFailure)
        {
            return directory.Error;
        }

        TenantContext context;
        try
        {
            context = await directory.Value.GetContextAsync(cancellationToken);
        }
        catch (EntraDirectoryException exception)
        {
            return ToError(exception);
        }

        // A second check, from what the directory itself says.
        if (
            !string.Equals(
                context.TenantId,
                tenant,
                StringComparison.OrdinalIgnoreCase
            )
        )
        {
            return Error.Forbidden(
                "Graph reports a different tenant than the one asked for; nothing was done."
            );
        }

        await console.Out.WriteLineAsync("Done.");
        await console.Out.WriteLineAsync(
            $"Tenant: {context.TenantName}   Signed in as: {SignedInAs(context)}"
        );
        return new UsersConnected(new PeopleAdmin(directory.Value), context);
    }

    // The operator's own sign-in, on their own terminal: shown in full.
    private static string SignedInAs(TenantContext context) =>
        string.IsNullOrWhiteSpace(context.AdminAddress)
            ? context.AdminName
            : $"{context.AdminName} ({context.AdminAddress})";

    // Graph failures are expected trouble, not bugs: they become a Result with
    // the status in the kind.
    public static Error ToError(EntraDirectoryException exception) =>
        exception.StatusCode switch
        {
            401 or 403 => Error.Forbidden(
                exception.Message
                    + " Your account needs the Global Administrator (or User Administrator) role in the svnasha tenant."
            ),
            404 => Error.NotFound(exception.Message),
            _ => Error.Conflict(exception.Message),
        };

    public async Task<Result> GuardAsync(Func<Task<Result>> body)
    {
        try
        {
            return await body();
        }
        catch (EntraDirectoryException exception)
        {
            return ToError(exception);
        }
    }

    // Typed confirmation of the exact thing named (only `users disable` asks);
    // redirected input can't confirm.
    public async Task<Result> ConfirmAsync(
        string prompt,
        string expected,
        CancellationToken cancellationToken
    )
    {
        if (!console.IsInputInteractive)
        {
            return Error.Forbidden(
                "This needs a typed confirmation, but input is redirected. Run it in a terminal."
            );
        }

        await console.Out.WriteAsync(
            $"{prompt} Type '{expected}' to continue: "
        );
        string? answer = await console.ReadLineAsync(cancellationToken);
        return string.Equals(answer?.Trim(), expected, StringComparison.Ordinal)
            ? Result.Success()
            : Error.Forbidden("Not confirmed; nothing was done.");
    }

    private static string? Pick(string? first, string? second) =>
        !string.IsNullOrWhiteSpace(first) ? first.Trim()
        : string.IsNullOrWhiteSpace(second) ? null
        : second.Trim();
}
