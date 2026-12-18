/*
 * Module Name
 *
 *      Vessels.cs
 *
 * Reference
 *
 *      docs/architecture/boat/vessels.md section 1
 *
 * Abstract
 *
 *      The vessel ids every record carries: the real boat and the simulated
 *      one.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;

namespace NashaLib.Common;

public static class Vessels
{
    public const string Nasha = "nasha";

    // Simulator data is never shown below Editor, so Crew never mistake it for
    // the real boat.
    public const string Sim = "sim";

    private static readonly HashSet<string> _known = new(StringComparer.Ordinal)
    {
        Nasha,
        Sim,
    };

    public static IReadOnlyList<string> All { get; } = [Nasha, Sim];

    public static bool IsKnown(string? vesselId) =>
        vesselId is not null && _known.Contains(vesselId);

    // The least role that may see a vessel's records at all, before the area's
    // own rule.
    public static Role ReadRole(string vesselId) =>
        vesselId == Sim ? Role.Editor : Role.Public;
}
