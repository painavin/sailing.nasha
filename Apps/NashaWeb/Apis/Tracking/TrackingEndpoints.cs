/*
 * Module Name
 *
 *      TrackingEndpoints.cs
 *
 * Abstract
 *
 *      The tracking routes in NashaWeb. Thin: read the principal, call TrackingApi, turn the Result into a typed result.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Threading;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

using NashaApi.Apis;
using NashaApi.Helpers;

using NashaLib.Common;


namespace NashaWeb.Apis;

public static class TrackingEndpoints
{
    public static RouteGroupBuilder MapTrackingApis(this RouteGroupBuilder api)
    {
        var tracking = api.MapGroup(string.Empty)
            .WithTags("Tracking")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        tracking.MapGet(TrackingRoutes.Tracks, async (
            [FromQuery] string? vessel,
            [FromQuery] string? from,
            [FromQuery] string? until,
            [FromQuery] string? maxGapHours,
            HttpContext http,
            PrincipalReader reader,
            TrackingApi trackingApi,
            CancellationToken cancellationToken) =>
        {
            var principal = reader.Read(http.Request);
            var query = new TracksQuery { Vessel = vessel, From = from, Until = until, MaxGapHours = maxGapHours };
            var result = await trackingApi.GetTracksAsync(principal, query, cancellationToken);
            return ToHttp(result, principal);
        }).WithName("GetTracks");

        tracking.MapGet(TrackingRoutes.Latest, async (
            [FromQuery] string? vessel,
            HttpContext http,
            PrincipalReader reader,
            TrackingApi trackingApi,
            CancellationToken cancellationToken) =>
        {
            var principal = reader.Read(http.Request);
            var result = await trackingApi.GetLatestAsync(principal, vessel, cancellationToken);
            return ToHttp(result, principal);
        }).WithName("GetLatestFix");

        // D0: private (Crew and up, checked in SegmentsApi); never anonymous.
        tracking.MapGet(SegmentRoutes.Segments, async (
            [FromQuery] string? vessel,
            [FromQuery] string? from,
            [FromQuery] string? until,
            HttpContext http,
            PrincipalReader reader,
            SegmentsApi segmentsApi,
            CancellationToken cancellationToken) =>
        {
            var principal = reader.Read(http.Request);
            var query = new SegmentsQuery { Vessel = vessel, From = from, Until = until };
            var result = await segmentsApi.GetSegmentsAsync(principal, query, cancellationToken);
            return ToHttp(result, principal);
        }).WithName("GetSegments");

        return api;
    }

    private static Results<Ok<T>, ProblemHttpResult> ToHttp<T>(Result<T> result, NashaPrincipal principal) =>
        result.IsSuccess
            ? TypedResults.Ok(result.Value)
            : TypedResults.Problem(ApiProblems.ToProblemDetails(result.Error, principal.IsAuthenticated));
}
