/*
 * Module Name
 *
 *      VisitsEndpoints.cs
 *
 * Reference
 *
 *      docs/architecture/common/visit-telemetry.md section 3
 *      docs/architecture/common/visit-telemetry.md section 5
 *
 * Abstract
 *
 *      Maps the visit beacon and the Owner's visit numbers for NashaWeb.
 *      Local has no Application Insights: the beacon is logged by path only
 *      and the numbers answer "not available" with the lifetime totals.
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

public static class VisitsEndpoints
{
    public static RouteGroupBuilder MapVisitsApis(this RouteGroupBuilder api)
    {
        // The body is read and bounded inside VisitsApi, so no size
        // attribute is needed.
        api.MapPost(
                VisitsRoutes.Beacon,
                async (
                    HttpContext http,
                    PrincipalReader reader,
                    VisitsApi visitsApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    Result recorded = await visitsApi.RecordAsync(
                        http.Request,
                        cancellationToken
                    );
                    if (recorded.IsSuccess)
                    {
                        return (Results<NoContent, ProblemHttpResult>)
                            TypedResults.NoContent();
                    }

                    NashaPrincipal principal = reader.Read(http.Request);
                    return TypedResults.Problem(
                        ApiProblems.ToProblemDetails(
                            recorded.Error,
                            principal.IsAuthenticated
                        )
                    );
                }
            )
            .WithName("PostVisit")
            .RejectCrossSite()
            .WithTags("Visits")
            .Accepts<VisitBeacon>("application/json")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        api.MapGet(
                VisitsRoutes.Stats,
                async (
                    HttpContext http,
                    PrincipalReader reader,
                    VisitStatsApi visitStatsApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    Result<VisitStatsResponse> result =
                        await visitStatsApi.GetAsync(
                            principal,
                            cancellationToken
                        );
                    return result.IsSuccess
                        ? (Results<Ok<VisitStatsResponse>, ProblemHttpResult>)
                            TypedResults.Ok(result.Value)
                        : TypedResults.Problem(
                            ApiProblems.ToProblemDetails(
                                result.Error,
                                principal.IsAuthenticated
                            )
                        );
                }
            )
            .WithName("GetVisitStats")
            .WithTags("Visits")
            .ProducesProblem(StatusCodes.Status404NotFound);

        api.MapGet(
                VisitsRoutes.Latest,
                async (
                    [FromQuery(Name = VisitsRoutes.BeforeParameter)]
                        string? before,
                    HttpContext http,
                    PrincipalReader reader,
                    VisitStatsApi visitStatsApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    Result<VisitLatestPage> result =
                        await visitStatsApi.GetLatestAsync(
                            principal,
                            before,
                            cancellationToken
                        );
                    return result.IsSuccess
                        ? (Results<Ok<VisitLatestPage>, ProblemHttpResult>)
                            TypedResults.Ok(result.Value)
                        : TypedResults.Problem(
                            ApiProblems.ToProblemDetails(
                                result.Error,
                                principal.IsAuthenticated
                            )
                        );
                }
            )
            .WithName("GetVisitLatest")
            .WithTags("Visits")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);

        return api;
    }
}
