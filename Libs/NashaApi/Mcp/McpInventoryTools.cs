/*
 * Module Name
 *
 *      McpInventoryTools.cs
 *
 * Reference
 *
 *      docs/architecture/common/mcp-tools.md section 2
 *      docs/architecture/inventory/inventory.md section 5
 *
 * Abstract
 *
 *      The inventory read: forwards to InventoryApi as the caller.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using NashaApi.Apis;
using NashaLib.Common;
using Role = NashaLib.Common.Role;

namespace NashaApi.Mcp;

[McpServerToolType]
public sealed class McpInventoryTools(InventoryApi inventoryApi)
{
    [
        McpServerTool(Name = "list_spares", ReadOnly = true),
        McpToolAccess(McpToolAreas.Connector, Role.Crew),
        Description(
            "The boat's spares and supplies as JSON: counts (all, "
                + "lowStock, toBuy, recentlyUsed), the items (name, "
                + "category, onHand, minimum, location, part number, "
                + "fits, critical, toBuy, lowStock and the last 10 "
                + "changes), the To buy list and the known locations. "
                + "view is All (default), LowStock, ToBuy or "
                + "RecentlyUsed; q searches the items; kind is All "
                + "(default), Spare, Tool or Equipment. Each item has a "
                + "kind; a Tool or Equipment has no minimum, and the "
                + "price (paid), the purchase date, toolsSpent and "
                + "equipmentSpent are Money area, left "
                + "out for anyone who may not read it. The items are "
                + "one page of up to 100 (limit, 50 by default): total "
                + "counts every match, and while nextCursor is set, "
                + "pass it as cursor to get the next page (keep view, "
                + "q and kind the same). vesselId "
                + "defaults to 'nasha'. Read only: it never changes "
                + "stock."
        )
    ]
    public Task<CallToolResult> ListSpares(
        RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken,
        string? vesselId = null,
        string? view = null,
        string? q = null,
        string? kind = null,
        string? cursor = null,
        string? limit = null
    ) =>
        McpToolCalls.AsCallerAsync(context, async principal =>
            McpToolResults.From(
                await inventoryApi.ListAsync(
                    principal,
                    vesselId ?? Vessels.Nasha,
                    new InventoryListQuery
                    {
                        View = view,
                        Query = q,
                        Kind = kind,
                        Cursor = cursor,
                        Limit = limit,
                    },
                    cancellationToken
                )
            )
        );
}
