/*
 * Module Name
 *
 *      GetPublicFilesToken.cs
 *
 * Reference
 *
 *      docs/architecture/site/public-files-api.md section 8
 *
 * Abstract
 *
 *      GET /api/public-files/token: anonymous trigger; the work is in
 *      PublicFilesApi.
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

public sealed class GetPublicFilesToken(PublicFilesApi publicFilesApi)
{
    [Function(nameof(GetPublicFilesToken))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "get",
            Route = PublicFilesRoutes.Token
        )]
            HttpRequest request,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        PublicFilesRequest query = new(
            request.Query[PublicFilesRoutes.ContainerParameter],
            request.Query[PublicFilesRoutes.FolderParameter],
            ClientAddress.From(request)
        );
        Result<PublicFilesTokenResponse> result =
            await publicFilesApi.GetTokenAsync(query, cancellationToken);
        return LogbookHttp.ToHttp(result, NashaPrincipal.Anonymous);
    }
}
