/*
 * Module Name
 *
 *      PublicPassagesInput.cs
 *
 * Abstract
 *
 *      Test helper: turns a flat list of GPS fixes into the builder's input
 *      (stored legs with their lines, and the reference GPS fixes), splitting
 *      where two GPS fixes are more than six hours apart, as a stand-in for the
 *      passage log. GPS fixes dated ahead of the clock make no leg but stay in
 *      the reference GPS fixes, as the processor does.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using NashaLib.Tracking;

namespace NashaLib.Tests;

internal static class PublicPassagesInput
{
    public static readonly TimeSpan Gap = TimeSpan.FromHours(6);

    public static (List<PublicLeg> Legs, List<GpsFix> References) Split(
        IReadOnlyList<GpsFix> gpsFixes,
        DateTimeOffset? now = null
    )
    {
        List<GpsFix> valid = gpsFixes
            .Where(gpsFix => gpsFix.Valid)
            .OrderBy(gpsFix => gpsFix.Time)
            .ToList();
        List<GpsFix> trusted = now is { } clock
            ? valid
                .Where(gpsFix =>
                    gpsFix.Time <= clock + PublicPassagesBuilder.FutureTolerance
                )
                .ToList()
            : valid;
        List<PublicLeg> legs = new();
        List<GpsFix> current = new();
        void Close()
        {
            if (current.Count > 0)
            {
                legs.Add(
                    new PublicLeg(
                        current[0].Time,
                        current[^1].Time,
                        Open: false,
                        current,
                        PublicVisible: true
                    )
                );
            }

            current = [];
        }

        foreach (GpsFix gpsFix in trusted)
        {
            if (current.Count > 0 && gpsFix.Time - current[^1].Time > Gap)
            {
                Close();
            }

            current.Add(gpsFix);
        }

        Close();
        return (legs, valid);
    }

    public static PublicPassagesRequest Request(
        IReadOnlyList<GpsFix> gpsFixes,
        DateTimeOffset since,
        DateTimeOffset cutoff,
        DateTimeOffset? now = null,
        double holdBackNm = 25,
        IReadOnlyList<PrivacyZoneArea>? zones = null,
        bool rulesOff = false,
        bool openLast = false,
        IReadOnlyList<int>? hiddenLegs = null
    )
    {
        (List<PublicLeg> legs, List<GpsFix> references) = Split(gpsFixes, now);
        if (openLast && legs.Count > 0)
        {
            legs[^1] = legs[^1] with { Open = true };
        }

        foreach (int legIdx in hiddenLegs ?? [])
        {
            legs[legIdx] = legs[legIdx] with { PublicVisible = false };
        }

        return new PublicPassagesRequest(legs, references, since, cutoff)
        {
            Now = now,
            HoldBackNm = holdBackNm,
            Zones = zones ?? [],
            RulesOff = rulesOff,
        };
    }
}
