/*
 * Module Name
 *
 *      McpTrackingWriteTools.cs
 *
 * Reference
 *
 *      docs/architecture/common/mcp-tools.md section 9
 *      docs/architecture/tracking/gps-fix-privacy.md section 5
 *
 * Abstract
 *
 *      The tracking writes (exposure levels 2 and 3), Owner only: each
 *      forwards to the API method its route calls, as the caller.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using NashaApi.Apis;
using NashaLib.Common;
using NashaLib.Tracking;
using Role = NashaLib.Common.Role;

namespace NashaApi.Mcp;

[McpServerToolType]
public sealed class McpTrackingWriteTools(
    ProcessApi processApi,
    StayKindApi stayKindApi,
    OwnerEndApi ownerEndApi
)
{
    [
        McpServerTool(
            Name = "set_process_failure_acknowledged",
            ReadOnly = false,
            Destructive = false,
            Idempotent = true
        ),
        McpToolAccess(McpToolAreas.Connector, Role.Owner),
        Description(
            "WRITES: clears the notice of a failed Reprocess. at must be "
                + "the time of the failure the notice showed, so a newer "
                + "failure is never cleared unseen. Owner only."
        )
    ]
    public Task<CallToolResult> SetProcessFailureAcknowledged(
        RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken,
        DateTimeOffset at
    ) =>
        McpToolCalls.AsCallerAsync(context, async principal =>
            McpToolResults.From(
                await processApi.AcknowledgeFailureAsync(
                    principal,
                    new ProcessAcknowledgeRequest(at),
                    cancellationToken
                )
            )
        );

    [
        McpServerTool(
            Name = "set_stay_kind",
            ReadOnly = false,
            Destructive = false,
            Idempotent = true
        ),
        McpToolAccess(McpToolAreas.Connector, Role.Owner),
        Description(
            "WRITES: sets a Stay's kind (Anchor, Mooring, Marina or "
                + "LaidUp) by its segment id and returns it as JSON. The "
                + "kind changes the night counters (a Marina counts "
                + "nights, Laid up does not) and is public. Owner only."
        )
    ]
    public Task<CallToolResult> SetStayKind(
        RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken,
        string segmentId,
        StayKind? kind
    ) =>
        McpToolCalls.AsCallerAsync(context, async principal =>
            McpToolResults.From(
                await stayKindApi.SetAsync(
                    principal,
                    segmentId,
                    new StayKindRequest(kind),
                    cancellationToken
                )
            )
        );

    [
        McpServerTool(
            Name = "set_leg_end",
            ReadOnly = false,
            Destructive = false,
            Idempotent = true
        ),
        McpToolAccess(McpToolAreas.Connector, Role.Owner),
        Description(
            "WRITES: ends the newest Leg by hand (ended true: closes it "
                + "and makes a hidden Laid up Stay) or reopens it (ended "
                + "false: removes that Stay), by its segment id, and "
                + "returns the result as JSON. Owner only."
        )
    ]
    public Task<CallToolResult> SetLegEnd(
        RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken,
        string segmentId,
        bool? ended
    ) =>
        McpToolCalls.AsCallerAsync(context, async principal =>
            McpToolResults.From(
                await ownerEndApi.SetAsync(
                    principal,
                    segmentId,
                    new OwnerEndRequest(ended),
                    cancellationToken
                )
            )
        );
}
