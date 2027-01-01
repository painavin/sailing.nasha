/*
 * Module Name
 *
 *      TrackingEndpoints.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-privacy.md section 9
 *      docs/architecture/tracking/gps-fix-privacy.md section 5
 *
 * Abstract
 *
 *      The tracking routes in NashaWeb. Thin: read the principal, call
 *      TrackingApi, turn the Result into a typed result.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Collections.Generic;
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
        RouteGroupBuilder tracking = api.MapGroup(string.Empty)
            .WithTags("Tracking")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        tracking
            .MapGet(
                TrackingRoutes.Latest,
                async (
                    [FromQuery] string? vessel,
                    HttpContext http,
                    PrincipalReader reader,
                    TrackingApi trackingApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    Result<LatestGpsFixResponse> result =
                        await trackingApi.GetLatestAsync(
                            principal,
                            vessel,
                            cancellationToken
                        );
                    return ToHttp(result, principal);
                }
            )
            .WithName("GetLatestGpsFix");

        // D0: private (Crew and up, checked in SegmentsApi); never anonymous.
        tracking
            .MapGet(
                SegmentRoutes.Segments,
                async (
                    [FromQuery] string? vessel,
                    [FromQuery] string? from,
                    [FromQuery] string? until,
                    [FromQuery] string? cursor,
                    HttpContext http,
                    PrincipalReader reader,
                    SegmentsApi segmentsApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    SegmentsQuery query = new()
                    {
                        Vessel = vessel,
                        From = from,
                        Until = until,
                        Cursor = cursor,
                    };
                    Result<SegmentListResponse> result =
                        await segmentsApi.GetSegmentsAsync(
                            principal,
                            query,
                            cancellationToken
                        );
                    return ToHttp(result, principal);
                }
            )
            .WithName("GetSegments");

        // D8: Owner only; the role is checked before the body is read, and the
        // read is bounded.
        tracking
            .MapPost(
                ProcessRoutes.Process,
                async (
                    HttpContext http,
                    PrincipalReader reader,
                    ProcessApi processApi,
                    IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions> json,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    Result<IReadOnlySet<Role>> access = processApi.CheckAccess(
                        principal
                    );
                    if (access.IsFailure)
                    {
                        return (Results<
                            Accepted<ProcessQueuedResponse>,
                            ProblemHttpResult
                        >)
                            TypedResults.Problem(
                                ApiProblems.ToProblemDetails(
                                    access.Error,
                                    principal.IsAuthenticated
                                )
                            );
                    }

                    BoundedBody<ProcessPositionsRequest> read =
                        await BoundedJson.ReadAsync<ProcessPositionsRequest>(
                            http.Request,
                            ProcessRoutes.MaxRequestBytes,
                            json.Value.SerializerOptions,
                            cancellationToken
                        );
                    switch (read.Problem)
                    {
                        case BoundedBodyProblem.TooLarge:
                            return TypedResults.Problem(
                                statusCode: StatusCodes.Status413PayloadTooLarge,
                                title: "Payload Too Large",
                                detail: $"The request body can be at most {ProcessRoutes.MaxRequestBytes} bytes."
                            );
                        case BoundedBodyProblem.NotJson:
                            return TypedResults.Problem(
                                ApiProblems.ToProblemDetails(
                                    Error.Validation(
                                        "The request needs a JSON body."
                                    ),
                                    principal.IsAuthenticated
                                )
                            );
                        case BoundedBodyProblem.Invalid:
                            return TypedResults.Problem(
                                ApiProblems.ToProblemDetails(
                                    Error.Validation(
                                        "The request body isn't valid for this call."
                                    ),
                                    principal.IsAuthenticated
                                )
                            );
                        default:
                            Result<ProcessQueuedResponse> queued =
                                await processApi.RequestAsync(
                                    principal,
                                    read.Body,
                                    cancellationToken
                                );
                            return queued.IsSuccess
                                ? TypedResults.Accepted(
                                    (string?)null,
                                    queued.Value
                                )
                                : TypedResults.Problem(
                                    ApiProblems.ToProblemDetails(
                                        queued.Error,
                                        principal.IsAuthenticated
                                    )
                                );
                    }
                }
            )
            .WithName("ProcessPositions")
            .Accepts<ProcessPositionsRequest>("application/json")
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge);

        // Owner only; the role is checked before the body is read, and the read
        // is bounded.
        tracking
            .MapPut(
                PassageVisibilityRoutes.Visibility,
                async (
                    string segmentId,
                    HttpContext http,
                    PrincipalReader reader,
                    PassageVisibilityApi visibilityApi,
                    IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions> json,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    Result<IReadOnlySet<Role>> access =
                        visibilityApi.CheckAccess(principal);
                    if (access.IsFailure)
                    {
                        return (Results<
                            Ok<PassageVisibilityResponse>,
                            ProblemHttpResult
                        >)
                            TypedResults.Problem(
                                ApiProblems.ToProblemDetails(
                                    access.Error,
                                    principal.IsAuthenticated
                                )
                            );
                    }

                    BoundedBody<PassageVisibilityRequest> read =
                        await BoundedJson.ReadAsync<PassageVisibilityRequest>(
                            http.Request,
                            PassageVisibilityRoutes.MaxRequestBytes,
                            json.Value.SerializerOptions,
                            cancellationToken
                        );
                    switch (read.Problem)
                    {
                        case BoundedBodyProblem.TooLarge:
                            return TypedResults.Problem(
                                statusCode: StatusCodes.Status413PayloadTooLarge,
                                title: "Payload Too Large",
                                detail: $"The request body can be at most {PassageVisibilityRoutes.MaxRequestBytes} bytes."
                            );
                        case BoundedBodyProblem.NotJson:
                            return TypedResults.Problem(
                                ApiProblems.ToProblemDetails(
                                    Error.Validation(
                                        "The request needs a JSON body."
                                    ),
                                    principal.IsAuthenticated
                                )
                            );
                        case BoundedBodyProblem.Invalid:
                            return TypedResults.Problem(
                                ApiProblems.ToProblemDetails(
                                    Error.Validation(
                                        "The request body isn't valid for this call."
                                    ),
                                    principal.IsAuthenticated
                                )
                            );
                        default:
                            return ToHttp(
                                await visibilityApi.SetAsync(
                                    principal,
                                    segmentId,
                                    read.Body,
                                    cancellationToken
                                ),
                                principal
                            );
                    }
                }
            )
            .WithName("SetPassageVisibility")
            .Accepts<PassageVisibilityRequest>("application/json")
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge);

        // gps-fix-privacy section 5: Owner only; the role is
        // checked before the body is read, and the read is bounded.
        tracking
            .MapPut(
                StayKindRoutes.Kind,
                async (
                    string segmentId,
                    HttpContext http,
                    PrincipalReader reader,
                    StayKindApi stayKindApi,
                    IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions> json,
                    CancellationToken cancellationToken
                ) =>
                {
                    PerUserResponse.MarkNoStore(http.Response);
                    NashaPrincipal principal = reader.Read(http.Request);
                    Result<IReadOnlySet<Role>> access = stayKindApi.CheckAccess(
                        principal
                    );
                    if (access.IsFailure)
                    {
                        return (Results<
                            Ok<StayKindResponse>,
                            ProblemHttpResult
                        >)
                            TypedResults.Problem(
                                ApiProblems.ToProblemDetails(
                                    access.Error,
                                    principal.IsAuthenticated
                                )
                            );
                    }

                    BoundedBody<StayKindRequest> read =
                        await BoundedJson.ReadAsync<StayKindRequest>(
                            http.Request,
                            StayKindRoutes.MaxRequestBytes,
                            json.Value.SerializerOptions,
                            cancellationToken
                        );
                    switch (read.Problem)
                    {
                        case BoundedBodyProblem.TooLarge:
                            return TypedResults.Problem(
                                statusCode: StatusCodes.Status413PayloadTooLarge,
                                title: "Payload Too Large",
                                detail: $"The request body can be at most {StayKindRoutes.MaxRequestBytes} bytes."
                            );
                        case BoundedBodyProblem.NotJson:
                            return TypedResults.Problem(
                                ApiProblems.ToProblemDetails(
                                    Error.Validation(
                                        "The request needs a JSON body."
                                    ),
                                    principal.IsAuthenticated
                                )
                            );
                        case BoundedBodyProblem.Invalid:
                            return TypedResults.Problem(
                                ApiProblems.ToProblemDetails(
                                    Error.Validation(
                                        "The request body isn't valid for this call."
                                    ),
                                    principal.IsAuthenticated
                                )
                            );
                        default:
                            return ToHttp(
                                await stayKindApi.SetAsync(
                                    principal,
                                    segmentId,
                                    read.Body,
                                    cancellationToken
                                ),
                                principal
                            );
                    }
                }
            )
            .WithName("SetStayKind")
            .Accepts<StayKindRequest>("application/json")
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge);

        // gps-fix-processing section 5.3: Owner only; the role is
        // checked before the body is read, and the read is bounded.
        tracking
            .MapPut(
                OwnerEndRoutes.OwnerEnd,
                async (
                    string segmentId,
                    HttpContext http,
                    PrincipalReader reader,
                    OwnerEndApi ownerEndApi,
                    IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions> json,
                    CancellationToken cancellationToken
                ) =>
                {
                    PerUserResponse.MarkNoStore(http.Response);
                    NashaPrincipal principal = reader.Read(http.Request);
                    Result<IReadOnlySet<Role>> access = ownerEndApi.CheckAccess(
                        principal
                    );
                    if (access.IsFailure)
                    {
                        return (Results<
                            Ok<OwnerEndResponse>,
                            ProblemHttpResult
                        >)
                            TypedResults.Problem(
                                ApiProblems.ToProblemDetails(
                                    access.Error,
                                    principal.IsAuthenticated
                                )
                            );
                    }

                    BoundedBody<OwnerEndRequest> read =
                        await BoundedJson.ReadAsync<OwnerEndRequest>(
                            http.Request,
                            OwnerEndRoutes.MaxRequestBytes,
                            json.Value.SerializerOptions,
                            cancellationToken
                        );
                    switch (read.Problem)
                    {
                        case BoundedBodyProblem.TooLarge:
                            return TypedResults.Problem(
                                statusCode: StatusCodes.Status413PayloadTooLarge,
                                title: "Payload Too Large",
                                detail: $"The request body can be at most {OwnerEndRoutes.MaxRequestBytes} bytes."
                            );
                        case BoundedBodyProblem.NotJson:
                            return TypedResults.Problem(
                                ApiProblems.ToProblemDetails(
                                    Error.Validation(
                                        "The request needs a JSON body."
                                    ),
                                    principal.IsAuthenticated
                                )
                            );
                        case BoundedBodyProblem.Invalid:
                            return TypedResults.Problem(
                                ApiProblems.ToProblemDetails(
                                    Error.Validation(
                                        "The request body isn't valid for this call."
                                    ),
                                    principal.IsAuthenticated
                                )
                            );
                        default:
                            return ToHttp(
                                await ownerEndApi.SetAsync(
                                    principal,
                                    segmentId,
                                    read.Body,
                                    cancellationToken
                                ),
                                principal
                            );
                    }
                }
            )
            .WithName("SetOwnerEnd")
            .Accepts<OwnerEndRequest>("application/json")
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge);

        tracking
            .MapGet(
                ProcessRoutes.Last,
                async (
                    HttpContext http,
                    PrincipalReader reader,
                    ProcessApi processApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    Result<ProcessLastResponse> result =
                        await processApi.LastAsync(
                            principal,
                            cancellationToken
                        );
                    return ToHttp(result, principal);
                }
            )
            .WithName("GetLastProcessRun");

        // Owner only, role before body: the card clears a Reprocess failure after
        // showing it (GET last never writes).
        tracking
            .MapPost(
                ProcessRoutes.Acknowledge,
                async (
                    HttpContext http,
                    PrincipalReader reader,
                    ProcessApi processApi,
                    IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions> json,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    Result<IReadOnlySet<Role>> access = processApi.CheckAccess(
                        principal
                    );
                    if (access.IsFailure)
                    {
                        return (Results<NoContent, ProblemHttpResult>)
                            TypedResults.Problem(
                                ApiProblems.ToProblemDetails(
                                    access.Error,
                                    principal.IsAuthenticated
                                )
                            );
                    }

                    BoundedBody<ProcessAcknowledgeRequest> read =
                        await BoundedJson.ReadAsync<ProcessAcknowledgeRequest>(
                            http.Request,
                            ProcessRoutes.MaxRequestBytes,
                            json.Value.SerializerOptions,
                            cancellationToken
                        );
                    switch (read.Problem)
                    {
                        case BoundedBodyProblem.TooLarge:
                            return TypedResults.Problem(
                                statusCode: StatusCodes.Status413PayloadTooLarge,
                                title: "Payload Too Large",
                                detail: $"The request body can be at most {ProcessRoutes.MaxRequestBytes} bytes."
                            );
                        case BoundedBodyProblem.NotJson:
                            return TypedResults.Problem(
                                ApiProblems.ToProblemDetails(
                                    Error.Validation(
                                        "The request needs a JSON body."
                                    ),
                                    principal.IsAuthenticated
                                )
                            );
                        case BoundedBodyProblem.Invalid:
                            return TypedResults.Problem(
                                ApiProblems.ToProblemDetails(
                                    Error.Validation(
                                        "The request body isn't valid for this call."
                                    ),
                                    principal.IsAuthenticated
                                )
                            );
                        default:
                            Result cleared =
                                await processApi.AcknowledgeFailureAsync(
                                    principal,
                                    read.Body,
                                    cancellationToken
                                );
                            return cleared.IsSuccess
                                ? TypedResults.NoContent()
                                : TypedResults.Problem(
                                    ApiProblems.ToProblemDetails(
                                        cleared.Error,
                                        principal.IsAuthenticated
                                    )
                                );
                    }
                }
            )
            .WithName("AcknowledgeProcessFailure")
            .Accepts<ProcessAcknowledgeRequest>("application/json")
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge);

        return api;
    }

    private static Results<Ok<T>, ProblemHttpResult> ToHttp<T>(
        Result<T> result,
        NashaPrincipal principal
    ) =>
        result.IsSuccess
            ? TypedResults.Ok(result.Value)
            : TypedResults.Problem(
                ApiProblems.ToProblemDetails(
                    result.Error,
                    principal.IsAuthenticated
                )
            );
}
