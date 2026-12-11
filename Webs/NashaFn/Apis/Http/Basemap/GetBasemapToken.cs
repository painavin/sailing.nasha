/*
 * Module Name
 *
 *      GetBasemapToken.cs
 *
 * Abstract
 *
 *      GET /api/basemap/token: anonymous trigger; the work is in BasemapApi.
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

public sealed class GetBasemapToken(BasemapApi basemapApi)
{
    [Function(nameof(GetBasemapToken))]
    public async Task<IActionResult> Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = BasemapApi.Route)] HttpRequest request,
        CancellationToken cancellationToken)
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        Result<BasemapTokenResponse> result = await basemapApi.GetTokenAsync(ClientAddress.From(request), cancellationToken);
        return LogbookHttp.ToHttp(result, NashaPrincipal.Anonymous);
    }
}
