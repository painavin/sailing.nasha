/*
 * Module Name
 *
 *      DeleteProject.cs
 *
 * Abstract
 *
 *      DELETE /api/vessels/{vesselId}/projects/{projectId} on the Functions
 *      host; LogbookApi does the work and the role checks.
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

public sealed class DeleteProject(PrincipalReader reader, LogbookApi logbookApi)
{
    [Function(nameof(DeleteProject))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "delete",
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
        DeleteProjectCommand command = new(
            new ProjectRef(vesselId, projectId),
            LogbookHttp.IfMatch(request)
        );
        return LogbookHttp.ToHttp(
            await logbookApi.DeleteProjectAsync(
                principal,
                command,
                cancellationToken
            ),
            principal
        );
    }
}
