/*
 * Module Name
 *
 *      GuardedVerbAction.cs
 *
 * Abstract
 *
 *      Every verb's action: builds services for the parsed --env, runs the production guard, then the verb.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.CommandLine;
using System.CommandLine.Invocation;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace NashaLib.Commands;

public sealed class GuardedVerbAction : AsynchronousCommandLineAction
{
    private readonly NashaCli _cli;
    private readonly Func<ParseResult, bool> _writes;
    private readonly Func<IServiceProvider, ParseResult, CancellationToken, Task<Result>> _run;

    // Internal, so only NashaCli.SetVerbAction can create one.
    internal GuardedVerbAction(
        NashaCli cli,
        Type verbType,
        Func<ParseResult, bool> writes,
        Func<IServiceProvider, ParseResult, CancellationToken, Task<Result>> run)
    {
        _cli = cli;
        VerbType = verbType;
        _writes = writes;
        _run = run;
    }

    public Type VerbType { get; }

    // True when this run changes data, so on Prod it must also pass the owner sign-in check.
    public bool WritesFor(ParseResult parseResult) => _writes(parseResult);

    public override async Task<int> InvokeAsync(ParseResult parseResult, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(parseResult);

        var environment = parseResult.GetValue(_cli.EnvOption);
        var services = _cli.BuildServices(environment);
        try
        {
            await services.GetRequiredService<IAsyncStartupValidator>().ValidateAsync(cancellationToken);

            // A host that ignored --env would make the guard check the wrong environment.
            var configured = services.GetRequiredService<IOptions<NashaOptions>>().Value.Environment;
            if (configured != environment)
            {
                throw new InvalidOperationException(
                    $"The host configured {configured}, but {NashaCli.EnvOptionName} selected {environment}.");
            }

            var console = services.GetRequiredService<INashaConsole>();
            var confirmed = await services.GetRequiredService<ProductionGuard>().ConfirmAsync(environment, WritesFor(parseResult), cancellationToken);
            if (confirmed.IsFailure)
            {
                await WriteErrorAsync(console, confirmed.Error);
                return ExitCodes.Failed;
            }

            var result = await _run(services, parseResult, cancellationToken);
            if (result.IsFailure)
            {
                await WriteErrorAsync(console, result.Error);
                return ExitCodes.Failed;
            }

            return ExitCodes.Success;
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
