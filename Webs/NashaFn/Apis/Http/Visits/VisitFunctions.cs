/*
 * Module Name
 *
 *      VisitFunctions.cs
 *
 * Reference
 *
 *      docs/architecture/common/visit-telemetry.md section 3
 *      docs/architecture/common/visit-telemetry.md section 5
 *
 * Abstract
 *
 *      HTTP triggers for the visit beacon (anonymous) and the Owner's visit
 *      numbers (a 404 for everyone else). The work is in NashaApi.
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

public sealed class PostVisit(
    PrincipalReader reader,
    CrossSiteCheck crossSite,
    VisitsApi visitsApi
)
{
    [Function(nameof(PostVisit))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "post",
            Route = VisitsRoutes.Beacon
        )]
            HttpRequest request,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        if (LogbookHttp.RefuseCrossSite(crossSite, request) is { } refused)
        {
            return refused;
        }

        Result recorded = await visitsApi.RecordAsync(
            request,
            cancellationToken
        );
        return recorded.IsSuccess
            ? new NoContentResult()
            : LogbookHttp.Problem(recorded.Error, reader.Read(request));
    }
}

public sealed class GetVisitStats(
    PrincipalReader reader,
    VisitStatsApi visitStatsApi
)
{
    [Function(nameof(GetVisitStats))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "get",
            Route = VisitsRoutes.Stats
        )]
            HttpRequest request,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        NashaPrincipal principal = reader.Read(request);
        return LogbookHttp.ToHttp(
            await visitStatsApi.GetAsync(principal, cancellationToken),
            principal
        );
    }
}

public sealed class GetVisitLatest(
    PrincipalReader reader,
    VisitStatsApi visitStatsApi
)
{
    [Function(nameof(GetVisitLatest))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "get",
            Route = VisitsRoutes.Latest
        )]
            HttpRequest request,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        NashaPrincipal principal = reader.Read(request);
        return LogbookHttp.ToHttp(
            await visitStatsApi.GetLatestAsync(
                principal,
                request.Query[VisitsRoutes.BeforeParameter],
                cancellationToken
            ),
            principal
        );
    }
}
