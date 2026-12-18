/*
 * Module Name
 *
 *      GetLogbookSettings.cs
 *
 * Abstract
 *
 *      GET /api/vessels/{vesselId}/logbook/settings on the Functions host;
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

public sealed class GetLogbookSettings(
    PrincipalReader reader,
    LogbookApi logbookApi
)
{
    [Function(nameof(GetLogbookSettings))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "get",
            Route = LogbookRoutes.Settings
        )]
            HttpRequest request,
        string vesselId,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        NashaPrincipal principal = reader.Read(request);
        return LogbookHttp.ToHttp(
            await logbookApi.GetSettingsAsync(
                principal,
                vesselId,
                cancellationToken
            ),
            principal
        );
    }
}
