/*
 * Module Name
 *
 *      UpdateProject.cs
 *
 * Abstract
 *
 *      PUT /api/vessels/{vesselId}/projects/{projectId} on the Functions host;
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
using NashaLib.Common;
using NashaLib.Logbook;

namespace NashaFn.Apis.Http;

public sealed class UpdateProject(PrincipalReader reader, LogbookApi logbookApi)
{
    [Function(nameof(UpdateProject))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "put",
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
        Result access = logbookApi.CheckAccess(principal, vesselId, edit: true);
        if (access.IsFailure)
        {
            return LogbookHttp.Problem(access.Error, principal);
        }

        BodyRead<ProjectRequest> read =
            await LogbookHttp.ReadBodyAsync<ProjectRequest>(
                request,
                principal,
                cancellationToken
            );
        if (read.Body is not { } body)
        {
            return read.Refusal!;
        }

        UpdateProjectCommand command = new(
            new ProjectRef(vesselId, projectId),
            body,
            LogbookHttp.IfMatch(request)
        );
        return LogbookHttp.ToHttp(
            await logbookApi.UpdateProjectAsync(
                principal,
                command,
                cancellationToken
            ),
            principal
        );
    }
}
