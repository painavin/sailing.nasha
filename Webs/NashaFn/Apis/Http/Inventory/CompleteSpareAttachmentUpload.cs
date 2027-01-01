/*
 * Module Name
 *
 *      CompleteSpareAttachmentUpload.cs
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 5
 *
 * Abstract
 *
 *      POST.../inventory/{spareId}/attachments/{attachmentId}/complete on the
 *      Functions host: the server checks the uploaded file, marks it Ready.
 *      InventoryMediaApi does the work and the role checks.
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

public sealed class CompleteSpareAttachmentUpload(
    PrincipalReader reader,
    CrossSiteCheck crossSite,
    InventoryMediaApi mediaApi
)
{
    [Function(nameof(CompleteSpareAttachmentUpload))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "post",
            Route = InventoryRoutes.AttachmentComplete
        )]
            HttpRequest request,
        string vesselId,
        string spareId,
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
        SpareAttachmentRef target = new(vesselId, spareId, attachmentId);
        return LogbookHttp.ToHttp(
            await mediaApi.CompleteUploadAsync(
                principal,
                target,
                cancellationToken
            ),
            principal
        );
    }
}
