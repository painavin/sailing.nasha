/*
 * Module Name
 *
 *      NashaCli.cs
 *
 * Reference
 *
 *      docs/architecture/tech-stack.md section 2
 *
 * Abstract
 *
 *      NashaApp's System.CommandLine tree: the global --env option, the verbs,
 *      and invocation.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.CommandLine;
using System.CommandLine.Invocation;
using System.CommandLine.Parsing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using NashaLib.Export;
using NashaLib.Logbook;
using NashaLib.People;
using NashaLib.Settings;
using NashaLib.Tracking;

namespace NashaLib.Common;

public static class ExitCodes
{
    public const int Success = 0;
    public const int Failed = 1;
    public const int Usage = 2;
}

public sealed class NashaCli
{
    public const string EnvOptionName = "--env";

    public const NashaEnvironment DefaultEnvironment = NashaEnvironment.Local;

    // The host builds a verb's services from the parsed --env, so nothing
    // ambient can select production.
    public NashaCli(Func<NashaEnvironment, IServiceProvider> buildServices)
    {
        BuildServices = buildServices
            ?? throw new ArgumentNullException(nameof(buildServices));
        EnvOption = CreateEnvOption();
        RootCommand = CreateRootCommand();
    }

    public Option<NashaEnvironment> EnvOption { get; }

    public RootCommand RootCommand { get; }

    internal Func<NashaEnvironment, IServiceProvider> BuildServices { get; }

    public async Task<int> InvokeAsync(
        IReadOnlyList<string> args,
        InvocationConfiguration configuration,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(configuration);

        ParseResult parseResult = RootCommand.Parse(args);

        // A command action not set through SetVerbAction would skip the
        // production guard.
        CommandLineAction? commandAction = parseResult
            .CommandResult
            .Command
            .Action;
        if (
            commandAction is not null
            && ReferenceEquals(parseResult.Action, commandAction)
            && commandAction is not GuardedVerbAction
        )
        {
            throw new InvalidOperationException(
                $"Command '{parseResult.CommandResult.Command.Name}' has an action that bypasses the production guard."
            );
        }

        int exitCode = await parseResult.InvokeAsync(
            configuration,
            cancellationToken
        );
        return parseResult.Errors.Count > 0 ? ExitCodes.Usage : exitCode;
    }

    // The only way a verb gets an action, so every verb runs behind the
    // production guard; writes adds the owner sign-in check on Prod.
    public void SetVerbAction<TVerb>(
        Command command,
        Func<TVerb, ParseResult, CancellationToken, Task<Result>> run,
        Func<ParseResult, bool>? writes = null
    )
        where TVerb : notnull
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(run);

        command.Action = new GuardedVerbAction(
            this,
            typeof(TVerb),
            writes ?? (_ => false),
            (services, parseResult, cancellationToken) =>
                run(
                    services.GetRequiredService<TVerb>(),
                    parseResult,
                    cancellationToken
                )
        );
    }

    private static Option<NashaEnvironment> CreateEnvOption()
    {
        Option<NashaEnvironment> option = new(EnvOptionName)
        {
            Description =
                "The data environment to act on. prod asks you to type 'prod' first.",
            HelpName = "local|test|prod",
            Recursive = true,
            DefaultValueFactory = _ => DefaultEnvironment,

            // Names only, so "--env 3" can't mean Prod.
            CustomParser = result =>
            {
                string? text =
                    result.Tokens.Count == 1 ? result.Tokens[0].Value : null;
                if (
                    NashaEnvironments.TryParse(
                        text,
                        out NashaEnvironment environment
                    )
                )
                {
                    return environment;
                }

                result.AddError(
                    $"{EnvOptionName} '{text}' is not one of local, test or prod."
                );
                return default;
            },
        };
        option.CompletionSources.Add("local", "test", "prod");
        return option;
    }

    private RootCommand CreateRootCommand()
    {
        RootCommand root = new(
            "SV Nasha utilities. Production needs --env prod and a typed confirmation."
        )
        {
            EnvOption,
        };

        // The version verb says more than --version would.
        root.Options.Remove(root.Options.OfType<VersionOption>().Single());

        root.Subcommands.Add(VersionCommand.Build(this));
        root.Subcommands.Add(ImportProjectsCommand.Build(this));
        root.Subcommands.Add(LogbookCommands.Build(this));
        root.Subcommands.Add(AuditCommands.Build(this));
        root.Subcommands.Add(UsersCommands.Build(this));
        root.Subcommands.Add(TrackingCommands.Build(this));
        root.Subcommands.Add(SettingsCommands.Build(this));
        root.Subcommands.Add(ExportCommands.Build(this));
        ImportCommands.AddTo(
            root.Subcommands.Single(command =>
                command.Name == ImportProjectsCommand.Name
            ),
            this
        );
        root.Subcommands.Add(ArchiveVerifyCommands.Build(this));
        return root;
    }
}
