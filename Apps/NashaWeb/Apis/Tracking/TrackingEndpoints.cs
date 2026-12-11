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
using Microsoft.Extensions.Options;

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

        // D8: Owner only; the role is checked before the body is read, and the read is bounded.
        tracking.MapPost(ProcessRoutes.Process, async (
            HttpContext http,
            PrincipalReader reader,
            ProcessApi processApi,
            IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions> json,
            CancellationToken cancellationToken) =>
        {
            var principal = reader.Read(http.Request);
            var access = processApi.CheckAccess(principal);
            if (access.IsFailure)
            {
                return (Results<Ok<ProcessRunResponse>, ProblemHttpResult>)TypedResults.Problem(ApiProblems.ToProblemDetails(access.Error, principal.IsAuthenticated));
            }

            var read = await BoundedJson.ReadAsync<ProcessPositionsRequest>(http.Request, ProcessRoutes.MaxRequestBytes, json.Value.SerializerOptions, cancellationToken);
            switch (read.Problem)
            {
                case BoundedBodyProblem.TooLarge:
                    return TypedResults.Problem(statusCode: StatusCodes.Status413PayloadTooLarge, title: "Payload Too Large", detail: $"The request body can be at most {ProcessRoutes.MaxRequestBytes} bytes.");
                case BoundedBodyProblem.NotJson:
                    return TypedResults.Problem(ApiProblems.ToProblemDetails(Error.Validation("The request needs a JSON body."), principal.IsAuthenticated));
                case BoundedBodyProblem.Invalid:
                    return TypedResults.Problem(ApiProblems.ToProblemDetails(Error.Validation("The request body isn't valid for this call."), principal.IsAuthenticated));
                default:
                    return ToHttp(await processApi.RunAsync(principal, read.Body, cancellationToken), principal);
            }
        }).WithName("ProcessPositions").Accepts<ProcessPositionsRequest>("application/json").ProducesProblem(StatusCodes.Status409Conflict).ProducesProblem(StatusCodes.Status413PayloadTooLarge);

        tracking.MapGet(ProcessRoutes.Last, async (
            HttpContext http,
            PrincipalReader reader,
            ProcessApi processApi,
            CancellationToken cancellationToken) =>
        {
            var principal = reader.Read(http.Request);
            var result = await processApi.LastAsync(principal, cancellationToken);
            return ToHttp(result, principal);
        }).WithName("GetLastProcessRun");

        return api;
    }

    private static Results<Ok<T>, ProblemHttpResult> ToHttp<T>(Result<T> result, NashaPrincipal principal) =>
        result.IsSuccess
            ? TypedResults.Ok(result.Value)
            : TypedResults.Problem(ApiProblems.ToProblemDetails(result.Error, principal.IsAuthenticated));
}
