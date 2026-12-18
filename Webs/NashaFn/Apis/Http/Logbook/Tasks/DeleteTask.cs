/*
 * Module Name
 *
 *      DeleteTask.cs
 *
 * Abstract
 *
 *      DELETE /api/vessels/{vesselId}/projects/{projectId}/tasks/{taskId} on
 *      the Functions host; LogbookApi does the work and the role checks.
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

public sealed class DeleteTask(PrincipalReader reader, LogbookApi logbookApi)
{
    [Function(nameof(DeleteTask))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "delete",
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
        DeleteTaskCommand command = new(
            new TaskRef(vesselId, projectId, taskId),
            LogbookHttp.IfMatch(request)
        );
        return LogbookHttp.ToHttp(
            await logbookApi.DeleteTaskAsync(
                principal,
                command,
                cancellationToken
            ),
            principal
        );
    }
}
