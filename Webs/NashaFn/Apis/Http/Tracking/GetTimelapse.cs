/*
 * Module Name
 *
 *      GetTimelapse.cs
 *
 * Abstract
 *
 *      GET /api/timelapse/years and /api/timelapse/years/{year} on the
 *      Functions host; TimelapseApi does the work and picks the source from the
 *      caller's role. Never cached: one URL, different answers by role.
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

public sealed class GetTimelapseYears(
    PrincipalReader reader,
    TimelapseApi timelapse
)
{
    [Function(nameof(GetTimelapseYears))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "get",
            Route = TimelapseRoutes.Years
        )]
            HttpRequest request,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        NashaPrincipal principal = reader.Read(request);
        return LogbookHttp.ToHttp(
            await timelapse.GetYearsAsync(
                principal,
                ClientAddress.From(request),
                cancellationToken
            ),
            principal
        );
    }
}

public sealed class GetTimelapseYear(
    PrincipalReader reader,
    TimelapseApi timelapse
)
{
    [Function(nameof(GetTimelapseYear))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "get",
            Route = TimelapseRoutes.Year
        )]
            HttpRequest request,
        int year,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        NashaPrincipal principal = reader.Read(request);
        return LogbookHttp.ToHttp(
            await timelapse.GetYearAsync(
                principal,
                year,
                ClientAddress.From(request),
                cancellationToken
            ),
            principal
        );
    }
}
