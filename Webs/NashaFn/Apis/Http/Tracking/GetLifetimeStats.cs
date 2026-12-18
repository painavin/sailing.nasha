/*
 * Module Name
 *
 *      GetLifetimeStats.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-serving.md section 6
 *
 * Abstract
 *
 *      GET /api/stats/lifetime for Azure: anonymous, the public lifetime
 *      counters. Cache header on success only.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;

namespace NashaFn.Apis.Http;

public sealed class GetLifetimeStats(StatsApi statsApi)
{
    [Function(nameof(GetLifetimeStats))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "get",
            Route = StatsRoutes.Lifetime
        )]
            HttpRequest request,
        CancellationToken cancellationToken
    )
    {
        Result<LifetimeStatsResponse> result = await statsApi.GetLifetimeAsync(
            ClientAddress.From(request),
            cancellationToken
        );
        if (result.IsSuccess)
        {
            StatsApi.MarkPublicCache(request.HttpContext.Response);
        }
        else
        {
            PerUserResponse.MarkNoStore(request.HttpContext.Response);
        }

        return LogbookHttp.ToHttp(result, NashaPrincipal.Anonymous);
    }
}
