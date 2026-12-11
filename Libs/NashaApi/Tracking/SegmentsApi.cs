/*
 * Module Name
 *
 *      SegmentsApi.cs
 *
 * Abstract
 *
 *      The stored Legs and Stays for a time range, with each Leg's simplified track as GeoJSON (D0, S6). Crew, Editor and
 *      Owner only, checked here on every call: segments are exact positions and never anonymous. Positions are never
 *      logged, only counts.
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
    IPassageVisibilityStore visibility,
    IGpsFixStore gpsFixStore,
    IOptionsMonitor<SegmentOptions> options,
    RoleGuard roleGuard,
    TimeProvider timeProvider,
    ILogger<SegmentsApi> logger)
{
    private const double MetresPerNauticalMile = 1852;

    public async Task<Result<SegmentListResponse>> GetSegmentsAsync(
        NashaPrincipal principal, SegmentsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(query);

        string vesselId = string.IsNullOrWhiteSpace(query.Vessel) ? Vessels.Nasha : query.Vessel;
        if (!Vessels.IsKnown(vesselId))
        {
            return Error.NotFound("There is no such vessel.");
        }

        // Same guards as the tracks (A8, S6): Crew and Lookout and up; Guest is refused, and sim needs Editor.
        Result<IReadOnlySet<Role>> vessel = roleGuard.RequireRole(principal, Vessels.ReadRole(vesselId));
        if (vessel.IsFailure)
        {
            return vessel.Error;
        }

        Result<IReadOnlySet<Role>> access = roleGuard.RequireLocationAccess(principal);
        if (access.IsFailure)
        {
            return access.Error;
        }

        Result<(DateTimeOffset From, DateTimeOffset Until)> parsed = ParseQuery(query, timeProvider.GetUtcNow(), options.CurrentValue);
        if (parsed.IsFailure)
        {
            return parsed.Error;
        }

        (DateTimeOffset from, DateTimeOffset until) = parsed.Value;
        Result<IReadOnlyList<Segment>> listed = await segmentStore.ListAsync(vesselId, new SegmentRange(from, until), cancellationToken);
        if (listed.IsFailure)
        {
            return listed.Error;
        }

        IReadOnlyList<Segment> segments = listed.Value;
        if (segments.Count > options.CurrentValue.ApiMaxSegments)
        {
            return Error.Validation("from", $"That range holds more than {options.CurrentValue.ApiMaxSegments} segments; narrow it.");
        }

        Result<Dictionary<string, SegmentTrackResponse>> tracks = await TracksAsync(vesselId, segments, cancellationToken);
        if (tracks.IsFailure)
        {
            return tracks.Error;
        }

        // S5: only the Owner, who can change it, is told which Legs are hidden from the public; nobody else gets the flag.
        IReadOnlyList<HiddenPassage>? hidden = null;
        if (roleGuard.RequireRole(principal, Role.Owner).IsSuccess)
        {
            Result<IReadOnlyList<HiddenPassage>> hiddenRead = await visibility.ListAsync(vesselId, cancellationToken);
            if (hiddenRead.IsFailure)
            {
                return hiddenRead.Error;
            }

            hidden = hiddenRead.Value;
        }

        logger.LogInformation("Segments read: {Segments} segments, {Tracks} tracks", segments.Count, tracks.Value.Count);
        return new SegmentListResponse([.. segments.Select(segment => ToResponse(segment, tracks.Value.GetValueOrDefault(segment.Id), hidden))]);
    }

    // One read of the GPS fixes spanning the Legs, cleaned as the splitter did, then one simplification tolerance for all the Legs.
    private async Task<Result<Dictionary<string, SegmentTrackResponse>>> TracksAsync(
        string vesselId, IReadOnlyList<Segment> segments, CancellationToken cancellationToken)
    {
        List<Segment> legs = segments.Where(segment => segment.Kind == SegmentKind.Leg).ToList();
        Dictionary<string, SegmentTrackResponse> tracks = new(StringComparer.Ordinal);
        if (legs.Count == 0)
        {
            return tracks;
        }

        Result<IReadOnlyList<GpsFix>> read = await gpsFixStore.ReadAsync(
            new GpsFixRangeQuery(vesselId, legs.Min(leg => leg.Start), legs.Max(leg => leg.End).AddMilliseconds(1)), cancellationToken);
        if (read.IsFailure)
        {
            return read.Error;
        }

        if (read.Value.Count > TrackingApi.MaxGpsFixes)
        {
            return Error.Validation("from", $"That range holds more than {TrackingApi.MaxGpsFixes} positions; narrow it.");
        }

        IReadOnlyList<GpsFix> accepted = PositionLogCleaner.Clean(read.Value, options.CurrentValue).Accepted;
        List<IReadOnlyList<GpsFix>> legGpsFixes = legs
            .Select(leg => (IReadOnlyList<GpsFix>)[.. accepted.Where(gpsFix => gpsFix.Time >= leg.Start && gpsFix.Time <= leg.End)])
            .ToList();
        List<IReadOnlyList<GpsFix>> simplified = TrackingApi.Simplify(legGpsFixes);
        for (int legIdx = 0; legIdx < legs.Count; legIdx++)
        {
            IReadOnlyList<GpsFix> kept = simplified[legIdx];
            if (kept.Count >= 2)
            {
                tracks[legs[legIdx].Id] = new SegmentTrackResponse(
                    "Feature",
                    new TrackGeometryResponse("LineString", [.. kept.Select(gpsFix => new[] { gpsFix.Longitude, gpsFix.Latitude })]),
                    [.. kept.Select(gpsFix => gpsFix.Time.ToUniversalTime())]);
            }
        }

        return tracks;
    }

    private static SegmentResponse ToResponse(Segment segment, SegmentTrackResponse? track, IReadOnlyList<HiddenPassage>? hidden) => new(
        segment.Id,
        segment.Kind.ToString(),
        segment.Start.ToUniversalTime(),
        segment.End.ToUniversalTime(),
        new SegmentPointResponse(segment.StartPosition.Latitude, segment.StartPosition.Longitude),
        new SegmentPointResponse(segment.EndPosition.Latitude, segment.EndPosition.Longitude),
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
        segment.SplitterVersion,
        segment.Centre is null ? null : new SegmentPointResponse(segment.Centre.Latitude, segment.Centre.Longitude),
        segment.RadiusM,
        track,
        hidden is not null && segment.Kind == SegmentKind.Leg ? !HiddenPassages.IsHidden(segment.Start, segment.End, hidden) : null);

    private static Result<(DateTimeOffset From, DateTimeOffset Until)> ParseQuery(SegmentsQuery query, DateTimeOffset now, SegmentOptions settings)
    {
        Dictionary<string, string[]> errors = new(StringComparer.Ordinal);
        DateTimeOffset until = now;
        if (!string.IsNullOrWhiteSpace(query.Until) && !TrackingApi.TryParseTime(query.Until, out until))
        {
            errors["until"] = ["Use a UTC date and time such as 2026-01-31T00:00:00Z."];
            until = now;
        }

        // A failed parse leaves default(DateTimeOffset), which can't be subtracted from, so the default never leans on it.
        DateTimeOffset from = until > GpsFix.Earliest + TimeSpan.FromDays(settings.ApiRangeDays) ? until - TimeSpan.FromDays(settings.ApiRangeDays) : GpsFix.Earliest;
        if (!string.IsNullOrWhiteSpace(query.From) && !TrackingApi.TryParseTime(query.From, out from))
        {
            errors["from"] = ["Use a UTC date and time such as 2026-01-01T00:00:00Z."];
        }

        if (errors.Count == 0 && from >= until)
        {
            errors["from"] = ["From must be before until."];
        }

        if (errors.Count == 0 && until - from > TimeSpan.FromDays(settings.ApiMaxRangeDays))
        {
            errors["from"] = [$"The range can be at most {settings.ApiMaxRangeDays} days."];
        }

        return errors.Count > 0 ? Error.Validation(errors) : (from, until);
    }
}
