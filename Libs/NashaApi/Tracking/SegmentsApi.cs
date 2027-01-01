/*
 * Module Name
 *
 *      SegmentsApi.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-serving.md section 2
 *      docs/architecture/tracking/gps-fix-privacy.md section 9
 *      docs/architecture/tracking/timelapse.md section 1
 *      docs/architecture/people/people.md section 5
 *
 * Abstract
 *
 *      The stored Legs and Stays for a time range, or the whole log newest
 *      first a page at a time, with each Leg's simplified track as GeoJSON (D0,
 *      gps-fix-serving section 2). Crew, Editor and Owner only, checked here on
 *      every call: segments are exact positions and never anonymous. Positions
 *      are never logged, only counts.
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
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Tracking;

namespace NashaApi.Apis;

public sealed class SegmentsApi(
    ISegmentStore segmentStore,
    IGpsFixStore gpsFixStore,
    IOptionsMonitor<SegmentOptions> options,
    RoleGuard roleGuard,
    TimeProvider timeProvider,
    ILogger<SegmentsApi> logger
)
{
    // The total the page may load is the ApiMaxSegments setting; this is one
    // answer.
    public const int PageSize = 40;

    private const double MetresPerNauticalMile = 1852;

    public async Task<Result<SegmentListResponse>> GetSegmentsAsync(
        NashaPrincipal principal,
        SegmentsQuery query,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(query);

        string vesselId = string.IsNullOrWhiteSpace(query.Vessel)
            ? Vessels.Nasha
            : query.Vessel;
        Result<IReadOnlySet<Role>> access = Authorise(principal, vesselId);
        if (access.IsFailure)
        {
            return access.Error;
        }

        bool wholeLog =
            string.IsNullOrWhiteSpace(query.From)
            && string.IsNullOrWhiteSpace(query.Until);
        if (!wholeLog && !string.IsNullOrWhiteSpace(query.Cursor))
        {
            return Error.Validation(
                SegmentCursor.Parameter,
                "A cursor goes with no range."
            );
        }

        return wholeLog
            ? await GetPageAsync(
                principal,
                vesselId,
                query.Cursor,
                cancellationToken
            )
            : await GetRangeAsync(
                principal,
                vesselId,
                query,
                cancellationToken
            );
    }

    // A range answers whole (the timelapse and the Owner's tools ask for one);
    // the whole log comes a page at a time.
    private async Task<Result<SegmentListResponse>> GetRangeAsync(
        NashaPrincipal principal,
        string vesselId,
        SegmentsQuery query,
        CancellationToken cancellationToken
    )
    {
        Result<(DateTimeOffset From, DateTimeOffset Until)> parsed = ParseQuery(
            query,
            timeProvider.GetUtcNow(),
            options.CurrentValue
        );
        if (parsed.IsFailure)
        {
            return parsed.Error;
        }

        (DateTimeOffset from, DateTimeOffset until) = parsed.Value;
        Result<IReadOnlyList<Segment>> listed = await segmentStore.ListAsync(
            vesselId,
            new SegmentRange(from, until),
            cancellationToken
        );
        if (listed.IsFailure)
        {
            return listed.Error;
        }

        IReadOnlyList<Segment> segments = listed.Value;
        if (segments.Count > options.CurrentValue.ApiMaxSegments)
        {
            return Error.Validation(
                "from",
                $"That range holds more than {options.CurrentValue.ApiMaxSegments} segments; narrow it."
            );
        }

        return await ToListResponseAsync(
            principal,
            vesselId,
            segments,
            null,
            cancellationToken
        );
    }

    // Newest first by (start, id), cut after the cursor's position: a position,
    // not an offset, so a reprocess or a new Stay can't shift or repeat a row. A
    // page never runs past ApiMaxSegments in all; PageSize is far below its
    // smallest value.
    private async Task<Result<SegmentListResponse>> GetPageAsync(
        NashaPrincipal principal,
        string vesselId,
        string? cursor,
        CancellationToken cancellationToken
    )
    {
        SegmentPosition? position = null;
        if (!string.IsNullOrWhiteSpace(cursor))
        {
            Result<SegmentPosition> decoded = SegmentCursor.Decode(
                cursor,
                vesselId
            );
            if (decoded.IsFailure)
            {
                return decoded.Error;
            }

            position = decoded.Value;
        }

        Result<IReadOnlyList<Segment>> listed = await segmentStore.ListAsync(
            vesselId,
            new SegmentRange(GpsFix.Earliest, timeProvider.GetUtcNow()),
            cancellationToken
        );
        if (listed.IsFailure)
        {
            return listed.Error;
        }

        List<Segment> newestFirst =
        [
            .. listed
                .Value.OrderByDescending(segment => segment.Start)
                .ThenByDescending(
                    segment => segment.Id,
                    StringComparer.Ordinal
                ),
        ];
        if (position is not null)
        {
            newestFirst =
            [
                .. newestFirst.Where(segment => Before(segment, position)),
            ];
        }

        int loaded = position?.Loaded ?? 0;
        int take = Math.Clamp(
            options.CurrentValue.ApiMaxSegments - loaded,
            0,
            PageSize
        );
        List<Segment> page = [.. newestFirst.Take(take)];
        List<Segment> older = [.. newestFirst.Skip(take)];
        bool capped =
            older.Count > 0
            && loaded + take >= options.CurrentValue.ApiMaxSegments;
        string? next =
            older.Count > 0 && !capped && page.Count > 0
                ? SegmentCursor.Encode(
                    vesselId,
                    new SegmentPosition(
                        page[^1].Start,
                        page[^1].Id,
                        loaded + page.Count
                    )
                )
                : null;

        Segment? olderStay =
            older.Count > 0 && older[0].Kind == SegmentKind.Stay
                ? older[0]
                : null;
        Result<SegmentListResponse> response = await ToListResponseAsync(
            principal,
            vesselId,
            page,
            olderStay,
            cancellationToken
        );
        return response.IsFailure
            ? response
            : response.Value with
            {
                NextCursor = next,
                Capped = capped,
                LegsOlder = older.Count(segment =>
                    segment.Kind == SegmentKind.Leg
                ),
            };
    }

    private static bool Before(Segment segment, SegmentPosition position) =>
        segment.Start < position.Start
        || (
            segment.Start == position.Start
            && string.CompareOrdinal(segment.Id, position.Id) < 0
        );

    private async Task<Result<SegmentListResponse>> ToListResponseAsync(
        NashaPrincipal principal,
        string vesselId,
        IReadOnlyList<Segment> segments,
        Segment? olderStay,
        CancellationToken cancellationToken
    )
    {
        Result<Dictionary<string, SegmentTrackResponse>> tracks =
            await TracksAsync(vesselId, segments, cancellationToken);
        if (tracks.IsFailure)
        {
            return tracks.Error;
        }

        // Only the Owner, who can change it, is told which Legs and Stays are
        // hidden from the public; nobody else gets the flag.
        bool owner = roleGuard.RequireRole(principal, Role.Owner).IsSuccess;

        logger.LogInformation(
            "Segments read: {Segments} segments, {Tracks} tracks",
            segments.Count,
            tracks.Value.Count
        );
        return new SegmentListResponse(
            [
                .. segments.Select(segment =>
                    ToResponse(
                        segment,
                        tracks.Value.GetValueOrDefault(segment.Id),
                        owner
                    )
                ),
            ],
            OlderStay: olderStay is null
                ? null
                : ToResponse(olderStay, null, owner)
        );
    }

    // The Legs only (no tracks) of the whole log, under the same guards; the
    // timelapse reads its years from them.
    public async Task<Result<IReadOnlyList<Segment>>> ListLegsAsync(
        NashaPrincipal principal,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(principal);

        Result<IReadOnlySet<Role>> access = Authorise(principal, Vessels.Nasha);
        if (access.IsFailure)
        {
            return access.Error;
        }

        Result<IReadOnlyList<Segment>> listed = await segmentStore.ListAsync(
            Vessels.Nasha,
            new SegmentRange(GpsFix.Earliest, timeProvider.GetUtcNow()),
            cancellationToken
        );
        return listed.IsFailure
            ? listed.Error
            : Result.Success<IReadOnlyList<Segment>>([
                .. listed.Value.Where(segment =>
                    segment.Kind == SegmentKind.Leg
                ),
            ]);
    }

    // Same guards as the tracks: Crew and up; Guest is refused, and
    // sim needs Editor.
    private Result<IReadOnlySet<Role>> Authorise(
        NashaPrincipal principal,
        string vesselId
    )
    {
        if (!Vessels.IsKnown(vesselId))
        {
            return Error.NotFound("There is no such vessel.");
        }

        Result<IReadOnlySet<Role>> vessel = roleGuard.RequireRole(
            principal,
            Vessels.ReadRole(vesselId)
        );
        return vessel.IsFailure
            ? vessel
            : roleGuard.RequireLocationAccess(principal);
    }

    // One read of the GPS fixes spanning the Legs, cleaned as the splitter did,
    // then one simplification tolerance for all the Legs.
    private async Task<
        Result<Dictionary<string, SegmentTrackResponse>>
    > TracksAsync(
        string vesselId,
        IReadOnlyList<Segment> segments,
        CancellationToken cancellationToken
    )
    {
        List<Segment> legs = segments
            .Where(segment => segment.Kind == SegmentKind.Leg)
            .ToList();
        Dictionary<string, SegmentTrackResponse> tracks = new(
            StringComparer.Ordinal
        );
        if (legs.Count == 0)
        {
            return tracks;
        }

        Result<IReadOnlyList<GpsFix>> read = await gpsFixStore.ReadAsync(
            new GpsFixRangeQuery(
                vesselId,
                legs.Min(leg => leg.Start),
                legs.Max(leg => leg.End).AddMilliseconds(1)
            ),
            cancellationToken
        );
        if (read.IsFailure)
        {
            return read.Error;
        }

        if (read.Value.Count > TrackingApi.MaxGpsFixes)
        {
            return Error.Validation(
                "from",
                $"That range holds more than {TrackingApi.MaxGpsFixes} positions; narrow it."
            );
        }

        IReadOnlyList<GpsFix> accepted = PositionLogCleaner
            .Clean(read.Value, options.CurrentValue)
            .Accepted;
        List<IReadOnlyList<GpsFix>> legGpsFixes = legs.Select(leg =>
                (IReadOnlyList<GpsFix>)
                    [
                        .. accepted.Where(gpsFix =>
                            gpsFix.Time >= leg.Start && gpsFix.Time <= leg.End
                        ),
                    ]
            )
            .ToList();
        List<IReadOnlyList<GpsFix>> simplified = TrackingApi.Simplify(
            legGpsFixes
        );
        for (int legIdx = 0; legIdx < legs.Count; legIdx++)
        {
            IReadOnlyList<GpsFix> kept = simplified[legIdx];
            if (kept.Count >= 2)
            {
                tracks[legs[legIdx].Id] = new SegmentTrackResponse(
                    "Feature",
                    new TrackGeometryResponse(
                        "LineString",
                        [
                            .. kept.Select(gpsFix =>
                                new[] { gpsFix.Longitude, gpsFix.Latitude }
                            ),
                        ]
                    ),
                    [.. kept.Select(gpsFix => gpsFix.Time.ToUniversalTime())]
                );
            }
        }

        return tracks;
    }

    private static SegmentResponse ToResponse(
        Segment segment,
        SegmentTrackResponse? track,
        bool owner
    ) =>
        new(
            segment.Id,
            segment.Kind.ToString(),
            segment.Start.ToUniversalTime(),
            segment.End.ToUniversalTime(),
            new SegmentPointResponse(
                segment.StartPosition.Latitude,
                segment.StartPosition.Longitude
            ),
            new SegmentPointResponse(
                segment.EndPosition.Latitude,
                segment.EndPosition.Longitude
            ),
            segment.GpsFixes,
            segment.DistanceM / MetresPerNauticalMile,
            segment.StraightLineM / MetresPerNauticalMile,
            segment.MovingSeconds,
            segment.StoppedSeconds,
            segment.AvgSogMps / PositionLogCleaner.MetresPerSecondPerKnot,
            segment.MaxSogMps / PositionLogCleaner.MetresPerSecondPerKnot,
            segment.AvgCourseDegTrue,
            segment.GapCount,
            segment.GapSeconds,
            segment.Open,
            segment.Centre is null
                ? null
                : new SegmentPointResponse(
                    segment.Centre.Latitude,
                    segment.Centre.Longitude
                ),
            segment.RadiusM,
            track,
            owner ? segment.PublicVisible : null,
            segment.Kind == SegmentKind.Stay
                ? (segment.StayKind ?? StayKind.Marina).ToString()
                : null,
            segment.Kind == SegmentKind.Stay
                ? (segment.StayKindSource ?? ValueSource.Default).ToString()
                : null,
            segment.Kind == SegmentKind.Stay ? segment.Place : null,
            segment.Kind == SegmentKind.Stay && segment.Place is not null
                ? (segment.PlaceSource ?? ValueSource.Detected).ToString()
                : null,
            owner && segment.Kind == SegmentKind.Leg
                ? segment.OwnerEndAt is not null
                : null
        );

    private static Result<(
        DateTimeOffset From,
        DateTimeOffset Until
    )> ParseQuery(
        SegmentsQuery query,
        DateTimeOffset now,
        SegmentOptions settings
    )
    {
        Dictionary<string, string[]> errors = new(StringComparer.Ordinal);
        DateTimeOffset until = now;
        if (
            !string.IsNullOrWhiteSpace(query.Until)
            && !TrackingApi.TryParseTime(query.Until, out until)
        )
        {
            errors["until"] =
            [
                "Use a UTC date and time such as 2026-01-31T00:00:00Z.",
            ];
            until = now;
        }

        // No From means the whole log, which is not held to the widest range;
        // the segment and GPS fix limits still apply.
        bool fromAsked = !string.IsNullOrWhiteSpace(query.From);
        DateTimeOffset from = GpsFix.Earliest;
        if (fromAsked && !TrackingApi.TryParseTime(query.From!, out from))
        {
            errors["from"] =
            [
                "Use a UTC date and time such as 2026-01-01T00:00:00Z.",
            ];
        }

        if (errors.Count == 0 && from >= until)
        {
            errors["from"] = ["From must be before until."];
        }

        if (
            errors.Count == 0
            && fromAsked
            && until - from > TimeSpan.FromDays(settings.ApiMaxRangeDays)
        )
        {
            errors["from"] =
            [
                $"The range can be at most {settings.ApiMaxRangeDays} days.",
            ];
        }

        return errors.Count > 0 ? Error.Validation(errors) : (from, until);
    }
}
