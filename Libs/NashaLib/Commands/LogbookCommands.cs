/*
 * Module Name
 *
 *      LogbookCommands.cs
 *
 * Abstract
 *
 *      The "NashaApp logbook" group: one-off maintenance verbs that rewrite stored logbook documents.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.CommandLine;

namespace NashaLib.Commands;

internal static class LogbookCommands
{
    public const string Name = "logbook";

    public static Command Build(NashaCli cli)
    {
        ArgumentNullException.ThrowIfNull(cli);

        return new Command(Name, "Logbook maintenance.")
        {
            CarryOverCostsCommand.BuildVerb(cli),
            MigrateStatusesCommand.BuildVerb(cli),
        };
    }
}
