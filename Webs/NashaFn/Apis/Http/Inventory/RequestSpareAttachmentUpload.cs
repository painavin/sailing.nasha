/*
 * Module Name
 *
 *      RequestSpareAttachmentUpload.cs
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 5
 *
 * Abstract
 *
 *      POST.../inventory/{spareId}/attachments on the Functions host: asks for an
 *      upload slot.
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
using NashaLib.Common;

namespace NashaFn.Apis.Http;

public sealed class RequestSpareAttachmentUpload(
    PrincipalReader reader,
    InventoryApi inventoryApi,
    InventoryMediaApi mediaApi
)
{
    [Function(nameof(RequestSpareAttachmentUpload))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "post",
            Route = InventoryRoutes.Attachments
        )]
            HttpRequest request,
        string vesselId,
        string spareId,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        NashaPrincipal principal = reader.Read(request);
        Result access = inventoryApi.CheckAccess(
            principal,
            vesselId,
            edit: true
        );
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

        return LogbookHttp.ToHttp(
            await mediaApi.RequestUploadAsync(
                principal,
                new UploadSpareAttachmentCommand(vesselId, spareId, body),
                cancellationToken
            ),
            principal
        );
    }
}
