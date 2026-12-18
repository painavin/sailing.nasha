/*
 * Module Name
 *
 *      UpdateProjectNote.cs
 *
 * Abstract
 *
 *      PUT /api/vessels/{vesselId}/projects/{projectId}/notes/{noteId} on the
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

public sealed class UpdateProjectNote(
    PrincipalReader reader,
    LogbookApi logbookApi
)
{
    [Function(nameof(UpdateProjectNote))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "put",
            Route = LogbookRoutes.Note
        )]
            HttpRequest request,
        string vesselId,
        string projectId,
        string noteId,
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

        BodyRead<ProjectNoteUpdateRequest> read =
            await LogbookHttp.ReadBodyAsync<ProjectNoteUpdateRequest>(
                request,
                principal,
                cancellationToken
            );
        if (read.Body is not { } body)
        {
            return read.Refusal!;
        }

        UpdateNoteCommand command = new(
            new NoteRef(vesselId, projectId, noteId),
            body,
            LogbookHttp.IfMatch(request)
        );
        return LogbookHttp.ToHttp(
            await logbookApi.UpdateNoteAsync(
                principal,
                command,
                cancellationToken
            ),
            principal
        );
    }
}
