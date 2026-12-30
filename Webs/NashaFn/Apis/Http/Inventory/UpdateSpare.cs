/*
 * Module Name
 *
 *      UpdateSpare.cs
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 5
 *
 * Abstract
 *
 *      PUT /api/vessels/{vesselId}/inventory/{spareId} on the Functions host;
 *      InventoryApi does the work and the role checks.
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

public sealed class UpdateSpare(
    PrincipalReader reader,
    InventoryApi inventoryApi
)
{
    [Function(nameof(UpdateSpare))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "put",
            Route = InventoryRoutes.Spare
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

        BodyRead<UpdateSpareRequest> read =
            await LogbookHttp.ReadBodyAsync<UpdateSpareRequest>(
                request,
                principal,
                cancellationToken
            );
        if (read.Body is not { } body)
        {
            return read.Refusal!;
        }

        return LogbookHttp.ToHttp(
            await inventoryApi.UpdateAsync(
                principal,
                vesselId,
                spareId,
                body,
                cancellationToken
            ),
            principal
        );
    }
}
