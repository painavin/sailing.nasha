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
    IFixStore fixStore,
    IOptionsMonitor<SegmentOptions> options,
    RoleGuard roleGuard,
    TimeProvider timeProvider,
    ILogger<SegmentsApi> logger)
{
    public static readonly TimeSpan DefaultRange = TimeSpan.FromDays(30);

    public static readonly TimeSpan MaxRange = TimeSpan.FromDays(366);

    // Over this many segments the caller must narrow the range.
    public const int MaxSegments = 2_000;

    private const double MetresPerNauticalMile = 1852;

    public async Task<Result<SegmentListResponse>> GetSegmentsAsync(
        NashaPrincipal principal, SegmentsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(query);

        var vesselId = string.IsNullOrWhiteSpace(query.Vessel) ? Vessels.Nasha : query.Vessel;
        if (!Vessels.IsKnown(vesselId))
        {
            return Error.NotFound("There is no such vessel.");
        }

        // Same guards as the tracks (S6): Crew and up; Lookout and Guest are refused, and sim needs Editor.
        var vessel = roleGuard.RequireRole(principal, Vessels.ReadRole(vesselId));
        if (vessel.IsFailure)
        {
            return vessel.Error;
        }

        var access = roleGuard.RequireRole(principal, AreaRules.ReadRole(Area.Logbook));
        if (access.IsFailure)
        {
            return access.Error;
        }

        var parsed = ParseQuery(query, timeProvider.GetUtcNow());
        if (parsed.IsFailure)
        {
            return parsed.Error;
        }

        var (from, until) = parsed.Value;
        var listed = await segmentStore.ListAsync(vesselId, new SegmentRange(from, until), cancellationToken);
        if (listed.IsFailure)
        {
            return listed.Error;
        }

        var segments = listed.Value;
        if (segments.Count > MaxSegments)
        {
            return Error.Validation("from", $"That range holds more than {MaxSegments} segments; narrow it.");
        }

        var tracks = await TracksAsync(vesselId, segments, cancellationToken);
        if (tracks.IsFailure)
        {
            return tracks.Error;
        }

        logger.LogInformation("Segments read: {Segments} segments, {Tracks} tracks", segments.Count, tracks.Value.Count);
        return new SegmentListResponse([.. segments.Select(segment => ToResponse(segment, tracks.Value.GetValueOrDefault(segment.Id)))]);
    }

    // One read of the fixes spanning the Legs, cleaned as the splitter did, then one simplification tolerance for all the Legs.
    private async Task<Result<Dictionary<string, SegmentTrackResponse>>> TracksAsync(
        string vesselId, IReadOnlyList<Segment> segments, CancellationToken cancellationToken)
    {
        var legs = segments.Where(segment => segment.Kind == SegmentKind.Leg).ToList();
        var tracks = new Dictionary<string, SegmentTrackResponse>(StringComparer.Ordinal);
        if (legs.Count == 0)
        {
            return tracks;
        }

        var read = await fixStore.ReadAsync(
            new FixRangeQuery(vesselId, legs.Min(leg => leg.Start), legs.Max(leg => leg.End).AddMilliseconds(1)), cancellationToken);
        if (read.IsFailure)
        {
            return read.Error;
        }

        if (read.Value.Count > TrackingApi.MaxFixes)
        {
            return Error.Validation("from", $"That range holds more than {TrackingApi.MaxFixes} positions; narrow it.");
        }

        var accepted = PositionLogCleaner.Clean(read.Value, options.CurrentValue).Accepted;
        var legFixes = legs
            .Select(leg => (IReadOnlyList<PositionFix>)[.. accepted.Where(fix => fix.Time >= leg.Start && fix.Time <= leg.End)])
            .ToList();
        var simplified = TrackingApi.Simplify(legFixes);
        for (var legIdx = 0; legIdx < legs.Count; legIdx++)
        {
            var kept = simplified[legIdx];
            if (kept.Count >= 2)
            {
                tracks[legs[legIdx].Id] = new SegmentTrackResponse(
                    "Feature",
                    new TrackGeometryResponse("LineString", [.. kept.Select(fix => new[] { fix.Longitude, fix.Latitude })]),
                    [.. kept.Select(fix => fix.Time.ToUniversalTime())]);
            }
        }

        return tracks;
    }

    private static SegmentResponse ToResponse(Segment segment, SegmentTrackResponse? track) => new(
        segment.Id,
        segment.Kind.ToString(),
        segment.Start.ToUniversalTime(),
        segment.End.ToUniversalTime(),
        new SegmentPointResponse(segment.StartPosition.Latitude, segment.StartPosition.Longitude),
        new SegmentPointResponse(segment.EndPosition.Latitude, segment.EndPosition.Longitude),
        segment.Fixes,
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
        track);

    private static Result<(DateTimeOffset From, DateTimeOffset Until)> ParseQuery(SegmentsQuery query, DateTimeOffset now)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        var until = now;
        if (!string.IsNullOrWhiteSpace(query.Until) && !TrackingApi.TryParseTime(query.Until, out until))
        {
            errors["until"] = ["Use a UTC date and time such as 2026-01-31T00:00:00Z."];
            until = now;
        }

        // A failed parse leaves default(DateTimeOffset), which can't be subtracted from, so the default never leans on it.
        var from = until > PositionFix.Earliest + DefaultRange ? until - DefaultRange : PositionFix.Earliest;
        if (!string.IsNullOrWhiteSpace(query.From) && !TrackingApi.TryParseTime(query.From, out from))
        {
            errors["from"] = ["Use a UTC date and time such as 2026-01-01T00:00:00Z."];
        }

        if (errors.Count == 0 && from >= until)
        {
            errors["from"] = ["From must be before until."];
        }

        if (errors.Count == 0 && until - from > MaxRange)
        {
            errors["from"] = [$"The range can be at most {MaxRange.TotalDays:0} days."];
        }

        return errors.Count > 0 ? Error.Validation(errors) : (from, until);
    }
}
