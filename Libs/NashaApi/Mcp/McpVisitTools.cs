/*
 * Module Name
 *
 *      McpVisitTools.cs
 *
 * Reference
 *
 *      docs/architecture/common/mcp-tools.md section 2
 *      docs/architecture/common/visit-telemetry.md
 *
 * Abstract
 *
 *      get_visit_stats and list_latest_visits: VisitStatsApi as the caller. Owner only; anyone else gets the API's not found. The store holds no personal data.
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
using Role = NashaLib.Common.Role;

namespace NashaApi.Mcp;

[McpServerToolType]
public sealed class McpVisitTools(VisitStatsApi visitStatsApi)
{
    [
        McpServerTool(Name = "get_visit_stats", ReadOnly = true),
        McpToolAccess(McpToolAreas.Connector, Role.Owner),
        Description(
            "Visitor counts for the site (by period, page and referrer) "
                + "as JSON. Owner only. Read only."
        )
    ]
    public Task<CallToolResult> VisitStats(
        RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken
    ) =>
        McpToolCalls.AsCallerAsync(context, async principal =>
            McpToolResults.From(
                await visitStatsApi.GetAsync(principal, cancellationToken)
            )
        );

    [
        McpServerTool(Name = "list_latest_visits", ReadOnly = true),
        McpToolAccess(McpToolAreas.Connector, Role.Owner),
        Description(
            "The latest visits, newest first, as JSON. before (a UTC time) "
                + "is required and gives the page older than it; use the "
                + "oldest time of the page before as the next before. Owner "
                + "only. Read only."
        )
    ]
    public Task<CallToolResult> LatestVisits(
        RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken,
        string before
    ) =>
        McpToolCalls.AsCallerAsync(context, async principal =>
            McpToolResults.From(
                await visitStatsApi.GetLatestAsync(
                    principal,
                    before,
                    cancellationToken
                )
            )
        );
}
