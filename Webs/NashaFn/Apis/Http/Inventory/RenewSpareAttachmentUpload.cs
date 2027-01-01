/*
 * Module Name
 *
 *      RenewSpareAttachmentUpload.cs
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 5
 *
 * Abstract
 *
 *      POST.../inventory/{spareId}/attachments/{attachmentId}/upload on the
 *      Functions host: a fresh upload link for a file still Pending.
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

public sealed class RenewSpareAttachmentUpload(
    PrincipalReader reader,
    CrossSiteCheck crossSite,
    InventoryMediaApi mediaApi
)
{
    [Function(nameof(RenewSpareAttachmentUpload))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "post",
            Route = InventoryRoutes.AttachmentUpload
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
            await mediaApi.RenewUploadAsync(
                principal,
                target,
                cancellationToken
            ),
            principal
        );
    }
}
