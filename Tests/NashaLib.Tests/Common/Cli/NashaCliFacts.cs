/*
 * Module Name
 *
 *      NashaCliFacts.cs
 *
 * Abstract
 *
 *      NashaApp's real command tree: --env parsing, exit codes, and that no
 *      verb runs without the production guard.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.CommandLine;
using System.CommandLine.Completions;
using System.CommandLine.Help;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Azure.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NashaLib.Common;
using Xunit;

namespace NashaLib.Tests;

public class NashaCliFacts
{
    // Runs the real NashaCli with a scripted console; records which environment
    // services were built for.
    private sealed class Harness
    {
        public Harness(bool isInputInteractive, params string?[] inputLines)
        {
            Console = new FakeConsole(isInputInteractive, inputLines);
            Cli = new NashaCli(environment =>
            {
                BuiltFor.Add(environment);
                return BuildServices(
                    Console,
                    ConfiguredEnvironment ?? environment
                );
            });
        }

        public FakeConsole Console { get; }

        public NashaCli Cli { get; }

        public List<NashaEnvironment> BuiltFor { get; } = [];

        // Set to simulate a host that ignores --env.
        public NashaEnvironment? ConfiguredEnvironment { get; init; }

        public StringWriter HelpOut { get; } = new();

        public StringWriter HelpError { get; } = new();

        public bool VersionRan =>
            Console
                .OutWriter.ToString()
                .Contains("Environment:", StringComparison.Ordinal);

        public Task<int> RunAsync(params string[] args) =>
            RunAsync(CancellationToken.None, args);

        public Task<int> RunAsync(
            CancellationToken cancellationToken,
            params string[] args
        ) =>
            Cli.InvokeAsync(
                args,
                new InvocationConfiguration
                {
                    Output = HelpOut,
                    Error = HelpError,
                    ProcessTerminationTimeout = null,
                },
                cancellationToken
            );
    }

    private static ServiceProvider BuildServices(
        INashaConsole console,
        NashaEnvironment environment
    )
    {
        IConfigurationRoot configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    [NashaOptions.EnvironmentKey] = environment.ToString(),

                    // Storage is validated at startup for every environment but
                    // Local (the import verb needs it).
                    [
                        $"{StorageOptions.SectionName}:{nameof(StorageOptions.CosmosEndpoint)}"
                    ] = "https://nashatest-cosmos.documents.azure.com/",
                    [
                        $"{SecretStoreOptions.SectionName}:{nameof(SecretStoreOptions.VaultName)}"
                    ] = "svnasha-kv",
                    [
                        $"{StorageOptions.SectionName}:{nameof(StorageOptions.BlobEndpoint)}"
                    ] = "https://nashateststorage.blob.core.windows.net/",
                }
            )
            .Build();

        return new ServiceCollection()
            .AddSingleton(console)
            .AddNashaLib(configuration)
            .AddSingleton<TokenCredential>(
                new FakeTokenCredential("11111111-1111-1111-1111-111111111111")
            )
            .AddNashaStorage(configuration)
            .AddNashaCommands()
            .AddSingleton(new ServiceIdentity("NashaApp", "1"))
            .BuildServiceProvider(
                new ServiceProviderOptions
                {
                    ValidateOnBuild = true,
                    ValidateScopes = true,
                }
            );
    }

    private static string[] Split(string commandLine) =>
        commandLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    private static IEnumerable<Command> AllCommands(Command command) =>
        new[] { command }.Concat(command.Subcommands.SelectMany(AllCommands));

    [Fact]
    public async Task DefaultsToLocal()
    {
        Harness harness = new(isInputInteractive: false);

        int exitCode = await harness.RunAsync("version");

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Equal([NashaEnvironment.Local], harness.BuiltFor);
        Assert.Contains(
            "Environment: Local",
            harness.Console.OutWriter.ToString()
        );
        Assert.Equal(0, harness.Console.LinesRead);
    }

    [Theory]
    [InlineData("--env test version")]
    [InlineData("version --env test")]
    [InlineData("version --env=test")]
    [InlineData("version --env:test")]
    [InlineData("version --env TEST")]
    public async Task ReadsEnvBeforeOrAfterTheVerb(string commandLine)
    {
        Harness harness = new(isInputInteractive: false);

        int exitCode = await harness.RunAsync(Split(commandLine));

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Equal([NashaEnvironment.Test], harness.BuiltFor);
        Assert.Contains(
            "Environment: Test",
            harness.Console.OutWriter.ToString()
        );
    }

    [Theory]
    [InlineData("--env prod version")]
    [InlineData("version --env prod")]
    [InlineData("--env=prod version")]
    [InlineData("version --env PROD")]
    [InlineData("version --env Prod")]
    public async Task ProdRunsOnlyAfterConfirmation(string commandLine)
    {
        Harness harness = new(isInputInteractive: true, "prod");

        int exitCode = await harness.RunAsync(Split(commandLine));

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Equal(1, harness.Console.LinesRead);
        Assert.Contains("PRODUCTION", harness.Console.OutWriter.ToString());
        Assert.Contains(
            "Environment: Prod",
            harness.Console.OutWriter.ToString()
        );
    }

    [Theory]
    [InlineData("no")]
    [InlineData("yes")]
    [InlineData("PROD")]
    [InlineData(null)]
    public async Task ProdIsRefusedOnAnyOtherAnswer(string? answer)
    {
        Harness harness = new(isInputInteractive: true, answer);

        int exitCode = await harness.RunAsync("version", "--env", "prod");

        Assert.Equal(ExitCodes.Failed, exitCode);
        Assert.False(harness.VersionRan);
        Assert.Contains("Forbidden", harness.Console.ErrorWriter.ToString());
    }

    [Fact]
    public async Task ProdIsRefusedWhenInputIsRedirected()
    {
        Harness harness = new(isInputInteractive: false, "prod");

        int exitCode = await harness.RunAsync("version", "--env", "prod");

        Assert.Equal(ExitCodes.Failed, exitCode);
        Assert.False(harness.VersionRan);
        Assert.Equal(0, harness.Console.LinesRead);
    }

    [Fact]
    public async Task CancellationAtTheConfirmationDoesNotRunTheVerb()
    {
        Harness harness = new(isInputInteractive: true, "prod");
        using CancellationTokenSource cancellation =
            new CancellationTokenSource();
        await cancellation.CancelAsync();

        int exitCode = await harness.RunAsync(
            cancellation.Token,
            "version",
            "--env",
            "prod"
        );

        Assert.NotEqual(ExitCodes.Success, exitCode);
        Assert.False(harness.VersionRan);
    }

    // Option names are case-sensitive in System.CommandLine, so "--ENV" is an
    // unknown token, not a lowercase "--env".
    [Theory]
    [InlineData("version --env")]
    [InlineData("version --env=")]
    [InlineData("--env 3 version")]
    [InlineData("--env 0 version")]
    [InlineData("--env production version")]
    [InlineData("--env local --env prod version")]
    [InlineData("--env prod --env prod version")]
    [InlineData("version --env test --env=local")]
    [InlineData("version --ENV PROD")]
    public async Task RejectsBadEnvAsUsageWithoutRunningAnything(
        string commandLine
    )
    {
        Harness harness = new(isInputInteractive: true, "prod");

        int exitCode = await harness.RunAsync(Split(commandLine));

        Assert.Equal(ExitCodes.Usage, exitCode);
        Assert.Empty(harness.BuiltFor);
        Assert.Equal(0, harness.Console.LinesRead);
        Assert.NotEmpty(harness.HelpError.ToString());
    }

    [Fact]
    public async Task RejectsAnExplicitlyEmptyEnv()
    {
        Harness harness = new(isInputInteractive: true, "prod");

        int exitCode = await harness.RunAsync("version", "--env", " ");

        Assert.Equal(ExitCodes.Usage, exitCode);
        Assert.Empty(harness.BuiltFor);
    }

    [Theory]
    [InlineData("nope")]
    [InlineData("Version")]
    [InlineData("--env prod nope")]
    [InlineData("version extra")]
    [InlineData("--version")]
    public async Task RejectsUnknownVerbsAndArgumentsBeforeAskingForConfirmation(
        string commandLine
    )
    {
        Harness harness = new(isInputInteractive: true, "prod");

        int exitCode = await harness.RunAsync(Split(commandLine));

        Assert.Equal(ExitCodes.Usage, exitCode);
        Assert.Empty(harness.BuiltFor);
        Assert.Equal(0, harness.Console.LinesRead);
    }

    [Fact]
    public async Task NoVerbPrintsUsageAndIsAUsageError()
    {
        Harness harness = new(isInputInteractive: false);

        int exitCode = await harness.RunAsync();

        Assert.Equal(ExitCodes.Usage, exitCode);
        Assert.Contains("Usage:", harness.HelpOut.ToString());
        Assert.Contains(VersionCommand.Name, harness.HelpOut.ToString());
        Assert.Empty(harness.BuiltFor);
    }

    [Theory]
    [InlineData("-h")]
    [InlineData("--help")]
    [InlineData("version -h")]
    [InlineData("--env prod -h")]
    public async Task HelpPrintsUsageAndRunsNothing(string commandLine)
    {
        Harness harness = new(isInputInteractive: true, "prod");

        int exitCode = await harness.RunAsync(Split(commandLine));

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Contains("Usage:", harness.HelpOut.ToString());
        Assert.Contains(NashaCli.EnvOptionName, harness.HelpOut.ToString());
        Assert.Empty(harness.BuiltFor);
        Assert.Equal(0, harness.Console.LinesRead);
    }

    [Theory]
    [InlineData(false, null, ExitCodes.Failed, false)]
    [InlineData(true, "no", ExitCodes.Failed, false)]
    [InlineData(true, "prod", ExitCodes.Success, true)]
    public async Task ProdInAResponseFileStillNeedsConfirmation(
        bool isInputInteractive,
        string? answer,
        int expectedExitCode,
        bool expectRun
    )
    {
        string responseFile = Path.Combine(
            Path.GetTempPath(),
            $"nasha-{Guid.NewGuid():N}.rsp"
        );
        await File.WriteAllTextAsync(responseFile, "--env prod\n");
        try
        {
            Harness harness = new(isInputInteractive, answer);

            int exitCode = await harness.RunAsync(
                "@" + responseFile,
                "version"
            );

            Assert.Equal(expectedExitCode, exitCode);
            Assert.Equal([NashaEnvironment.Prod], harness.BuiltFor);
            Assert.Equal(expectRun, harness.VersionRan);
        }
        finally
        {
            File.Delete(responseFile);
        }
    }

    [Fact]
    public async Task EnvInAResponseFileAndOnTheCommandLineIsRepeated()
    {
        string responseFile = Path.Combine(
            Path.GetTempPath(),
            $"nasha-{Guid.NewGuid():N}.rsp"
        );
        await File.WriteAllTextAsync(responseFile, "--env local\n");
        try
        {
            Harness harness = new(isInputInteractive: true, "prod");

            int exitCode = await harness.RunAsync(
                "@" + responseFile,
                "version",
                "--env",
                "prod"
            );

            Assert.Equal(ExitCodes.Usage, exitCode);
            Assert.Empty(harness.BuiltFor);
        }
        finally
        {
            File.Delete(responseFile);
        }
    }

    [Fact]
    public async Task AHostThatIgnoresEnvIsABugAndRunsNothing()
    {
        Harness harness = new(isInputInteractive: true, "prod")
        {
            ConfiguredEnvironment = NashaEnvironment.Prod,
        };

        int exitCode = await harness.RunAsync("version", "--env", "local");

        Assert.NotEqual(ExitCodes.Success, exitCode);
        Assert.False(harness.VersionRan);
        Assert.Equal(0, harness.Console.LinesRead);
    }

    [Fact]
    public void EveryCommandActionGoesThroughTheGuard()
    {
        NashaCli cli = new Harness(isInputInteractive: false).Cli;
        List<Command> commands = AllCommands(cli.RootCommand).ToList();

        Assert.Contains(commands, command =>
            command.Name == VersionCommand.Name
        );
        foreach (Command? command in commands)
        {
            Assert.True(
                command.Action is null || command.Action is GuardedVerbAction,
                $"'{command.Name}' has an action that skips the production guard."
            );

            // A leaf with no action would be a verb that can't run; a leaf is
            // always a guarded verb.
            if (command.Subcommands.Count == 0)
            {
                Assert.IsType<GuardedVerbAction>(command.Action);
            }

            // Help only prints; any other option action could run code without
            // the guard.
            foreach (Option option in command.Options)
            {
                Assert.True(
                    option.Action is null || option.Action is HelpAction,
                    $"Option '{option.Name}' on '{command.Name}' has its own action."
                );
            }
        }

        // Tab completion only prints suggestions.
        Assert.All(cli.RootCommand.Directives, directive =>
            Assert.IsType<SuggestDirective>(directive)
        );
        Assert.True(cli.EnvOption.Recursive);
        Assert.Contains(cli.EnvOption, cli.RootCommand.Options);
    }

    [Fact]
    public void EveryVerbResolvesFromDependencyInjection()
    {
        using ServiceProvider services = BuildServices(
            new FakeConsole(isInputInteractive: false),
            NashaEnvironment.Local
        );
        NashaCli cli = new Harness(isInputInteractive: false).Cli;

        foreach (
            GuardedVerbAction action in AllCommands(cli.RootCommand)
                .Select(command => command.Action)
                .OfType<GuardedVerbAction>()
        )
        {
            Assert.NotNull(services.GetRequiredService(action.VerbType));
        }
    }

    [Fact]
    public void ImportAndTheOneOffVerbsOnlyCountAsWritingWithApply()
    {
        NashaCli cli = new Harness(isInputInteractive: false).Cli;

        bool Writes(params string[] args)
        {
            ParseResult parse = cli.RootCommand.Parse(args);
            return (
                (GuardedVerbAction)parse.CommandResult.Command.Action!
            ).WritesFor(parse);
        }

        Assert.True(Writes("import", "x"));
        Assert.True(Writes("import", "files", "x", "--apply"));
        Assert.True(Writes("import", "people-map", "x"));
        Assert.False(Writes("logbook", "carry-over-costs"));
        Assert.True(Writes("logbook", "carry-over-costs", "--apply"));
        Assert.False(Writes("logbook", "migrate-statuses"));
        Assert.True(Writes("logbook", "migrate-statuses", "--apply"));
        Assert.False(
            Writes("logbook", "reassign-person", "--from", "a", "--to", "b")
        );
        Assert.True(
            Writes(
                "logbook",
                "reassign-person",
                "--from",
                "a",
                "--to",
                "b",
                "--apply"
            )
        );
        Assert.False(Writes("logbook", "reassign-people", "map.json"));
        Assert.True(
            Writes("logbook", "reassign-people", "map.json", "--apply")
        );
        Assert.False(Writes("logbook", "clean-pending"));
        Assert.True(Writes("logbook", "clean-pending", "--apply"));
        Assert.False(Writes("version"));
    }

    [Fact]
    public async Task AnUnguardedActionIsRefusedAtRuntime()
    {
        Harness harness = new(isInputInteractive: false);
        Command rogue = new("rogue");
        rogue.SetAction(_ => ExitCodes.Success);
        harness.Cli.RootCommand.Subcommands.Add(rogue);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            harness.RunAsync("rogue", "--env", "prod")
        );
    }
}
