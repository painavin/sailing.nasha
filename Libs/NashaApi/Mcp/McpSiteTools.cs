/*
 * Module Name
 *
 *      McpSiteTools.cs
 *
 * Reference
 *
 *      docs/architecture/common/mcp-tools.md section 2
 *
 * Abstract
 *
 *      get_site_info: PublicSiteApi.GetAsync, keyed on the caller for the rate
 *      limit.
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
public sealed class McpSiteTools(PublicSiteApi siteApi)
{
    [
        McpServerTool(Name = "get_site_info", ReadOnly = true),
        McpToolAccess(McpToolAreas.Connector, Role.Public),
        Description(
            "The public site values as JSON: the general travel plans, the "
                + "cruising region, the region at the last public GPS fix "
                + "and the map display switches. Read only."
        )
    ]
    public Task<CallToolResult> SiteInfo(
        RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken
    ) =>
        McpToolCalls.AsCallerAsync(context, async principal =>
            McpToolResults.From(
                await siteApi.GetAsync(
                    McpToolCalls.KeyOf(principal),
                    cancellationToken
                )
            )
        );
}
