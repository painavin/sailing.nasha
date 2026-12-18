/*
 * Module Name
 *
 *      Health.cs
 *
 * Abstract
 *
 *      GET /api/health on the Functions host; the work is in NashaApi's
 *      HealthApi.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using NashaApi.Apis;

namespace NashaFn.Apis.Http;

public sealed class Health(HealthApi healthApi)
{
    [Function(nameof(Health))]
    public IActionResult Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "get",
            Route = HealthApi.Route
        )]
            HttpRequest request
    )
    {
        return new OkObjectResult(healthApi.Get());
    }
}
