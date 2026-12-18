/*
 * Module Name
 *
 *      GetProject.cs
 *
 * Abstract
 *
 *      GET /api/vessels/{vesselId}/projects/{projectId} on the Functions host;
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

public sealed class GetProject(PrincipalReader reader, LogbookApi logbookApi)
{
    [Function(nameof(GetProject))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "get",
            Route = LogbookRoutes.Project
        )]
            HttpRequest request,
        string vesselId,
        string projectId,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        NashaPrincipal principal = reader.Read(request);
        ProjectRef command = new(vesselId, projectId);
        return LogbookHttp.ToHttp(
            await logbookApi.GetProjectAsync(
                principal,
                command,
                cancellationToken
            ),
            principal
        );
    }
}
