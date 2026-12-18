/*
 * Module Name
 *
 *      ListProjectNotes.cs
 *
 * Abstract
 *
 *      GET /api/vessels/{vesselId}/projects/{projectId}/notes on the Functions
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

public sealed class ListProjectNotes(
    PrincipalReader reader,
    LogbookApi logbookApi
)
{
    [Function(nameof(ListProjectNotes))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "get",
            Route = LogbookRoutes.Notes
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
            await logbookApi.ListNotesAsync(
                principal,
                command,
                cancellationToken
            ),
            principal
        );
    }
}
