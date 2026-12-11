/*
 * Module Name
 *
 *      BasemapTokenEndpoints.cs
 *
 * Abstract
 *
 *      GET /api/basemap/token (anonymous): the same operation NashaFn serves, for the public Map card.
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

public static class BasemapTokenEndpoints
{
    public static RouteGroupBuilder MapBasemapTokenApi(this RouteGroupBuilder api)
    {
        api.MapGet(BasemapApi.Route, async (HttpContext http, BasemapApi basemapApi, CancellationToken cancellationToken) =>
        {
            PerUserResponse.MarkNoStore(http.Response);
            Result<BasemapTokenResponse> result = await basemapApi.GetTokenAsync(ClientAddress.From(http.Request), cancellationToken);
            return result.IsSuccess
                ? (Results<Ok<BasemapTokenResponse>, ProblemHttpResult>)TypedResults.Ok(result.Value)
                : TypedResults.Problem(ApiProblems.ToProblemDetails(result.Error, signedIn: false));
        })
        .WithName("GetBasemapToken")
        .WithTags("Basemap")
        .ProducesProblem(StatusCodes.Status429TooManyRequests);

        return api;
    }
}
