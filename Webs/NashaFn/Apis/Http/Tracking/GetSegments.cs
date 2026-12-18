/*
 * Module Name
 *
 *      GetSegments.cs
 *
 * Abstract
 *
 *      GET /api/tracking/segments on the Functions host; SegmentsApi does the
 *      work and the role checks. Never anonymous.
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

public sealed class GetSegments(PrincipalReader reader, SegmentsApi segmentsApi)
{
    [Function(nameof(GetSegments))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "get",
            Route = SegmentRoutes.Segments
        )]
            HttpRequest request,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        NashaPrincipal principal = reader.Read(request);
        SegmentsQuery query = new()
        {
            Vessel = request.Query["vessel"],
            From = request.Query["from"],
            Until = request.Query["until"],
            Cursor = request.Query["cursor"],
        };
        return LogbookHttp.ToHttp(
            await segmentsApi.GetSegmentsAsync(
                principal,
                query,
                cancellationToken
            ),
            principal
        );
    }
}
