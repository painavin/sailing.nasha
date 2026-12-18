/*
 * Module Name
 *
 *      CommandDurationFacts.cs
 *
 * Abstract
 *
 *      The "Took ..." line: the formatter, and when a verb prints it (after the
 *      prompt, on success and failure).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.CommandLine;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Azure.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using NashaLib.Common;
using Xunit;

namespace NashaLib.Tests;

public class CommandDurationFacts
{
    [Theory]
    [InlineData(0, "Took 0 ms.")]
    [InlineData(240, "Took 240 ms.")]
    [InlineData(999, "Took 999 ms.")]
    [InlineData(1000, "Took 1.0 s.")]
    [InlineData(12_340, "Took 12.3 s.")]
    [InlineData(59_900, "Took 59.9 s.")]
    [InlineData(59_960, "Took 1 min 00 s.")]
    [InlineData(60_000, "Took 1 min 00 s.")]
    [InlineData(125_000, "Took 2 min 05 s.")]
    [InlineData(3_599_000, "Took 59 min 59 s.")]
    [InlineData(3_600_000, "Took 1 h 00 min 00 s.")]
    [InlineData(3_725_000, "Took 1 h 02 min 05 s.")]
    public void FormatsTheEdges(long milliseconds, string expected) =>
        Assert.Equal(
            expected,
            CommandDuration.Format(TimeSpan.FromMilliseconds(milliseconds))
        );

    [Fact]
    public void ANegativeDurationIsZero() =>
        Assert.Equal(
            "Took 0 ms.",
            CommandDuration.Format(TimeSpan.FromSeconds(-3))
        );

    // A verb whose behaviour the test sets: it may advance the fake clock, then
    // return, fail or throw.
    private sealed class ProbeVerb(
        FakeTimeProvider clock,
        INashaConsole console
    )
    {
        public static Func<
            FakeTimeProvider,
            Task<Result>
        > Behaviour { get; set; } = _ => Task.FromResult(Result.Success());

        public async Task<Result> RunAsync()
        {
            await console.Out.WriteLineAsync("verb output");
            return await Behaviour(clock);
        }
    }

    // Reading a line advances the fake clock, as a person typing would.
    private sealed class TimedConsole(
        FakeTimeProvider clock,
        bool interactive,
        string?[] input
    ) : INashaConsole
    {
        private readonly FakeConsole _inner = new(interactive, input);

        public bool IsInputInteractive => _inner.IsInputInteractive;

        public int Width => _inner.Width;

        public TextWriter Out => _inner.Out;

        public TextWriter Error => _inner.Error;

        public string AllError => _inner.ErrorWriter.ToString();

        public string AllOut => _inner.OutWriter.ToString();

        public ValueTask<string?> ReadLineAsync(
            CancellationToken cancellationToken
        )
        {
            clock.Advance(TimeSpan.FromSeconds(30));
            return _inner.ReadLineAsync(cancellationToken);
        }
    }

    private sealed class Harness
    {
        private readonly FakeTimeProvider _clock = new();

        public Harness(
            bool interactive,
            Func<FakeTimeProvider, Task<Result>>? behaviour = null,
            params string?[] input
        )
        {
            ProbeVerb.Behaviour = behaviour
                ?? (_ => Task.FromResult(Result.Success()));
            Console = new TimedConsole(_clock, interactive, input);
            Cli = new NashaCli(BuildServices);
            Command probe = new("probe");
            Cli.SetVerbAction<ProbeVerb>(probe, (verb, _, _) =>
                verb.RunAsync()
            );
            Cli.RootCommand.Subcommands.Add(probe);
        }

        public TimedConsole Console { get; }

        public NashaCli Cli { get; }

        public StringWriter HelpOut { get; } = new();

        public StringWriter HelpError { get; } = new();

        private ServiceProvider BuildServices(NashaEnvironment environment)
        {
            IConfigurationRoot configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(
                    new Dictionary<string, string?>
                    {
                        [NashaOptions.EnvironmentKey] = environment.ToString(),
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
                .AddSingleton<INashaConsole>(Console)
                .AddNashaLib(configuration)
                .AddSingleton<TokenCredential>(
                    new FakeTokenCredential(
                        "11111111-1111-1111-1111-111111111111"
                    )
                )
                .AddNashaStorage(configuration)
                .AddNashaCommands()
                .AddSingleton(new ServiceIdentity("NashaApp", "1"))
                .AddSingleton(_clock)
                .AddSingleton<TimeProvider>(_clock)
                .AddTransient<ProbeVerb>()
                .BuildServiceProvider(
                    new ServiceProviderOptions
                    {
                        ValidateOnBuild = true,
                        ValidateScopes = true,
                    }
                );
        }

        public Task<int> RunAsync(params string[] args) =>
            Cli.InvokeAsync(
                args,
                new InvocationConfiguration
                {
                    Output = HelpOut,
                    Error = HelpError,
                    ProcessTerminationTimeout = null,
                },
                CancellationToken.None
            );
    }

    private static Task<Result> TwoSeconds(FakeTimeProvider clock)
    {
        clock.Advance(TimeSpan.FromSeconds(2));
        return Task.FromResult(Result.Success());
    }

    [Fact]
    public async Task ASuccessfulVerbPrintsItOnceAfterItsOutput()
    {
        Harness harness = new(interactive: false, TwoSeconds);

        int exitCode = await harness.RunAsync("probe");

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Equal(
            "verb output" + Environment.NewLine,
            harness.Console.AllOut
        );
        Assert.Equal(
            "Took 2.0 s." + Environment.NewLine,
            harness.Console.AllError
        );
    }

    [Fact]
    public async Task AFailedVerbPrintsItAfterTheErrorAndKeepsItsExitCode()
    {
        Harness harness = new(interactive: false, clock =>
        {
            clock.Advance(TimeSpan.FromMilliseconds(240));
            return Task.FromResult<Result>(Error.NotFound("nothing there"));
        });

        int exitCode = await harness.RunAsync("probe");

        Assert.Equal(ExitCodes.Failed, exitCode);
        Assert.Equal(
            $"error (NotFound): nothing there{Environment.NewLine}Took 240 ms.{Environment.NewLine}",
            harness.Console.AllError
        );
    }

    [Fact]
    public async Task AThrowingVerbPrintsItAndTheDefaultExceptionHandlerStillReportsIt()
    {
        Harness harness = new(interactive: false, clock =>
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            throw new InvalidOperationException("boom");
        });

        // System.CommandLine's default handler catches it, prints it and
        // returns a non-zero exit code, as without the time line.
        int exitCode = await harness.RunAsync("probe");

        Assert.NotEqual(ExitCodes.Success, exitCode);
        Assert.Contains("boom", harness.HelpError.ToString());
        Assert.Equal(
            "Took 1.0 s." + Environment.NewLine,
            harness.Console.AllError
        );
    }

    [Fact]
    public async Task TheProdConfirmationWaitIsNotCounted()
    {
        Harness harness = new(interactive: true, TwoSeconds, "prod");

        int exitCode = await harness.RunAsync("probe", "--env", "prod");

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Equal(
            "Took 2.0 s." + Environment.NewLine,
            harness.Console.AllError
        );
    }

    [Fact]
    public async Task ARefusedConfirmationPrintsNoTime()
    {
        Harness harness = new(interactive: true, null, "no");

        int exitCode = await harness.RunAsync("probe", "--env", "prod");

        Assert.Equal(ExitCodes.Failed, exitCode);
        Assert.DoesNotContain("Took", harness.Console.AllError);
        Assert.DoesNotContain("Took", harness.Console.AllOut);
    }

    [Theory]
    [InlineData("--help")]
    [InlineData("probe -h")]
    [InlineData("nope")]
    [InlineData("probe --env bad")]
    public async Task HelpAndParseErrorsPrintNoTime(string commandLine)
    {
        Harness harness = new(interactive: false);

        await harness.RunAsync(commandLine.Split(' '));

        Assert.DoesNotContain(
            "Took",
            harness.Console.AllError
                + harness.Console.AllOut
                + harness.HelpOut
                + harness.HelpError
        );
    }
}
