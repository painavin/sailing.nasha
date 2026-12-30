/*
 * Module Name
 *
 *      CreateSpare.cs
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 5
 *
 * Abstract
 *
 *      POST /api/vessels/{vesselId}/inventory on the Functions host;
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

public sealed class CreateSpare(
    PrincipalReader reader,
    InventoryApi inventoryApi
)
{
    [Function(nameof(CreateSpare))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "post",
            Route = InventoryRoutes.Spares
        )]
            HttpRequest request,
        string vesselId,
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

        BodyRead<CreateSpareRequest> read =
            await LogbookHttp.ReadBodyAsync<CreateSpareRequest>(
                request,
                principal,
                cancellationToken
            );
        if (read.Body is not { } body)
        {
            return read.Refusal!;
        }

        return LogbookHttp.ToHttp(
            await inventoryApi.CreateAsync(
                principal,
                vesselId,
                body,
                cancellationToken
            ),
            principal
        );
    }
}
