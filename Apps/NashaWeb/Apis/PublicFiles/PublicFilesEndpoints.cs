/*
 * Module Name
 *
 *      PublicFilesEndpoints.cs
 *
 * Reference
 *
 *      docs/architecture/site/public-files-api.md section 8
 *
 * Abstract
 *
 *      GET /api/public-files/token (anonymous): the same operation NashaFn
 *      serves, for the map and the public pages.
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

public static class PublicFilesEndpoints
{
    public static RouteGroupBuilder MapPublicFilesApi(
        this RouteGroupBuilder api
    )
    {
        api.MapGet(
                PublicFilesRoutes.Token,
                async (
                    string? container,
                    string? folder,
                    HttpContext http,
                    PublicFilesApi publicFilesApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    PerUserResponse.MarkNoStore(http.Response);
                    Result<PublicFilesTokenResponse> result =
                        await publicFilesApi.GetTokenAsync(
                            new PublicFilesRequest(
                                container,
                                folder,
                                ClientAddress.From(http.Request)
                            ),
                            cancellationToken
                        );
                    return result.IsSuccess
                        ? (Results<
                            Ok<PublicFilesTokenResponse>,
                            ProblemHttpResult
                        >)
                            TypedResults.Ok(result.Value)
                        : TypedResults.Problem(
                            ApiProblems.ToProblemDetails(
                                result.Error,
                                signedIn: false
                            )
                        );
                }
            )
            .WithName("GetPublicFilesToken")
            .WithTags("PublicFiles")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        return api;
    }
}
