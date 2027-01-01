/*
 * Module Name
 *
 *      GetSpareAttachmentReadLink.cs
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 5
 *
 * Abstract
 *
 *      GET.../inventory/{spareId}/attachments/{attachmentId} on the Functions
 *      host: a short-lived read link to one Ready file.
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

public sealed class GetSpareAttachmentReadLink(
    PrincipalReader reader,
    InventoryMediaApi mediaApi
)
{
    [Function(nameof(GetSpareAttachmentReadLink))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "get",
            Route = InventoryRoutes.Attachment
        )]
            HttpRequest request,
        string vesselId,
        string spareId,
        string attachmentId,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        NashaPrincipal principal = reader.Read(request);
        SpareAttachmentRef target = new(vesselId, spareId, attachmentId);
        return LogbookHttp.ToHttp(
            await mediaApi.GetAttachmentReadAsync(
                principal,
                target,
                cancellationToken
            ),
            principal
        );
    }
}
