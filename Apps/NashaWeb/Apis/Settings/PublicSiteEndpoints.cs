/*
 * Module Name
 *
 *      PublicSiteEndpoints.cs
 *
 * Abstract
 *
 *      GET /api/public/site in NashaWeb. Anonymous, no parameters, public cache
 *      on success only.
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

public static class PublicSiteEndpoints
{
    public static RouteGroupBuilder MapPublicSiteApis(
        this RouteGroupBuilder api
    )
    {
        api.MapGet(
                PublicSiteRoutes.Site,
                async (
                    HttpContext http,
                    PublicSiteApi siteApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    Result<PublicSiteResponse> result = await siteApi.GetAsync(
                        ClientAddress.From(http.Request),
                        cancellationToken
                    );
                    if (result.IsFailure)
                    {
                        PerUserResponse.MarkNoStore(http.Response);
                        return (Results<
                            Ok<PublicSiteResponse>,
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
                    PublicSiteApi.MarkPublicCache(http.Response);
                    return TypedResults.Ok(result.Value);
                }
            )
            .WithName("GetPublicSite")
            .WithTags("Public")
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        return api;
    }
}
