/*
 * Module Name
 *
 *      ListProjects.cs
 *
 * Abstract
 *
 *      GET /api/vessels/{vesselId}/projects on the Functions host;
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

public sealed class ListProjects(PrincipalReader reader, LogbookApi logbookApi)
{
    [Function(nameof(ListProjects))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "get",
            Route = LogbookRoutes.Projects
        )]
            HttpRequest request,
        string vesselId,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        NashaPrincipal principal = reader.Read(request);
        ListProjectsQuery query = new(vesselId)
        {
            Section = request.Query[LogbookRoutes.SectionParameter],
            View = request.Query[LogbookRoutes.ViewParameter],
            Cursor = request.Query[LogbookRoutes.CursorParameter],
            Limit = request.Query[LogbookRoutes.LimitParameter],
            Kind = request.Query[LogbookRoutes.KindParameter],
            Series = request.Query[LogbookRoutes.SeriesParameter],
        };
        return LogbookHttp.ToHttp(
            await logbookApi.ListProjectsAsync(
                principal,
                query,
                cancellationToken
            ),
            principal
        );
    }
}
