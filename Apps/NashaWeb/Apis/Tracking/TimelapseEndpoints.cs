/*
 * Module Name
 *
 *      TimelapseEndpoints.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/timelapse.md section 1
 *
 * Abstract
 *
 *      GET /api/timelapse/years and /api/timelapse/years/{year} in NashaWeb.
 *      Open to everyone: TimelapseApi picks the source from the caller's role.
 *      The answer differs by role on one URL, so it is never cached (the host's
 *      no-store stays).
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

public static class TimelapseEndpoints
{
    public static RouteGroupBuilder MapTimelapseApis(this RouteGroupBuilder api)
    {
        api.MapGet(
                TimelapseRoutes.Years,
                async (
                    HttpContext http,
                    PrincipalReader reader,
                    TimelapseApi timelapse,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    return ToHttp(
                        await timelapse.GetYearsAsync(
                            principal,
                            ClientAddress.From(http.Request),
                            cancellationToken
                        ),
                        principal
                    );
                }
            )
            .WithName("GetTimelapseYears")
            .WithTags("Tracking")
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        api.MapGet(
                TimelapseRoutes.Year,
                async (
                    int year,
                    HttpContext http,
                    PrincipalReader reader,
                    TimelapseApi timelapse,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    return ToHttp(
                        await timelapse.GetYearAsync(
                            principal,
                            year,
                            ClientAddress.From(http.Request),
                            cancellationToken
                        ),
                        principal
                    );
                }
            )
            .WithName("GetTimelapseYear")
            .WithTags("Tracking")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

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
