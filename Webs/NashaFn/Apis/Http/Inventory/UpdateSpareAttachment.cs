/*
 * Module Name
 *
 *      UpdateSpareAttachment.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *
 * Abstract
 *
 *      PUT /api/vessels/{vesselId}/inventory/{spareId}/attachments/{attachmentId} on the Functions host: a file's caption or a
 *      link's title; InventoryMediaApi does the work and the role checks.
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

public sealed class UpdateSpareAttachment(
    PrincipalReader reader,
    InventoryApi inventoryApi,
    InventoryMediaApi mediaApi
)
{
    [Function(nameof(UpdateSpareAttachment))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "put",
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
        Result access = inventoryApi.CheckAccess(
            principal,
            vesselId,
            edit: true
        );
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

        return LogbookHttp.ToHttp(
            await mediaApi.UpdateAttachmentAsync(
                principal,
                new UpdateSpareAttachmentCommand(
                    new SpareAttachmentRef(vesselId, spareId, attachmentId),
                    body
                ),
                cancellationToken
            ),
            principal
        );
    }
}
