/*
 * Module Name
 *
 *      GetPublicSite.cs
 *
 * Abstract
 *
 *      GET /api/public/site on the Functions host; PublicSiteApi does the work.
 *      Anonymous.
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

public sealed class GetPublicSite(PublicSiteApi siteApi)
{
    [Function(nameof(GetPublicSite))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "get",
            Route = PublicSiteRoutes.Site
        )]
            HttpRequest request,
        CancellationToken cancellationToken
    )
    {
        Result<PublicSiteResponse> result = await siteApi.GetAsync(
            ClientAddress.From(request),
            cancellationToken
        );
        if (result.IsSuccess)
        {
            PublicSiteApi.MarkPublicCache(request.HttpContext.Response);
        }
        else
        {
            PerUserResponse.MarkNoStore(request.HttpContext.Response);
        }

        return LogbookHttp.ToHttp(result, NashaPrincipal.Anonymous);
    }
}
