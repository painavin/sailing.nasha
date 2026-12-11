/*
 * Module Name
 *
 *      TrackingApi.cs
 *
 * Abstract
 *
 *      The newest GPS fix for the Live card (S6): reads IGpsFixStore. Crew, Lookout, Editor and Owner only, checked here on every call.
 *      Also the shared limits and the time parser the segments API uses. Positions are never logged.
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

public sealed class TrackingApi(IGpsFixStore gpsFixStore, RoleGuard roleGuard, ILogger<TrackingApi> logger)
{
    // Over this many GPS fixes the caller must narrow the range.
    public const int MaxGpsFixes = 100_000;

    // Returned points across all legs; the tolerance grows until the answer fits.
    public const int MaxPoints = 5_000;

    public const double StartToleranceM = 20;

    // How many of the newest days with GPS fixes are tried when the newest ones hold only invalid GPS fixes.
    public const int LatestDaysToTry = 7;

    public async Task<Result<LatestGpsFixResponse>> GetLatestAsync(NashaPrincipal principal, string? vessel, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);

        var vesselId = string.IsNullOrWhiteSpace(vessel) ? Vessels.Nasha : vessel;
        if (!Vessels.IsKnown(vesselId))
        {
            return Error.NotFound("There is no such vessel.");
        }

        // Same guards as the segments: exact position is for Crew and Lookout and up (A8, S6).
        var guard = roleGuard.RequireRole(principal, Vessels.ReadRole(vesselId));
        if (guard.IsFailure)
        {
            return guard.Error;
        }

        var access = roleGuard.RequireLocationAccess(principal);
        if (access.IsFailure)
        {
            return access.Error;
        }

        // The store has no "newest" read: find the newest days from the counts, then read those days.
        var counts = await gpsFixStore.CountAsync(vesselId, null, cancellationToken);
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

            var read = await gpsFixStore.ReadAsync(new GpsFixRangeQuery(vesselId, dayStart, dayStart.AddDays(1)), cancellationToken);
            if (read.IsFailure)
            {
                return read.Error;
            }

            var newest = read.Value.LastOrDefault(gpsFix => gpsFix.Valid);
            if (newest is not null)
            {
                logger.LogInformation("Latest GPS fix read");
                return new LatestGpsFixResponse(newest.Time.ToUniversalTime(), newest.Latitude, newest.Longitude);
            }
        }

        return Error.NotFound("There is no position yet.");
    }

    // A time with no offset counts as UTC (Q3: stored and sent in UTC).
    internal static bool TryParseTime(string text, out DateTimeOffset time) =>
        DateTimeOffset.TryParse(
            text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out time);

    // One tolerance for every leg, doubled until the whole answer fits under MaxPoints.
    internal static List<IReadOnlyList<GpsFix>> Simplify(IReadOnlyList<IReadOnlyList<GpsFix>> legs)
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
}
