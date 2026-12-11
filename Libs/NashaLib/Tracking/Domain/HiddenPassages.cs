/*
 * Module Name
 *
 *      HiddenPassages.cs
 *
 * Abstract
 *
 *      The Owner's hidden passages (S5): each is a time span plus the id of the Leg it was made from. The public builder hides every
 *      Leg whose span overlaps a hidden span, so a Leg that a changed splitter setting re-splits stays hidden. Pure: no I/O.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

using NashaLib.Settings;

namespace NashaLib.Tracking;

public sealed record HiddenPassage(string SegmentId, DateTimeOffset Start, DateTimeOffset End);

// Visible true removes every entry that has this id or overlaps its span; false adds the span unless it is already covered.
public sealed record PassageVisibilityChange(HiddenPassage Passage, bool Visible);

// The stored document body. `Hidden` is the whole set; `DocumentType` is the `type` in the logbook container.
public sealed record PassageVisibility(IReadOnlyList<HiddenPassage> Hidden)
{
    public const string DocumentType = "passage-visibility";

    public static string IdOf(string vesselId) => $"{DocumentType}:{vesselId}";
}

public static class HiddenPassages
{
    // S5: a bound on the one document, not a privacy rule; the Owner hides a handful of passages.
    [FixedLimit(FixedLimitArea.Privacy, "Most passages the Owner can hide from the public at once", "passages")]
    public const int MaxHidden = 500;

    // Closed on both ends: spans that share one instant overlap, so a doubtful case hides rather than publishes.
    public static bool Overlaps(DateTimeOffset start, DateTimeOffset end, HiddenPassage hidden) =>
        start <= hidden.End && hidden.Start <= end;

    public static bool IsHidden(DateTimeOffset start, DateTimeOffset end, IEnumerable<HiddenPassage> hidden)
    {
        ArgumentNullException.ThrowIfNull(hidden);

        return hidden.Any(entry => Overlaps(start, end, entry));
    }

    // How many hidden spans overlap none of the stored Legs: kept, counted and shown to the Owner, never dropped.
    public static int CountUnmatched(IReadOnlyList<HiddenPassage> hidden, IEnumerable<(DateTimeOffset Start, DateTimeOffset End)> legs)
    {
        ArgumentNullException.ThrowIfNull(hidden);
        ArgumentNullException.ThrowIfNull(legs);

        List<(DateTimeOffset Start, DateTimeOffset End)> spans = [.. legs];
        return hidden.Count(entry => !spans.Any(leg => Overlaps(leg.Start, leg.End, entry)));
    }

    // The new set, or null when the change would alter nothing (so the caller writes and audits only real changes).
    public static IReadOnlyList<HiddenPassage>? Apply(IReadOnlyList<HiddenPassage> current, PassageVisibilityChange change)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(change);

        HiddenPassage passage = change.Passage;
        if (change.Visible)
        {
            List<HiddenPassage> kept = current
                .Where(entry => entry.SegmentId != passage.SegmentId && !Overlaps(passage.Start, passage.End, entry))
                .ToList();
            return kept.Count == current.Count ? null : kept;
        }

        if (IsHidden(passage.Start, passage.End, current) || current.Any(entry => entry.SegmentId == passage.SegmentId))
        {
            return null;
        }

        return [.. current.Append(passage).OrderBy(entry => entry.Start).ThenBy(entry => entry.SegmentId, StringComparer.Ordinal)];
    }

    // Spans only (never an id): what the public stamp holds, so a different hidden set never matches a stored record.
    public static string Fingerprint(IEnumerable<HiddenPassage> hidden)
    {
        ArgumentNullException.ThrowIfNull(hidden);

        IOrderedEnumerable<string> lines = hidden
            .Select(entry => string.Create(CultureInfo.InvariantCulture, $"{entry.Start.ToUnixTimeMilliseconds()}|{entry.End.ToUnixTimeMilliseconds()}"))
            .Order(StringComparer.Ordinal);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', lines))));
    }
}
