/*
 * Module Name
 *
 *      RequestAttachmentUpload.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *
 * Abstract
 *
 *      POST
 *      /api/vessels/{vesselId}/projects/{projectId}/notes/{noteId}/attachments
 *      on the Functions host; LogbookApi does the work and the role checks.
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

public sealed class RequestAttachmentUpload(
    PrincipalReader reader,
    LogbookApi logbookApi
)
{
    [Function(nameof(RequestAttachmentUpload))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "post",
            Route = LogbookRoutes.Attachments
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

        BodyRead<UploadAttachmentRequest> read =
            await LogbookHttp.ReadBodyAsync<UploadAttachmentRequest>(
                request,
                principal,
                cancellationToken
            );
        if (read.Body is not { } body)
        {
            return read.Refusal!;
        }

        UploadAttachmentCommand command = new(
            new NoteRef(vesselId, projectId, noteId),
            body
        );
        return LogbookHttp.ToHttp(
            await logbookApi.RequestUploadAsync(
                principal,
                command,
                cancellationToken
            ),
            principal
        );
    }
}
