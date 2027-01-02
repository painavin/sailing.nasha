/*
 * Module Name
 *
 *      McpInventoryWriteTools.cs
 *
 * Reference
 *
 *      docs/architecture/common/mcp-tools.md section 9
 *      docs/architecture/inventory/inventory.md section 5
 *
 * Abstract
 *
 *      The spares writes (exposure levels 1 and 2): each forwards to the
 *      InventoryApi method its route calls, as the caller.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using NashaApi.Apis;
using NashaLib.Common;
using NashaLib.Inventory;
using Role = NashaLib.Common.Role;

namespace NashaApi.Mcp;

[McpServerToolType]
public sealed class McpInventoryWriteTools(InventoryApi inventoryApi)
{
    [
        McpServerTool(
            Name = "create_spare",
            ReadOnly = false,
            Destructive = false,
            Idempotent = false
        ),
        McpToolAccess(McpToolAreas.Connector, Role.Editor),
        Description(
            "WRITES: adds a spare or supply item and returns it as JSON. "
                + "onHand is the starting count (later counts change "
                + "through update_spare_stock); toBuy puts it on the To "
                + "buy list. kind is Spare (default), Tool or Equipment "
                + "(owned, not consumed, such as binoculars or a "
                + "life jacket; a drill is a Tool): both have "
                + "no minimum (send 0) and is never critical; paid (the "
                + "whole price) and purchasedAt are for a Tool or Equipment only and "
                + "Money area (refused without Money edit rights). links "
                + "is a list of {url, title}; files go through "
                + "create_attachment_upload. Repeating the call adds "
                + "another item. "
                + "vesselId defaults to 'nasha'."
        )
    ]
    public Task<CallToolResult> CreateSpare(
        RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken,
        string name,
        string category,
        int onHand,
        int minimum,
        string? location = null,
        string? partNumber = null,
        string? fits = null,
        string? notes = null,
        bool critical = false,
        bool toBuy = false,
        SpareKind? kind = null,
        decimal? paid = null,
        DateTimeOffset? purchasedAt = null,
        IReadOnlyList<NoteLinkRequest>? links = null,
        string? vesselId = null
    ) =>
        McpToolCalls.AsCallerAsync(context, async principal =>
            McpToolResults.From(
                await inventoryApi.CreateAsync(
                    principal,
                    vesselId ?? Vessels.Nasha,
                    new CreateSpareRequest(name, category, onHand, minimum)
                    {
                        Location = location,
                        PartNumber = partNumber,
                        Fits = fits,
                        Notes = notes,
                        Critical = critical,
                        ToBuy = toBuy,
                        Kind = kind,
                        Paid = paid,
                        PurchasedAt = purchasedAt,
                        Links = links,
                    },
                    cancellationToken
                )
            )
        );

    [
        McpServerTool(
            Name = "update_spare",
            ReadOnly = false,
            Destructive = false,
            Idempotent = true
        ),
        McpToolAccess(McpToolAreas.Connector, Role.Editor),
        Description(
            "WRITES: replaces a spare's descriptive fields (name, "
                + "category, minimum, location, part number, fits, notes, "
                + "critical, kind, paid, purchasedAt, links) and returns it "
                + "as JSON. A Tool or Equipment has no minimum (0), and paid and "
                + "purchasedAt are Money area; omit them to keep the "
                + "stored price and date, or send clearPrice true to remove "
                + "both. Sending links replaces "
                + "them (files stay); omit to keep them. It never "
                + "changes the "
                + "count or the To buy flag (update_spare_stock does). "
                + "Send every field. vesselId defaults to 'nasha'."
        )
    ]
    public Task<CallToolResult> UpdateSpare(
        RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken,
        string spareId,
        string name,
        string category,
        int minimum,
        string? location = null,
        string? partNumber = null,
        string? fits = null,
        string? notes = null,
        bool critical = false,
        SpareKind? kind = null,
        decimal? paid = null,
        DateTimeOffset? purchasedAt = null,
        bool clearPrice = false,
        IReadOnlyList<NoteLinkRequest>? links = null,
        string? vesselId = null
    ) =>
        McpToolCalls.AsCallerAsync(context, async principal =>
            McpToolResults.From(
                await inventoryApi.UpdateAsync(
                    principal,
                    vesselId ?? Vessels.Nasha,
                    spareId,
                    new UpdateSpareRequest(name, category, minimum)
                    {
                        Location = location,
                        PartNumber = partNumber,
                        Fits = fits,
                        Notes = notes,
                        Critical = critical,
                        Kind = kind,
                        Paid = paid,
                        PurchasedAt = purchasedAt,
                        KeepPaid = paid is null && !clearPrice,
                        KeepPurchasedAt = purchasedAt is null && !clearPrice,
                        Links = links,
                    },
                    cancellationToken
                )
            )
        );

    [
        McpServerTool(
            Name = "update_spare_stock",
            ReadOnly = false,
            Destructive = false,
            Idempotent = false
        ),
        McpToolAccess(McpToolAreas.Connector, Role.Editor),
        Description(
            "WRITES: changes a spare's count by delta (a non-zero whole "
                + "number, never below 0; positive is bought, negative is "
                + "used) and/or sets its To buy flag, and returns it as "
                + "JSON. The site's Use button. Repeating the call "
                + "changes the count again. vesselId defaults to 'nasha'."
        )
    ]
    public Task<CallToolResult> UpdateSpareStock(
        RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken,
        string spareId,
        int? delta = null,
        bool? toBuy = null,
        string? vesselId = null
    ) =>
        McpToolCalls.AsCallerAsync(context, async principal =>
            McpToolResults.From(
                await inventoryApi.UseAsync(
                    principal,
                    vesselId ?? Vessels.Nasha,
                    spareId,
                    new UseSpareRequest { Delta = delta, ToBuy = toBuy },
                    cancellationToken
                )
            )
        );
}
