/*
 * Module Name
 *
 *      SearchLogbook.cs
 *
 * Abstract
 *
 *      GET /api/vessels/{vesselId}/logbook/search on the Functions host;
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

public sealed class SearchLogbook(PrincipalReader reader, LogbookApi logbookApi)
{
    [Function(nameof(SearchLogbook))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "get",
            Route = LogbookRoutes.Search
        )]
            HttpRequest request,
        string vesselId,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        NashaPrincipal principal = reader.Read(request);
        SearchLogbookQuery query = new(
            vesselId,
            request.Query[LogbookRoutes.QueryParameter]
        )
        {
            Kind = request.Query[LogbookRoutes.KindParameter],
        };
        return LogbookHttp.ToHttp(
            await logbookApi.SearchAsync(principal, query, cancellationToken),
            principal
        );
    }
}
