/*
 * Module Name
 *
 *      UpdateTask.cs
 *
 * Abstract
 *
 *      PUT /api/vessels/{vesselId}/projects/{projectId}/tasks/{taskId} on the
 *      Functions host; LogbookApi does the work and the role checks.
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

namespace NashaFn.Apis.Http;

public sealed class UpdateTask(PrincipalReader reader, LogbookApi logbookApi)
{
    [Function(nameof(UpdateTask))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "put",
            Route = LogbookRoutes.Task
        )]
            HttpRequest request,
        string vesselId,
        string projectId,
        string taskId,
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

        BodyRead<ProjectTaskRequest> read =
            await LogbookHttp.ReadBodyAsync<ProjectTaskRequest>(
                request,
                principal,
                cancellationToken
            );
        if (read.Body is not { } body)
        {
            return read.Refusal!;
        }

        UpdateTaskCommand command = new(
            new TaskRef(vesselId, projectId, taskId),
            body,
            LogbookHttp.IfMatch(request)
        );
        return LogbookHttp.ToHttp(
            await logbookApi.UpdateTaskAsync(
                principal,
                command,
                cancellationToken
            ),
            principal
        );
    }
}
