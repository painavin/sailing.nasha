/*
 * Module Name
 *
 *      GetAttachmentReadLink.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *
 * Abstract
 *
 *      GET.../notes/{noteId}/attachments/{attachmentId} on the Functions host:
 *      a short-lived read-only link to one Ready file, after the area and Money
 *      checks. LogbookApi does the work.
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

public sealed class GetAttachmentReadLink(
    PrincipalReader reader,
    LogbookApi logbookApi
)
{
    [Function(nameof(GetAttachmentReadLink))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "get",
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
            await logbookApi.GetAttachmentReadAsync(
                principal,
                target,
                cancellationToken
            ),
            principal
        );
    }
}
