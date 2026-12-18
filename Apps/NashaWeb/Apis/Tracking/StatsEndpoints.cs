/*
 * Module Name
 *
 *      StatsEndpoints.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-serving.md section 6
 *
 * Abstract
 *
 *      GET /api/stats/lifetime for NashaWeb: anonymous, public cache header on
 *      success.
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
using Microsoft.AspNetCore.Routing;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;

namespace NashaWeb.Apis;

public static class StatsEndpoints
{
    public static RouteGroupBuilder MapStatsApis(this RouteGroupBuilder api)
    {
        api.MapGet(
                StatsRoutes.Lifetime,
                async (
                    HttpContext http,
                    StatsApi statsApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    Result<LifetimeStatsResponse> result =
                        await statsApi.GetLifetimeAsync(
                            ClientAddress.From(http.Request),
                            cancellationToken
                        );
                    if (result.IsFailure)
                    {
                        return (Results<
                            Ok<LifetimeStatsResponse>,
                            ProblemHttpResult
                        >)
                            TypedResults.Problem(
                                ApiProblems.ToProblemDetails(
                                    result.Error,
                                    false
                                )
                            );
                    }

                    // Overrides the host's /api no-store: the one public, cacheable
                    // answer.
                    StatsApi.MarkPublicCache(http.Response);
                    return TypedResults.Ok(result.Value);
                }
            )
            .WithName("GetLifetimeStats")
            .WithTags("Stats")
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        return api;
    }
}
