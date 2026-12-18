/*
 * Module Name
 *
 *      PublicPassagesEndpoints.cs
 *
 * Abstract
 *
 *      GET /api/public/passages in NashaWeb. Anonymous, no parameters, public
 *      cache on success only.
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

public static class PublicPassagesEndpoints
{
    public static RouteGroupBuilder MapPublicPassagesApis(
        this RouteGroupBuilder api
    )
    {
        api.MapGet(
                PublicPassagesRoutes.Passages,
                async (
                    HttpContext http,
                    PublicPassagesApi publicApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    Result<PublicPassagesResponse> result =
                        await publicApi.GetAsync(
                            ClientAddress.From(http.Request),
                            cancellationToken
                        );
                    if (result.IsFailure)
                    {
                        // A refusal is never cached, whatever rule sits in front.
                        PerUserResponse.MarkNoStore(http.Response);
                        return (Results<
                            Ok<PublicPassagesResponse>,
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
                    PublicPassagesApi.MarkPublicCache(
                        http.Response,
                        result.Value.PrivacyRulesOff
                    );
                    return TypedResults.Ok(result.Value);
                }
            )
            .WithName("GetPublicPassages")
            .WithTags("Public")
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        return api;
    }
}
