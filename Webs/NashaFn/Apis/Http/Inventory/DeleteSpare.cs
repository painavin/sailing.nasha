/*
 * Module Name
 *
 *      DeleteSpare.cs
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 5
 *
 * Abstract
 *
 *      DELETE /api/vessels/{vesselId}/inventory/{spareId} on the Functions host;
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

namespace NashaFn.Apis.Http;

public sealed class DeleteSpare(
    PrincipalReader reader,
    InventoryApi inventoryApi
)
{
    [Function(nameof(DeleteSpare))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "delete",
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
        return LogbookHttp.ToHttp(
            await inventoryApi.DeleteAsync(
                principal,
                vesselId,
                spareId,
                cancellationToken
            ),
            principal
        );
    }
}
