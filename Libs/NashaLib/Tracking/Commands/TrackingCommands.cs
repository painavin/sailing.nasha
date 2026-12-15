/*
 * Module Name
 *
 *      TrackingCommands.cs
 *
 * Abstract
 *
 *      The "NashaApp tracking" group: one-off verbs on the position data (docs/architecture/tracking/position-data.md sections 1 and 9).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.CommandLine;

using NashaLib.Common;

namespace NashaLib.Tracking;

internal static class TrackingCommands
{
    public const string Name = "tracking";

    public static Command Build(NashaCli cli)
    {
        ArgumentNullException.ThrowIfNull(cli);

        return new Command(Name, "Position tracking data.")
        {
            ImportGarminCommand.BuildVerb(cli),
            StatsCommand.BuildVerb(cli),
            ProcessCommand.BuildVerb(cli),
        };
    }
}
