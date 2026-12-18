/*
 * Module Name
 *
 *      GuardedVerbAction.cs
 *
 * Abstract
 *
 *      Every verb's action: builds services for the parsed --env, runs the
 *      production guard, then the verb.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.CommandLine;
using System.CommandLine.Invocation;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace NashaLib.Common;

public sealed class GuardedVerbAction : AsynchronousCommandLineAction
{
    private readonly NashaCli _cli;
    private readonly Func<ParseResult, bool> _writes;
    private readonly Func<
        IServiceProvider,
        ParseResult,
        CancellationToken,
        Task<Result>
    > _run;

    // Internal, so only NashaCli.SetVerbAction can create one.
    internal GuardedVerbAction(
        NashaCli cli,
        Type verbType,
        Func<ParseResult, bool> writes,
        Func<IServiceProvider, ParseResult, CancellationToken, Task<Result>> run
    )
    {
        _cli = cli;
        VerbType = verbType;
        _writes = writes;
        _run = run;
    }

    public Type VerbType { get; }

    // True when this run changes data, so on Prod it must also pass the owner
    // sign-in check.
    public bool WritesFor(ParseResult parseResult) => _writes(parseResult);

    public override async Task<int> InvokeAsync(
        ParseResult parseResult,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(parseResult);

        NashaEnvironment environment = parseResult.GetValue(_cli.EnvOption);
        IServiceProvider services = _cli.BuildServices(environment);
        try
        {
            await services
                .GetRequiredService<IAsyncStartupValidator>()
                .ValidateAsync(cancellationToken);

            // A host that ignored --env would make the guard check the wrong
            // environment.
            NashaEnvironment configured = services
                .GetRequiredService<IOptions<NashaOptions>>()
                .Value.Environment;
            if (configured != environment)
            {
                throw new InvalidOperationException(
                    $"The host configured {configured}, but {NashaCli.EnvOptionName} selected {environment}."
                );
            }

            INashaConsole console =
                services.GetRequiredService<INashaConsole>();
            Result confirmed = await services
                .GetRequiredService<ProductionGuard>()
                .ConfirmAsync(
                    environment,
                    WritesFor(parseResult),
                    cancellationToken
                );
            if (confirmed.IsFailure)
            {
                await WriteErrorAsync(console, confirmed.Error);
                return ExitCodes.Failed;
            }

            // The clock starts after the prompt, so typing "prod" is not
            // counted; stderr keeps the line out of piped data.
            TimeProvider clock = services.GetRequiredService<TimeProvider>();
            long startedAt = clock.GetTimestamp();
            try
            {
                Result result = await _run(
                    services,
                    parseResult,
                    cancellationToken
                );
                if (result.IsFailure)
                {
                    await WriteErrorAsync(console, result.Error);
                    return ExitCodes.Failed;
                }

                return ExitCodes.Success;
            }
            finally
            {
                await console.Error.WriteLineAsync(
                    CommandDuration.Format(clock.GetElapsedTime(startedAt))
                );
            }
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

    private static Task WriteErrorAsync(INashaConsole console, Error error) =>
        console.Error.WriteLineAsync($"error ({error.Kind}): {error.Message}");
}

// The final "Took ..." line every verb prints once its action has started.
public static class CommandDuration
{
    public static string Format(TimeSpan elapsed)
    {
        long ms = (long)
            Math.Round(
                Math.Max(elapsed.TotalMilliseconds, 0),
                MidpointRounding.AwayFromZero
            );
        if (ms < 1000)
        {
            return $"Took {ms} ms.";
        }

        // 59.95 s and up would print as 60.0 s, so it moves to the minutes
        // form.
        if (ms < 59_950)
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"Took {ms / 1000.0:0.0} s."
            );
        }

        long totalSeconds = (ms + 500) / 1000;
        long hours = totalSeconds / 3600;
        long minutes = totalSeconds % 3600 / 60;
        long seconds = totalSeconds % 60;
        return hours > 0
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"Took {hours} h {minutes:00} min {seconds:00} s."
            )
            : string.Create(
                CultureInfo.InvariantCulture,
                $"Took {minutes} min {seconds:00} s."
            );
    }
}
