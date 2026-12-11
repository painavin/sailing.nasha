/*
 * Module Name
 *
 *      TrackingApi.cs
 *
 * Abstract
 *
 *      Tracks for the map (S6): reads fixes from IFixStore, cuts them into legs, simplifies each and returns GeoJSON.
 *      Crew, Editor and Owner only, checked here on every call. Positions are never logged, only counts.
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
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;

using NashaApi.Helpers;

using NashaLib.Common;
using NashaLib.Tracking;


namespace NashaApi.Apis;

public sealed class TrackingApi(IFixStore fixStore, RoleGuard roleGuard, TimeProvider timeProvider, ILogger<TrackingApi> logger)
{
    public static readonly TimeSpan DefaultRange = TimeSpan.FromDays(30);

    public static readonly TimeSpan MaxRange = TimeSpan.FromDays(366);

    public const double DefaultMaxGapHours = 6;

    public const double MaxMaxGapHours = 24 * 30;

    // Over this many fixes the caller must narrow the range.
    public const int MaxFixes = 100_000;

    // Returned points across all legs; the tolerance grows until the answer fits.
    public const int MaxPoints = 5_000;

    public const double StartToleranceM = 20;

    public const string FeatureCollectionType = "FeatureCollection";

    public async Task<Result<TrackCollectionResponse>> GetTracksAsync(
        NashaPrincipal principal, TracksQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(query);

        var vesselId = string.IsNullOrWhiteSpace(query.Vessel) ? Vessels.Nasha : query.Vessel;
        if (!Vessels.IsKnown(vesselId))
        {
            return Error.NotFound("There is no such vessel.");
        }

        // Exact positions are Crew and up (S6); Lookout (shore contact) and Guest are refused, and sim needs Editor.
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

        var (from, until, maxGap) = parsed.Value;
        var read = await fixStore.ReadAsync(new FixRangeQuery(vesselId, from, until), cancellationToken);
        if (read.IsFailure)
        {
            return read.Error;
        }

        var fixes = read.Value;
        if (fixes.Count > MaxFixes)
        {
            return Error.Validation("from", $"That range holds more than {MaxFixes} positions; narrow it.");
        }

        var response = Build(fixes, maxGap);
        logger.LogInformation(
            "Tracks read: {Fixes} fixes, {Legs} legs, {Points} points",
            fixes.Count,
            response.Features.Count,
            response.Features.Sum(feature => feature.Geometry.Coordinates.Count));
        return response;
    }

    // How many of the newest days with fixes are tried when the newest ones hold only invalid fixes.
    public const int LatestDaysToTry = 7;

    public async Task<Result<LatestFixResponse>> GetLatestAsync(NashaPrincipal principal, string? vessel, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);

        var vesselId = string.IsNullOrWhiteSpace(vessel) ? Vessels.Nasha : vessel;
        if (!Vessels.IsKnown(vesselId))
        {
            return Error.NotFound("There is no such vessel.");
        }

        // Same guards as the tracks: exact position is Crew and up (S6).
        var guard = roleGuard.RequireRole(principal, Vessels.ReadRole(vesselId));
        if (guard.IsFailure)
        {
            return guard.Error;
        }

        var access = roleGuard.RequireRole(principal, AreaRules.ReadRole(Area.Logbook));
        if (access.IsFailure)
        {
            return access.Error;
        }

        // The store has no "newest" read: find the newest days from the counts, then read those days.
        var counts = await fixStore.CountAsync(vesselId, null, cancellationToken);
        if (counts.IsFailure)
        {
            return counts.Error;
        }

        var days = counts.Value.Select(count => count.Day).Distinct(StringComparer.Ordinal).OrderByDescending(day => day, StringComparer.Ordinal).Take(LatestDaysToTry);
        foreach (var day in days)
        {
            if (!DateTimeOffset.TryParse(day, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var dayStart))
            {
                continue;
            }

            var read = await fixStore.ReadAsync(new FixRangeQuery(vesselId, dayStart, dayStart.AddDays(1)), cancellationToken);
            if (read.IsFailure)
            {
                return read.Error;
            }

            var newest = read.Value.LastOrDefault(fix => fix.Valid);
            if (newest is not null)
            {
                logger.LogInformation("Latest fix read");
                return new LatestFixResponse(newest.Time.ToUniversalTime(), newest.Latitude, newest.Longitude);
            }
        }

        return Error.NotFound("There is no position yet.");
    }

    // Exposed for tests: no store, no roles.
    public static TrackCollectionResponse Build(IReadOnlyList<PositionFix> fixes, TimeSpan maxGap)
    {
        // A LineString needs two positions (RFC 7946); a lone ping is not a track.
        var legs = GapLegDetector.Split(fixes, maxGap).Where(leg => leg.Count >= 2).ToList();
        var simplified = Simplify(legs);

        var features = new List<TrackFeatureResponse>(legs.Count);
        for (var legIdx = 0; legIdx < legs.Count; legIdx++)
        {
            var leg = legs[legIdx];
            var kept = simplified[legIdx];
            features.Add(new TrackFeatureResponse(
                "Feature",
                $"leg-{legIdx}",
                new TrackGeometryResponse("LineString", [.. kept.Select(fix => new[] { fix.Longitude, fix.Latitude })]),
                new TrackPropertiesResponse(
                    legIdx,
                    leg[0].Time.ToUniversalTime(),
                    leg[^1].Time.ToUniversalTime(),
                    [.. kept.Select(fix => fix.Time.ToUniversalTime())],
                    Math.Round(TrackSimplifier.LengthMetres(leg)),
                    leg.Count)));
        }

        return new TrackCollectionResponse(FeatureCollectionType, features, BoundingBox(simplified));
    }

    private static Result<(DateTimeOffset From, DateTimeOffset Until, TimeSpan MaxGap)> ParseQuery(TracksQuery query, DateTimeOffset now)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

        var until = now;
        if (!string.IsNullOrWhiteSpace(query.Until) && !TryParseTime(query.Until, out until))
        {
            errors["until"] = ["Use a UTC date and time such as 2026-01-31T00:00:00Z."];
            until = now;
        }

        // A failed parse leaves default(DateTimeOffset), which can't be subtracted from, so the default never leans on it.
        var from = until > PositionFix.Earliest + DefaultRange ? until - DefaultRange : PositionFix.Earliest;
        if (!string.IsNullOrWhiteSpace(query.From) && !TryParseTime(query.From, out from))
        {
            errors["from"] = ["Use a UTC date and time such as 2026-01-01T00:00:00Z."];
        }

        var maxGapHours = DefaultMaxGapHours;
        if (!string.IsNullOrWhiteSpace(query.MaxGapHours)
            && !(double.TryParse(query.MaxGapHours, NumberStyles.Float, CultureInfo.InvariantCulture, out maxGapHours)
                && maxGapHours > 0 && maxGapHours <= MaxMaxGapHours))
        {
            errors["maxGapHours"] = [$"Use a number of hours above 0 and up to {MaxMaxGapHours:0}."];
        }

        if (errors.Count == 0 && from >= until)
        {
            errors["from"] = ["From must be before until."];
        }

        if (errors.Count == 0 && until - from > MaxRange)
        {
            errors["from"] = [$"The range can be at most {MaxRange.TotalDays:0} days."];
        }

        return errors.Count > 0
            ? Error.Validation(errors)
            : (from, until, TimeSpan.FromHours(maxGapHours));
    }

    // A time with no offset counts as UTC (Q3: stored and sent in UTC).
    internal static bool TryParseTime(string text, out DateTimeOffset time) =>
        DateTimeOffset.TryParse(
            text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out time);

    // One tolerance for every leg, doubled until the whole answer fits under MaxPoints.
    internal static List<IReadOnlyList<PositionFix>> Simplify(IReadOnlyList<IReadOnlyList<PositionFix>> legs)
    {
        for (var toleranceM = StartToleranceM; ; toleranceM *= 2)
        {
            var simplified = legs.Select(leg => TrackSimplifier.Simplify(leg, toleranceM)).ToList();
            if (simplified.Sum(leg => leg.Count) <= MaxPoints || toleranceM > 1_000_000)
            {
                return simplified;
            }
        }
    }

    // Plain west and east: a track across the antimeridian is not handled yet.
    private static double[]? BoundingBox(IReadOnlyList<IReadOnlyList<PositionFix>> legs)
    {
        var all = legs.SelectMany(leg => leg).ToList();
        return all.Count == 0
            ? null
            : [all.Min(fix => fix.Longitude), all.Min(fix => fix.Latitude), all.Max(fix => fix.Longitude), all.Max(fix => fix.Latitude)];
    }
}
