/*
 * Module Name
 *
 *      CreateProjectNote.cs
 *
 * Abstract
 *
 *      POST /api/vessels/{vesselId}/projects/{projectId}/notes on the Functions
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
using NashaLib.Common;

namespace NashaFn.Apis.Http;

public sealed class CreateProjectNote(
    PrincipalReader reader,
    LogbookApi logbookApi
)
{
    [Function(nameof(CreateProjectNote))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "post",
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
        Result access = logbookApi.CheckAccess(principal, vesselId, edit: true);
        if (access.IsFailure)
        {
            return LogbookHttp.Problem(access.Error, principal);
        }

        BodyRead<ProjectNoteRequest> read =
            await LogbookHttp.ReadBodyAsync<ProjectNoteRequest>(
                request,
                principal,
                cancellationToken
            );
        if (read.Body is not { } body)
        {
            return read.Refusal!;
        }

        CreateNoteCommand command = new(
            new ProjectRef(vesselId, projectId),
            body
        );
        return LogbookHttp.ToHttp(
            await logbookApi.CreateNoteAsync(
                principal,
                command,
                cancellationToken
            ),
            principal
        );
    }
}
