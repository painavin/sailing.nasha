/*
 * Module Name
 *
 *      ApiEndpoints.cs
 *
 * Abstract
 *
 *      Maps /api routes onto NashaApi operations; the local counterpart of NashaFn's HTTP triggers.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using NashaApi.Apis;

namespace NashaWeb.Apis;

public static class ApiEndpoints
{
    public static IEndpointRouteBuilder MapNashaApis(this IEndpointRouteBuilder endpoints)
    {
        var api = endpoints.MapGroup("/api");

        api.MapGet(HealthApi.Route, (HealthApi healthApi) => TypedResults.Ok(healthApi.Get()));

        return endpoints;
    }
}
