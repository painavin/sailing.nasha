/*
 * Module Name
 *
 *      VersionCommand.cs
 *
 * Abstract
 *
 *      "NashaApp version": prints the version, the build date and the
 *      environment the command line selected.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.CommandLine;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;

namespace NashaLib.Common;

public sealed class VersionCommand(
    ServiceIdentity identity,
    IOptions<NashaOptions> options,
    INashaConsole console
)
{
    public const string Name = "version";

    public static Command Build(NashaCli cli)
    {
        ArgumentNullException.ThrowIfNull(cli);

        Command command = new(
            Name,
            "Print the version, build date and selected environment."
        );
        cli.SetVerbAction<VersionCommand>(
            command,
            (verb, _, cancellationToken) => verb.RunAsync(cancellationToken)
        );
        return command;
    }

    public async Task<Result> RunAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        string buildDate = identity
            .BuildDate?.ToUniversalTime()
            .ToString(
                ServiceIdentity.BuildDateFormat,
                CultureInfo.InvariantCulture
            )
            ?? "unknown";

        await console.Out.WriteLineAsync($"{identity.Name} {identity.Version}");
        await console.Out.WriteLineAsync($"Built: {buildDate}");
        await console.Out.WriteLineAsync(
            $"Environment: {options.Value.Environment}"
        );
        return Result.Success();
    }
}
