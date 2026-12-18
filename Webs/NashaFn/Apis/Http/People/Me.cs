/*
 * Module Name
 *
 *      Me.cs
 *
 * Abstract
 *
 *      GET /api/me on the Functions host; the work is in NashaApi's MeApi.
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
using NashaApi.Helpers;

namespace NashaFn.Apis.Http;

public sealed class Me(PrincipalReader reader, MeApi meApi)
{
    [Function(nameof(Me))]
    public IActionResult Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = MeApi.Route)]
            HttpRequest request
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        return new OkObjectResult(meApi.Get(reader.Read(request)));
    }
}
