/*
 * Module Name
 *
 *      GetRoles.cs
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 1
 *
 * Abstract
 *
 *      POST /api/GetRoles, Static Web Apps' roles function (auth.rolesSource);
 *      the work is in NashaApi's RolesApi.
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

// Anonymous at the function level: the linked backend refuses direct calls, and
// Static Web Apps blocks external ones to a rolesSource. A call that got
// through could add a made-up name to the people list, though only Static Web
// Apps' own call sets a session's roles.
public sealed class GetRoles(RolesApi rolesApi)
{
    [Function(nameof(GetRoles))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "post",
            Route = RolesApi.Route
        )]
            HttpRequest request,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        return new OkObjectResult(
            await rolesApi.GetRolesAsync(request.Body, cancellationToken)
        );
    }
}
