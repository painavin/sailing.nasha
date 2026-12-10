/*
 * Module Name
 *
 *      GetTracks.cs
 *
 * Abstract
 *
 *      GET /api/tracking/tracks on the Functions host; TrackingApi does the work and the role checks.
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

public sealed class GetTracks(PrincipalReader reader, TrackingApi trackingApi)
{
    [Function(nameof(GetTracks))]
    public async Task<IActionResult> Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = TrackingRoutes.Tracks)] HttpRequest request,
        CancellationToken cancellationToken)
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        var principal = reader.Read(request);
        var query = new TracksQuery
        {
            Vessel = request.Query["vessel"],
            From = request.Query["from"],
            Until = request.Query["until"],
            MaxGapHours = request.Query["maxGapHours"],
        };
        return LogbookHttp.ToHttp(await trackingApi.GetTracksAsync(principal, query, cancellationToken), principal);
    }
}
