/*
 * Module Name
 *
 *      TrackingCommands.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/position-data.md section 1
 *      docs/architecture/tracking/position-data.md section 9
 *
 * Abstract
 *
 *      The "NashaApp tracking" group: one-off verbs on the position data.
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
