/*
 * Module Name
 *
 *      OwnerLegEnd.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-processing.md section 5.3
 *
 * Abstract
 *
 *      The Owner's end-of-Leg mark: ends the newest open Leg where it is, or
 *      takes the mark back. The caller holds the run lock and has checked the
 *      role. Setting only stores the mark (a run makes the Stay); clearing
 *      removes the Stay and reopens the Leg at once.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;

namespace NashaLib.Tracking;

public sealed class OwnerLegEnd(ISegmentStore store)
{
    public const string NotFoundMessage = "There is no such passage.";

    public const string NotNewestMessage =
        "Only the newest Leg can be ended here or reopened.";

    public const string NotOpenMessage =
        "This Leg is already closed, so it cannot be ended here.";

    // True when something changed; a repeat is false and no error.
    public async Task<Result<bool>> SetAsync(
        string vesselId,
        string segmentId,
        bool ended,
        CancellationToken cancellationToken
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(segmentId);

        if (
            Segment.KindOfId(segmentId) != SegmentKind.Leg
            || Segment.StartOfId(segmentId) is not { } start
        )
        {
            return Error.NotFound(NotFoundMessage);
        }

        Result<IReadOnlyList<Segment>> listed = await store.ListAsync(
            vesselId,
            new SegmentRange(From: start),
            cancellationToken
        );
        if (listed.IsFailure)
        {
            return listed.Error;
        }

        Segment? leg = listed.Value.FirstOrDefault(segment =>
            segment.Id == segmentId && segment.Kind == SegmentKind.Leg
        );
        if (leg is null)
        {
            return Error.NotFound(NotFoundMessage);
        }

        List<Segment> later =
        [
            .. listed
                .Value.Where(segment => segment.Start > leg.Start)
                .OrderBy(segment => segment.Start),
        ];
        return ended
            ? await EndAsync(vesselId, leg, later, cancellationToken)
            : await ReopenAsync(vesselId, leg, later, cancellationToken);
    }

    // The Leg is newest when nothing follows it, or when only the Stay its
    // mark made does.
    private static Segment? MarkedStay(Segment leg, List<Segment> later) =>
        leg.OwnerEndAt is { } mark
        && later is [{ Kind: SegmentKind.Stay, Open: true } stay]
        && stay.Start == mark
            ? stay
            : null;

    private async Task<Result<bool>> EndAsync(
        string vesselId,
        Segment leg,
        List<Segment> later,
        CancellationToken cancellationToken
    )
    {
        if (leg.OwnerEndAt is not null)
        {
            return later.Count == 0 || MarkedStay(leg, later) is not null
                ? false
                : Error.Validation("segmentId", NotNewestMessage);
        }

        if (later.Count > 0)
        {
            return Error.Validation("segmentId", NotNewestMessage);
        }

        return leg.Open
            ? await store.SetOwnerEndAsync(
                vesselId,
                leg.Id,
                leg.End,
                cancellationToken
            )
            : Error.Validation("segmentId", NotOpenMessage);
    }

    private async Task<Result<bool>> ReopenAsync(
        string vesselId,
        Segment leg,
        List<Segment> later,
        CancellationToken cancellationToken
    )
    {
        if (leg.OwnerEndAt is null)
        {
            return false;
        }

        Segment? stay = MarkedStay(leg, later);
        if (stay is null && later.Count > 0)
        {
            return Error.Validation("segmentId", NotNewestMessage);
        }

        // Mark first: a stop after any step leaves a state a run repairs.
        Result<bool> cleared = await store.SetOwnerEndAsync(
            vesselId,
            leg.Id,
            null,
            cancellationToken
        );
        if (cleared.IsFailure || stay is null)
        {
            return cleared;
        }

        Result<int> removed = await store.DeleteAsync(
            vesselId,
            [stay.Id],
            cancellationToken
        );
        if (removed.IsFailure)
        {
            return removed.Error;
        }

        Result<SegmentWriteCounts> reopened = await store.UpsertAsync(
            vesselId,
            [leg with { OwnerEndAt = null, Open = true, Checkpoint = null }],
            cancellationToken
        );
        return reopened.IsFailure ? reopened.Error : true;
    }
}
