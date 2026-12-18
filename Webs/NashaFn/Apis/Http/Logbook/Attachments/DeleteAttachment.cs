/*
 * Module Name
 *
 *      DeleteAttachment.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *
 * Abstract
 *
 *      DELETE.../notes/{noteId}/attachments/{attachmentId} on the Functions
 *      host: removes the file and its entry on the note. LogbookApi does the
 *      work and the role checks.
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

public sealed class DeleteAttachment(
    PrincipalReader reader,
    LogbookApi logbookApi
)
{
    [Function(nameof(DeleteAttachment))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "delete",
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
        AttachmentRef target = new(vesselId, projectId, noteId, attachmentId);
        return LogbookHttp.ToHttp(
            await logbookApi.DeleteAttachmentAsync(
                principal,
                target,
                cancellationToken
            ),
            principal
        );
    }
}
