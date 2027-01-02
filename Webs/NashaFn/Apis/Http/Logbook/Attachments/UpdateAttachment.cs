/*
 * Module Name
 *
 *      UpdateAttachment.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *
 * Abstract
 *
 *      PUT /api/vessels/{vesselId}/projects/{projectId}/notes/{noteId}/attachments/{attachmentId} on the Functions host: a file's caption or a
 *      link's title; LogbookApi does the work and the role checks.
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

public sealed class UpdateAttachment(
    PrincipalReader reader,
    LogbookApi logbookApi
)
{
    [Function(nameof(UpdateAttachment))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "put",
            Route = LogbookRoutes.Attachment
        )]
            HttpRequest request,
        string vesselId,
        string projectId,
        string noteId,
        string attachmentId,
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

        BodyRead<UpdateAttachmentRequest> read =
            await LogbookHttp.ReadBodyAsync<UpdateAttachmentRequest>(
                request,
                principal,
                cancellationToken
            );
        if (read.Body is not { } body)
        {
            return read.Refusal!;
        }

        UpdateAttachmentCommand command = new(
            new AttachmentRef(vesselId, projectId, noteId, attachmentId),
            body
        );
        return LogbookHttp.ToHttp(
            await logbookApi.UpdateAttachmentAsync(
                principal,
                command,
                cancellationToken
            ),
            principal
        );
    }
}
