/*
 * Module Name
 *
 *      GetPublicPassages.cs
 *
 * Abstract
 *
 *      GET /api/public/passages on the Functions host; PublicPassagesApi does
 *      the work. Anonymous.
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

public sealed class GetPublicPassages(PublicPassagesApi publicApi)
{
    [Function(nameof(GetPublicPassages))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "get",
            Route = PublicPassagesRoutes.Passages
        )]
            HttpRequest request,
        CancellationToken cancellationToken
    )
    {
        Result<PublicPassagesResponse> result = await publicApi.GetAsync(
            ClientAddress.From(request),
            cancellationToken
        );
        if (result.IsSuccess)
        {
            PublicPassagesApi.MarkPublicCache(
                request.HttpContext.Response,
                result.Value.PrivacyRulesOff
            );
        }
        else
        {
            PerUserResponse.MarkNoStore(request.HttpContext.Response);
        }

        return LogbookHttp.ToHttp(result, NashaPrincipal.Anonymous);
    }
}
