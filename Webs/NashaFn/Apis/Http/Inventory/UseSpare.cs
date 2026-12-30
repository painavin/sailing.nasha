/*
 * Module Name
 *
 *      UseSpare.cs
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 5
 *
 * Abstract
 *
 *      POST /api/vessels/{vesselId}/inventory/{spareId}/use on the Functions host;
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

public sealed class UseSpare(PrincipalReader reader, InventoryApi inventoryApi)
{
    [Function(nameof(UseSpare))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "post",
            Route = InventoryRoutes.Use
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

        BodyRead<UseSpareRequest> read =
            await LogbookHttp.ReadBodyAsync<UseSpareRequest>(
                request,
                principal,
                cancellationToken
            );
        if (read.Body is not { } body)
        {
            return read.Refusal!;
        }

        return LogbookHttp.ToHttp(
            await inventoryApi.UseAsync(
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
