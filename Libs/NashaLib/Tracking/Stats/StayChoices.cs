/*
 * Module Name
 *
 *      StayChoices.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-privacy.md section 5
 *      docs/architecture/tracking/gps-fix-privacy.md section 9
 *
 * Abstract
 *
 *      What a processing run keeps of the Owner's choices on Stays (open item
 *      #75): the Stay's own public flag and the kind the Owner set. Both
 *      survive a run and a rebuild by Stay id; a new Stay overlapping a Stay
 *      the Owner hid, or one whose kind the Owner set, takes that choice
 *      (hidden wins; the largest overlap wins for a kind). A hidden Leg never
 *      hides a Stay. Pure.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;

namespace NashaLib.Tracking;

internal sealed record StayChoiceOutcome(
    IReadOnlyList<Segment> Segments,
    int HiddenByOverlap,
    int KindsByOverlap,
    IReadOnlyList<string> ForceHidden
)
{
    public int PlacesByOverlap { get; init; }
}

internal sealed class StayChoices
{
    private readonly HashSet<string> _hiddenIds = new(StringComparer.Ordinal);

    // A visible stored Laid up (Detected) Stay: the detector always hides one,
    // so only the Owner can have shown it (open item #123).
    private readonly HashSet<string> _shownIds = new(StringComparer.Ordinal);

    private readonly Dictionary<string, StayKind> _ownerKinds = new(
        StringComparer.Ordinal
    );

    private readonly Dictionary<string, string> _ownerPlaces = new(
        StringComparer.Ordinal
    );

    private readonly List<(
        DateTimeOffset Start,
        DateTimeOffset End,
        string Name
    )> _ownerPlaceSpans = [];

    private readonly List<(
        DateTimeOffset Start,
        DateTimeOffset End
    )> _hiddenSpans = [];

    private readonly List<(
        DateTimeOffset Start,
        DateTimeOffset End,
        StayKind Kind
    )> _ownerSpans = [];

    public static StayChoices None => new();

    public int HiddenKept { get; private set; }

    public int HiddenLost { get; private set; }

    public int KindsKept { get; private set; }

    public int KindsLost { get; private set; }

    // The same for a place name the Owner set (none can be set yet, but a
    // stored one is carried exactly like a kind).
    public int PlacesKept { get; private set; }

    public int PlacesLost { get; private set; }

    // A rebuild: the stored documents are read tolerantly (they are purged
    // next), so a flag or kind is carried by id and by span.
    public static StayChoices FromRebuild(
        IReadOnlyList<StoredLegVisibility> stored,
        HashSet<string> newIds
    )
    {
        ArgumentNullException.ThrowIfNull(stored);
        ArgumentNullException.ThrowIfNull(newIds);

        StayChoices choices = new();
        foreach (
            StoredLegVisibility item in stored.Where(item =>
                Segment.KindOfId(item.Id) == SegmentKind.Stay
            )
        )
        {
            if (!item.PublicVisible)
            {
                choices._hiddenIds.Add(item.Id);
                choices.Count(newIds.Contains(item.Id), hidden: true);
                choices.AddHiddenSpan(item.Start, item.End);
            }

            if (
                item.PublicVisible
                && StayKindDetector.HidesByDefault(
                    item.StayKind,
                    item.StayKindSource
                )
            )
            {
                choices._shownIds.Add(item.Id);
            }

            // A kind that cannot be read is an Owner's choice we cannot carry:
            // counted as lost so the rebuild asks first.
            if (item.StayKindUnreadable)
            {
                choices.KindsLost++;
            }
            else if (
                item is
                { StayKindSource: ValueSource.Owner, StayKind: { } kind }
            )
            {
                choices._ownerKinds[item.Id] = kind;
                choices.Count(newIds.Contains(item.Id), hidden: false);
                if (item.Start is { } start && item.End is { } end)
                {
                    choices._ownerSpans.Add((start, end, kind));
                }
            }
        }

        foreach (
            StoredLegVisibility item in stored.Where(item =>
                Segment.KindOfId(item.Id) == SegmentKind.Stay
            )
        )
        {
            if (item.PlaceUnreadable)
            {
                choices.PlacesLost++;
            }
            else if (
                item is { PlaceSource: ValueSource.Owner, Place: { } name }
            )
            {
                choices._ownerPlaces[item.Id] = name;
                choices.CountPlace(newIds.Contains(item.Id));
                if (item.Start is { } start && item.End is { } end)
                {
                    choices._ownerPlaceSpans.Add((start, end, name));
                }
            }
        }

        return choices;
    }

    // A plain run: the upsert keeps a stored flag and an Owner kind by id, so
    // only the spans and the counts are needed.
    public static StayChoices FromStored(
        IReadOnlyList<Segment> stored,
        HashSet<string> newIds
    )
    {
        ArgumentNullException.ThrowIfNull(stored);
        ArgumentNullException.ThrowIfNull(newIds);

        StayChoices choices = new();
        foreach (
            Segment stay in stored.Where(segment =>
                segment.Kind == SegmentKind.Stay
            )
        )
        {
            bool gone = !newIds.Contains(stay.Id);
            if (!stay.PublicVisible)
            {
                choices._hiddenSpans.Add((stay.Start, stay.End));
                choices.Count(!gone, hidden: true);
            }

            if (
                stay is
                { StayKindSource: ValueSource.Owner, StayKind: { } kind }
            )
            {
                choices._ownerSpans.Add((stay.Start, stay.End, kind));
                choices.Count(!gone, hidden: false);
            }

            if (stay is { PlaceSource: ValueSource.Owner, Place: { } name })
            {
                choices._ownerPlaceSpans.Add((stay.Start, stay.End, name));
                choices.CountPlace(!gone);
            }
        }

        return choices;
    }

    // Stored segments just before an incremental restart: they are not
    // rewritten, but a hidden Stay or an Owner kind there still overlaps the
    // new ones. No counts.
    public void AddContext(IReadOnlyList<Segment> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        foreach (
            Segment stay in context.Where(segment =>
                segment.Kind == SegmentKind.Stay
            )
        )
        {
            if (!stay.PublicVisible)
            {
                _hiddenSpans.Add((stay.Start, stay.End));
            }

            if (
                stay is
                { StayKindSource: ValueSource.Owner, StayKind: { } kind }
            )
            {
                _ownerSpans.Add((stay.Start, stay.End, kind));
            }

            if (stay is { PlaceSource: ValueSource.Owner, Place: { } name })
            {
                _ownerPlaceSpans.Add((stay.Start, stay.End, name));
            }
        }
    }

    public StayChoiceOutcome Apply(
        IReadOnlyList<Segment> segments,
        IReadOnlyDictionary<string, Segment> existingById
    )
    {
        ArgumentNullException.ThrowIfNull(segments);
        ArgumentNullException.ThrowIfNull(existingById);

        List<Segment> result = new(segments.Count);
        List<string> forceHidden = [];
        int hiddenByOverlap = 0,
            kindsByOverlap = 0,
            placesByOverlap = 0;
        foreach (Segment segment in segments)
        {
            if (segment.Kind != SegmentKind.Stay)
            {
                result.Add(segment);
                continue;
            }

            Segment stay = segment;
            existingById.TryGetValue(stay.Id, out Segment? existing);
            if (_hiddenIds.Contains(stay.Id))
            {
                stay = stay with { PublicVisible = false };
            }

            if (_ownerKinds.TryGetValue(stay.Id, out StayKind carried))
            {
                stay = stay with
                {
                    StayKind = carried,
                    StayKindSource = ValueSource.Owner,
                };
            }

            // The Owner's show beats the detector's default only; the hidden
            // flag and the overlap rule below still win.
            if (
                _shownIds.Contains(stay.Id)
                && StayKindDetector.HidesByDefault(
                    stay.StayKind,
                    stay.StayKindSource
                )
            )
            {
                stay = stay with { PublicVisible = true };
            }

            if (_hiddenSpans.Any(span => Overlaps(stay, span.Start, span.End)))
            {
                if (existing?.PublicVisible ?? stay.PublicVisible)
                {
                    hiddenByOverlap++;
                    if (existing is not null)
                    {
                        forceHidden.Add(stay.Id);
                    }
                }

                stay = stay with { PublicVisible = false };
            }

            if (
                stay.StayKindSource != ValueSource.Owner
                && existing?.StayKindSource != ValueSource.Owner
                && BestOverlap(stay) is { } inherited
            )
            {
                kindsByOverlap++;
                stay = stay with
                {
                    StayKind = inherited,
                    StayKindSource = ValueSource.Owner,
                };
            }

            if (_ownerPlaces.TryGetValue(stay.Id, out string? carriedPlace))
            {
                stay = stay with
                {
                    Place = carriedPlace,
                    PlaceSource = ValueSource.Owner,
                };
            }
            else if (
                stay.PlaceSource != ValueSource.Owner
                && existing?.PlaceSource != ValueSource.Owner
                && BestPlaceOverlap(stay) is { } inheritedPlace
            )
            {
                placesByOverlap++;
                stay = stay with
                {
                    Place = inheritedPlace,
                    PlaceSource = ValueSource.Owner,
                };
            }

            result.Add(stay);
        }

        return new StayChoiceOutcome(
            result,
            hiddenByOverlap,
            kindsByOverlap,
            forceHidden
        )
        {
            PlacesByOverlap = placesByOverlap,
        };
    }

    private StayKind? BestOverlap(Segment stay)
    {
        (DateTimeOffset Start, DateTimeOffset End, StayKind Kind)? best = null;
        TimeSpan bestLength = TimeSpan.Zero;
        foreach (
            (
                DateTimeOffset start,
                DateTimeOffset end,
                StayKind kind
            ) in _ownerSpans.OrderBy(span => span.Start)
        )
        {
            if (!Overlaps(stay, start, end))
            {
                continue;
            }

            TimeSpan length =
                (stay.End < end ? stay.End : end)
                - (stay.Start > start ? stay.Start : start);
            if (best is null || length > bestLength)
            {
                best = (start, end, kind);
                bestLength = length;
            }
        }

        return best?.Kind;
    }

    private string? BestPlaceOverlap(Segment stay)
    {
        string? best = null;
        TimeSpan bestLength = TimeSpan.Zero;
        foreach (
            (
                DateTimeOffset start,
                DateTimeOffset end,
                string name
            ) in _ownerPlaceSpans.OrderBy(span => span.Start)
        )
        {
            if (!Overlaps(stay, start, end))
            {
                continue;
            }

            TimeSpan length =
                (stay.End < end ? stay.End : end)
                - (stay.Start > start ? stay.Start : start);
            if (best is null || length > bestLength)
            {
                best = name;
                bestLength = length;
            }
        }

        return best;
    }

    private static bool Overlaps(
        Segment stay,
        DateTimeOffset start,
        DateTimeOffset end
    ) => stay.Start < end && start < stay.End;

    private void AddHiddenSpan(DateTimeOffset? start, DateTimeOffset? end)
    {
        if (start is { } from && end is { } until)
        {
            _hiddenSpans.Add((from, until));
        }
    }

    private void CountPlace(bool kept)
    {
        if (kept)
        {
            PlacesKept++;
        }
        else
        {
            PlacesLost++;
        }
    }

    private void Count(bool kept, bool hidden)
    {
        if (hidden && kept)
        {
            HiddenKept++;
        }
        else if (hidden)
        {
            HiddenLost++;
        }
        else if (kept)
        {
            KindsKept++;
        }
        else
        {
            KindsLost++;
        }
    }
}
