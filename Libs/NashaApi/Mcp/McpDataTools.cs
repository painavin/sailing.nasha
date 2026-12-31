/*
 * Module Name
 *
 *      McpDataTools.cs
 *
 * Reference
 *
 *      docs/architecture/common/mcp-tools.md section 2
 *
 * Abstract
 *
 *      get_lifetime_stats and list_public_passages: each forwards to the API class the site uses, as the caller, keyed on the caller's object id for the rate limit.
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
using NashaApi.Helpers;
using NashaLib.Common;
using Role = NashaLib.Common.Role;

namespace NashaApi.Mcp;

[McpServerToolType]
public sealed class McpDataTools(
    StatsApi statsApi,
    PublicPassagesApi passagesApi
)
{
    [
        McpServerTool(Name = "get_lifetime_stats", ReadOnly = true),
        McpToolAccess(McpToolAreas.Connector, Role.Public),
        Description(
            "The boat's lifetime numbers (miles, nights on passage, days "
                + "sailed, countries visited, since when), as JSON. Read only."
        )
    ]
    public async Task<CallToolResult> LifetimeStats(
        RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken
    )
    {
        Result<NashaPrincipal> principal = McpPrincipal.From(
            McpCaller.From(context.User)
        );
        if (principal.IsFailure)
        {
            return McpToolResults.Failed(principal.Error);
        }

        return McpToolResults.From(
            await statsApi.GetLifetimeAsync(
                principal.Value.User?.Value,
                cancellationToken
            )
        );
    }

    [
        McpServerTool(Name = "list_public_passages", ReadOnly = true),
        McpToolAccess(McpToolAreas.Connector, Role.Public),
        Description(
            "The public passages as GeoJSON: delayed, privacy zones "
                + "trimmed, never the current position. Can be long. Read "
                + "only."
        )
    ]
    public async Task<CallToolResult> PublicPassages(
        RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken
    )
    {
        Result<NashaPrincipal> principal = McpPrincipal.From(
            McpCaller.From(context.User)
        );
        if (principal.IsFailure)
        {
            return McpToolResults.Failed(principal.Error);
        }

        return McpToolResults.From(
            await passagesApi.GetAsync(
                principal.Value.User?.Value,
                cancellationToken
            )
        );
    }
}
