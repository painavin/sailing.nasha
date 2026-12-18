/*
 * Module Name
 *
 *      BoatTrialEcho.cs
 *
 * Reference
 *
 *      docs/architecture/boat/boat-checkin.md section 2
 *
 * Abstract
 *
 *      POST /api/boat/trial-echo on the Functions host (trial 1); the work is
 *      in NashaApi's BoatTrialApi.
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
using NashaLib.Common;

namespace NashaFn.Apis.Http;

public sealed class BoatTrialEcho(BoatTrialApi boatTrialApi)
{
    // Anonymous to the Functions runtime: the boat's Entra token, checked in
    // BoatTrialApi, is the credential.
    [Function(nameof(BoatTrialEcho))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "post",
            Route = BoatTrialApi.Route
        )]
            HttpRequest request,
        CancellationToken cancellationToken
    )
    {
        Result<BoatTrialEchoResponse> result = await boatTrialApi.EchoAsync(
            request,
            cancellationToken
        );
        return result.IsSuccess
            ? new OkObjectResult(result.Value)
            : new StatusCodeResult(StatusCodes.Status403Forbidden);
    }
}
