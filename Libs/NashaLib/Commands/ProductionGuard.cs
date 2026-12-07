/*
 * Module Name
 *
 *      ProductionGuard.cs
 *
 * Abstract
 *
 *      Makes a person type "prod" before any NashaApp verb runs against production (design rule 2).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Threading;
using System.Threading.Tasks;

namespace NashaLib.Commands;

public sealed class ProductionGuard(INashaConsole console)
{
    public const string ConfirmationWord = "prod";

    // Design rule 2's Azure sign-in check (Navin's own identity) is added with the first real production verb.
    public async Task<Result> ConfirmAsync(NashaEnvironment environment, CancellationToken cancellationToken)
    {
        if (environment != NashaEnvironment.Prod)
        {
            return Result.Success();
        }

        if (!console.IsInputInteractive)
        {
            return Error.Forbidden("--env prod needs an interactive confirmation, but input is redirected.");
        }

        await console.Out.WriteAsync($"This acts on PRODUCTION data. Type '{ConfirmationWord}' to continue: ");
        var answer = await console.ReadLineAsync(cancellationToken);

        return string.Equals(answer?.Trim(), ConfirmationWord, StringComparison.Ordinal)
            ? Result.Success()
            : Error.Forbidden("Production was not confirmed; nothing was done.");
    }
}
