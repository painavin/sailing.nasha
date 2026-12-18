/*
 * Module Name
 *
 *      GetLatestGpsFix.cs
 *
 * Abstract
 *
 *      GET /api/tracking/latest on the Functions host; TrackingApi does the
 *      work and the role checks.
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

namespace NashaFn.Apis.Http;

public sealed class GetLatestGpsFix(
    PrincipalReader reader,
    TrackingApi trackingApi
)
{
    [Function(nameof(GetLatestGpsFix))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "get",
            Route = TrackingRoutes.Latest
        )]
            HttpRequest request,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        NashaPrincipal principal = reader.Read(request);
        return LogbookHttp.ToHttp(
            await trackingApi.GetLatestAsync(
                principal,
                request.Query["vessel"],
                cancellationToken
            ),
            principal
        );
    }
}
