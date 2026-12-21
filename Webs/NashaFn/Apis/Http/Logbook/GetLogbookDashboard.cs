/*
 * Module Name
 *
 *      GetLogbookDashboard.cs
 *
 * Abstract
 *
 *      GET /api/vessels/{vesselId}/logbook/dashboard on the Functions host;
 *      LogbookApi does the work and the role checks.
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

public sealed class GetLogbookDashboard(
    PrincipalReader reader,
    LogbookApi logbookApi
)
{
    [Function(nameof(GetLogbookDashboard))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "get",
            Route = LogbookRoutes.Dashboard
        )]
            HttpRequest request,
        string vesselId,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        NashaPrincipal principal = reader.Read(request);
        return LogbookHttp.ToHttp(
            await logbookApi.GetDashboardAsync(
                principal,
                vesselId,
                request.Query[LogbookRoutes.KindParameter],
                cancellationToken
            ),
            principal
        );
    }
}
