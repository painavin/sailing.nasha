/*
 * Module Name
 *
 *      LogbookCommands.cs
 *
 * Abstract
 *
 *      The "NashaApp logbook" group: one-off maintenance verbs on the stored
 *      logbook documents (verify only reads).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.CommandLine;
using NashaLib.Common;

namespace NashaLib.Logbook;

internal static class LogbookCommands
{
    public const string Name = "logbook";

    public static Command Build(NashaCli cli)
    {
        ArgumentNullException.ThrowIfNull(cli);

        return new Command(Name, "Logbook maintenance.")
        {
            CarryOverCostsCommand.BuildVerb(cli),
            CleanOrphansCommand.BuildVerb(cli),
            CleanPendingCommand.BuildVerb(cli),
            LogbookPeopleCommand.BuildVerb(cli),
            MigrateStatusesCommand.BuildVerb(cli),
            ReassignPeopleCommand.BuildVerb(cli),
            ReassignPersonCommand.BuildVerb(cli),
            RetirePersonCommand.BuildVerb(cli),
            VerifyCommand.BuildVerb(cli),
        };
    }
}
