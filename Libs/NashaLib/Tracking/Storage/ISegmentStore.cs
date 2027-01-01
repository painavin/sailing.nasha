/*
 * Module Name
 *
 *      ISegmentStore.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-privacy.md section 9
 *      docs/architecture/tracking/gps-fix-processing.md section 5.3
 *      docs/architecture/common/time-and-dates.md section 1
 *
 * Abstract
 *
 *      The derived Legs and Stays of a vessel (D0), one document each. Upsert
 *      writes by deterministic id and leaves an identical document alone, so a
 *      rerun over the same GPS fixes changes nothing. Upsert never changes the
 *      Owner's public flag, Owner-set Stay kind or Owner-set place of a
 *      stored segment, in either mode; only SetPublicVisibleAsync and
 *      SetStayKindAsync do. Segments are private
 *      data.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;

namespace NashaLib.Tracking;

// Segments overlapping [From, Until): they end at or after From and start
// before Until. Either end may be open.
public sealed record SegmentRange(
    DateTimeOffset? From = null,
    DateTimeOffset? Until = null
);

public sealed record SegmentWriteCounts(
    int Created,
    int Updated,
    int Unchanged
);

// What a reprocess keeps of a stored segment (Leg or Stay): its id, the Owner's
// public flag and, on a Stay, its kind and who set it. A flag that cannot be
// read as a boolean reads as false. Start and End are read tolerantly and are
// null when the stored document has no readable time span. A Stay's kind or
// source that is none of the allowed values is StayKindUnreadable (both null),
// so a reprocess can warn rather than lose an Owner's choice silently.
public sealed record StoredLegVisibility(
    string Id,
    bool PublicVisible,
    DateTimeOffset? Start = null,
    DateTimeOffset? End = null
)
{
    public StayKind? StayKind { get; init; }

    public ValueSource? StayKindSource { get; init; }

    public bool StayKindUnreadable { get; init; }

    // The Stay's place name and who set it; an unreadable pair counts as an
    // Owner's choice we cannot carry.
    public string? Place { get; init; }

    public ValueSource? PlaceSource { get; init; }

    public bool PlaceUnreadable { get; init; }

    // The Owner's end-of-Leg mark on a Leg, when it has one.
    public DateTimeOffset? OwnerEndAt { get; init; }
}

// RefreshDerived (a Reprocess): the incoming derived values (spans, zones,
// country, detected kind and place) replace the stored ones, even in a
// document that cannot be read; the Owner's fields (the public flag, an
// Owner-set Stay kind and an Owner-set place) are always the stored ones.
public sealed record SegmentUpsertOptions
{
    public static readonly SegmentUpsertOptions Default = new();

    public bool RefreshDerived { get; init; }

    // Ids that end hidden in the same write (a segment over a hidden Leg), so
    // a stored visible one is never public for a moment; never makes one
    // visible.
    public IReadOnlySet<string> HideIds { get; init; } = new HashSet<string>();
}

public static class SegmentStoreExtensions
{
    public static Task<Result<SegmentWriteCounts>> UpsertAsync(
        this ISegmentStore store,
        string vesselId,
        IReadOnlyList<Segment> segments,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(store);

        return store.UpsertAsync(
            vesselId,
            segments,
            SegmentUpsertOptions.Default,
            cancellationToken
        );
    }
}

public interface ISegmentStore
{
    // Oldest start first.
    Task<Result<IReadOnlyList<Segment>>> ListAsync(
        string vesselId,
        SegmentRange range,
        CancellationToken cancellationToken
    );

    Task<Result<SegmentWriteCounts>> UpsertAsync(
        string vesselId,
        IReadOnlyList<Segment> segments,
        SegmentUpsertOptions options,
        CancellationToken cancellationToken
    );

    // Id and flag of every stored segment, read without the rest of the
    // document, so one in an old shape is still listed. Never throws for a
    // malformed field: a flag that is not a boolean reads as hidden (fail
    // closed).
    Task<Result<IReadOnlyList<StoredLegVisibility>>> ListVisibilityAsync(
        string vesselId,
        CancellationToken cancellationToken
    );

    // Sets the flag of one stored Leg or Stay; true when it changed, false when
    // it already had that value. NotFound for an unknown id.
    Task<Result<bool>> SetPublicVisibleAsync(
        string vesselId,
        string segmentId,
        bool visible,
        CancellationToken cancellationToken
    );

    // Sets the kind of one stored Stay and its source to Owner; true when the
    // kind or source changed. NotFound for an unknown id or a Leg.
    Task<Result<bool>> SetStayKindAsync(
        string vesselId,
        string segmentId,
        StayKind kind,
        CancellationToken cancellationToken
    );

    // Sets or clears (null) the Owner's end-of-Leg mark of one stored Leg;
    // true when it changed. NotFound for an unknown id or a Stay.
    Task<Result<bool>> SetOwnerEndAsync(
        string vesselId,
        string segmentId,
        DateTimeOffset? endedAt,
        CancellationToken cancellationToken
    );

    // Ids already gone are skipped; returns how many were removed. Works by id,
    // so a document in an old shape that cannot be read goes too.
    Task<Result<int>> DeleteAsync(
        string vesselId,
        IReadOnlyList<string> ids,
        CancellationToken cancellationToken
    );
}

internal static class SegmentChecks
{
    public static Error? CheckVessel(string vesselId) =>
        Vessels.IsKnown(vesselId)
            ? null
            : Error.NotFound("There is no such vessel.");

    // A segment of another vessel, or one the splitter could not have made, is
    // a bug in the caller.
    public static Error? CheckBatch(
        string vesselId,
        IReadOnlyList<Segment> segments
    )
    {
        ArgumentNullException.ThrowIfNull(segments);

        foreach (Segment segment in segments)
        {
            if (segment.VesselId != vesselId)
            {
                return Error.Validation("A segment belongs to another vessel.");
            }

            if (segment.End < segment.Start || segment.GpsFixes < 1)
            {
                return Error.Validation(
                    "A segment needs a start before its end, and a GPS fix."
                );
            }

            if (!KindFieldsFit(segment))
            {
                return Error.Validation(
                    "A Stay needs both a kind and its source (or neither); a Leg has neither."
                );
            }

            if (!PlaceFieldsFit(segment))
            {
                return Error.Validation(
                    "A Stay's place name needs its source and a Leg has neither."
                );
            }
        }

        return null;
    }

    // A Leg has no kind; a Stay has both fields or neither (neither reads as
    // Marina, Default).
    public static bool KindFieldsFit(Segment segment) =>
        segment.Kind == SegmentKind.Leg
            ? segment.StayKind is null && segment.StayKindSource is null
            : (segment.StayKind is null) == (segment.StayKindSource is null)
                && (segment.StayKind is not { } kind || Enum.IsDefined(kind))
                && (
                    segment.StayKindSource is not { } source
                    || Enum.IsDefined(source)
                );

    // A Leg has no place and no country; a Stay has a source only with a name,
    // and a name without a source reads as Detected.
    public static bool PlaceFieldsFit(Segment segment) =>
        segment.Kind == SegmentKind.Leg
            ? segment.Place is null
                && segment.PlaceSource is null
                && segment.Country is null
            : segment.PlaceSource is null
                || (
                    SegmentPlaces.OrNull(segment.Place) is not null
                    && Enum.IsDefined(segment.PlaceSource.Value)
                );

    // gps-fix-privacy section 9: the splitter owns neither
    // the public flag nor an Owner's kind, so a stored segment keeps its own.
    // The zones too are judged once, when the splitter first builds the
    // segment; a stored zone this machine does not know counts as absent. A
    // Leg's end zone follows its end: it is kept only while the stored end
    // equals the new one. A Stay's country is kept once stored (a Leg has
    // none).
    public static Segment KeepOwnerChoices(Segment incoming, Segment stored)
    {
        bool endMoved =
            stored.Kind == SegmentKind.Leg && stored.End != incoming.End;
        Segment kept = incoming with
        {
            PublicVisible = stored.PublicVisible,
            OwnerEndAt = OwnerEndOf(incoming, stored),
            StartTimeZone = SegmentZones.Find(stored.StartTimeZone) is null
                ? incoming.StartTimeZone
                : stored.StartTimeZone,
            EndTimeZone =
                endMoved || SegmentZones.Find(stored.EndTimeZone) is null
                    ? incoming.EndTimeZone
                    : stored.EndTimeZone,
            Country =
                stored.Kind == SegmentKind.Stay
                && SegmentCountries.IsValid(stored.Country)
                    ? stored.Country
                    : SegmentCountries.OrNull(incoming.Country),
        };
        if (stored.Kind != SegmentKind.Stay)
        {
            return kept;
        }

        if (stored.StayKindSource == ValueSource.Owner)
        {
            kept = kept with
            {
                StayKind = stored.StayKind,
                StayKindSource = ValueSource.Owner,
            };
        }
        else if (
            StayKindDetector.HidesByDefault(
                incoming.StayKind,
                incoming.StayKindSource
            )
            && !StayKindDetector.HidesByDefault(
                stored.StayKind,
                stored.StayKindSource
            )
        )
        {
            // A Stay that has just turned Laid up is hidden (fail closed); one
            // that already was keeps the Owner's show or hide.
            kept = kept with { PublicVisible = false };
        }

        // The place follows the kind: an Owner's value is never overwritten,
        // else a stored name stays (an ordinary run keeps it; only a Reprocess
        // derives it again).
        if (stored.PlaceSource == ValueSource.Owner)
        {
            return kept with
            {
                Place = stored.Place,
                PlaceSource = ValueSource.Owner,
            };
        }

        return
            incoming.PlaceSource != ValueSource.Owner
            && SegmentPlaces.OrNull(stored.Place) is { } name
            ? kept with
            {
                Place = name,
                PlaceSource = stored.PlaceSource ?? ValueSource.Detected,
            }
            : kept;
    }

    // A Reprocess's write (RefreshDerived): every derived field is the incoming
    // one; only the Owner's fields are the stored ones. A Stay that has just
    // turned Laid up is hidden, as in KeepOwnerChoices.
    public static Segment RefreshDerived(Segment incoming, Segment stored)
    {
        Segment kept = incoming with
        {
            PublicVisible = stored.PublicVisible,
            OwnerEndAt = OwnerEndOf(incoming, stored),
        };
        if (stored.Kind != SegmentKind.Stay)
        {
            return kept;
        }

        if (stored.StayKindSource == ValueSource.Owner)
        {
            kept = kept with
            {
                StayKind = stored.StayKind,
                StayKindSource = ValueSource.Owner,
            };
        }
        else if (
            StayKindDetector.HidesByDefault(
                incoming.StayKind,
                incoming.StayKindSource
            )
            && !StayKindDetector.HidesByDefault(
                stored.StayKind,
                stored.StayKindSource
            )
        )
        {
            kept = kept with { PublicVisible = false };
        }

        return stored.PlaceSource == ValueSource.Owner
            ? kept with
            {
                Place = stored.Place,
                PlaceSource = ValueSource.Owner,
            }
            : kept;
    }

    // The Owner's mark is the stored one (a Leg only); the splitter's own
    // stamp stands only for a Leg that has none stored yet.
    private static DateTimeOffset? OwnerEndOf(
        Segment incoming,
        Segment stored
    ) =>
        incoming.Kind == SegmentKind.Leg
            ? stored.OwnerEndAt ?? incoming.OwnerEndAt
            : null;

    public static Error NoSuchPassage =>
        Error.NotFound("There is no such passage.");

    public static Error NoSuchStay => Error.NotFound("There is no such stay.");

    public static bool Overlaps(Segment segment, SegmentRange range) =>
        (range.From is not { } from || segment.End >= from)
        && (range.Until is not { } until || segment.Start < until);

    // Stored times are epoch milliseconds.
    // A Stay with no kind reads as Marina, Default.
    public static Segment ToStoredPrecision(Segment segment) =>
        segment with
        {
            Start = Trim(segment.Start),
            End = Trim(segment.End),
            OwnerEndAt =
                segment.Kind == SegmentKind.Leg
                && segment.OwnerEndAt is { } mark
                    ? Trim(mark)
                    : null,
            Country =
                segment.Kind == SegmentKind.Stay
                    ? SegmentCountries.OrNull(segment.Country)
                    : null,
            Place =
                segment.Kind == SegmentKind.Stay
                    ? SegmentPlaces.OrNull(segment.Place)
                    : null,
            PlaceSource =
                segment.Kind == SegmentKind.Stay
                && SegmentPlaces.OrNull(segment.Place) is not null
                    ? segment.PlaceSource ?? ValueSource.Detected
                    : null,
            StayKind =
                segment.Kind == SegmentKind.Stay
                    ? segment.StayKind ?? StayKind.Marina
                    : null,
            StayKindSource =
                segment.Kind == SegmentKind.Stay
                    ? segment.StayKindSource ?? ValueSource.Default
                    : null,
        };

    public static DateTimeOffset StoredTime(DateTimeOffset value) =>
        Trim(value);

    private static DateTimeOffset Trim(DateTimeOffset value) =>
        StoredInstant.FromEpochMilliseconds(
            StoredInstant.ToEpochMilliseconds(value)
        );
}
