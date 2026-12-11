/*
 * Module Name
 *
 *      PublicPassagesInput.cs
 *
 * Abstract
 *
 *      Test helper: turns a flat list of fixes into the builder's input (stored legs with their lines, and the reference
 *      fixes), splitting where two fixes are more than six hours apart, as a stand-in for the passage log. Fixes dated ahead
 *      of the clock make no leg but stay in the reference fixes, as the processor does.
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

    public static (List<PublicLeg> Legs, List<PositionFix> References) Split(IReadOnlyList<PositionFix> fixes, DateTimeOffset? now = null)
    {
        var valid = fixes.Where(fix => fix.Valid).OrderBy(fix => fix.Time).ToList();
        var trusted = now is { } clock ? valid.Where(fix => fix.Time <= clock + PublicPassagesBuilder.FutureTolerance).ToList() : valid;
        var legs = new List<PublicLeg>();
        var current = new List<PositionFix>();
        void Close()
        {
            if (current.Count > 0)
            {
                legs.Add(new PublicLeg(current[0].Time, current[^1].Time, Open: false, current));
            }

            current = [];
        }

        foreach (var fix in trusted)
        {
            if (current.Count > 0 && fix.Time - current[^1].Time > Gap)
            {
                Close();
            }

            current.Add(fix);
        }

        Close();
        return (legs, valid);
    }

    public static PublicPassagesRequest Request(
        IReadOnlyList<PositionFix> fixes, DateTimeOffset since, DateTimeOffset cutoff, DateTimeOffset? now = null, double holdBackNm = 25, IReadOnlyList<PrivacyZoneArea>? zones = null, bool rulesOff = false, bool openLast = false)
    {
        var (legs, references) = Split(fixes, now);
        if (openLast && legs.Count > 0)
        {
            legs[^1] = legs[^1] with { Open = true };
        }

        return new PublicPassagesRequest(legs, references, since, cutoff) { Now = now, HoldBackNm = holdBackNm, Zones = zones ?? [], RulesOff = rulesOff };
    }
}
