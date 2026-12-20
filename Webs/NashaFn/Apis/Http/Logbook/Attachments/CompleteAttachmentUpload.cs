/*
 * Module Name
 *
 *      CompleteAttachmentUpload.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *
 * Abstract
 *
 *      POST.../notes/{noteId}/attachments/{attachmentId}/complete on the
 *      Functions host: the server checks the uploaded file and marks it Ready.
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

namespace NashaFn.Apis.Http;

public sealed class CompleteAttachmentUpload(
    PrincipalReader reader,
    CrossSiteCheck crossSite,
    LogbookApi logbookApi
)
{
    [Function(nameof(CompleteAttachmentUpload))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "post",
            Route = LogbookRoutes.AttachmentComplete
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
        if (LogbookHttp.RefuseCrossSite(crossSite, request) is { } refused)
        {
            return refused;
        }

        NashaPrincipal principal = reader.Read(request);
        AttachmentRef target = new(vesselId, projectId, noteId, attachmentId);
        return LogbookHttp.ToHttp(
            await logbookApi.CompleteUploadAsync(
                principal,
                target,
                cancellationToken
            ),
            principal
        );
    }
}
