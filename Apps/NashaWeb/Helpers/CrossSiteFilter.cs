/*
 * Module Name
 *
 *      CrossSiteFilter.cs
 *
 * Reference
 *
 *      docs/architecture/common/security.md section 6
 *
 * Abstract
 *
 *      Endpoint filter that refuses a cross-site browser request before the
 *      handler runs, so no role check, store or limiter sees it.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.DependencyInjection;
using NashaApi.Helpers;

namespace NashaWeb.Apis;

public static class CrossSiteFilter
{
    public static RouteHandlerBuilder RejectCrossSite(
        this RouteHandlerBuilder route
    )
    {
        ArgumentNullException.ThrowIfNull(route);

        return route
            .AddEndpointFilter(
                async (context, next) =>
                {
                    HttpContext http = context.HttpContext;
                    CrossSiteCheck check =
                        http.RequestServices.GetRequiredService<CrossSiteCheck>();
                    return check.Check(http.Request).IsFailure
                        ? TypedResults.Problem(CrossSiteCheck.Problem())
                        : await next(context);
                }
            )
            .ProducesProblem(StatusCodes.Status403Forbidden);
    }
}
