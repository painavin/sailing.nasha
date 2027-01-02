/*
 * Module Name
 *
 *      GetInventory.cs
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 5
 *
 * Abstract
 *
 *      GET /api/vessels/{vesselId}/inventory on the Functions host;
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

public sealed class GetInventory(
    PrincipalReader reader,
    InventoryApi inventoryApi
)
{
    [Function(nameof(GetInventory))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "get",
            Route = InventoryRoutes.Spares
        )]
            HttpRequest request,
        string vesselId,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        NashaPrincipal principal = reader.Read(request);
        return LogbookHttp.ToHttp(
            await inventoryApi.ListAsync(
                principal,
                vesselId,
                new InventoryListQuery
                {
                    View = request.Query[InventoryRoutes.ViewParameter],
                    Query = request.Query[InventoryRoutes.QueryParameter],
                    Kind = request.Query[InventoryRoutes.KindParameter],
                    Cursor = request.Query[InventoryRoutes.CursorParameter],
                    Limit = request.Query[InventoryRoutes.LimitParameter],
                },
                cancellationToken
            ),
            principal
        );
    }
}
