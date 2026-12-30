/*
 * Module Name
 *
 *      McpWhoAmITool.cs
 *
 * Reference
 *
 *      docs/architecture/common/mcp-tools.md section 2
 *
 * Abstract
 *
 *      whoami: MeApi.Get for the caller, the same MeResponse the site's /api/me gives.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.ComponentModel;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using Role = NashaLib.Common.Role;

namespace NashaApi.Mcp;

[McpServerToolType]
public sealed class McpWhoAmITool(MeApi meApi)
{
    [
        McpServerTool(Name = "whoami", ReadOnly = true),
        McpToolAccess(McpToolAreas.Connector, Role.Public),
        Description(
            "Whether you are signed in, your id and site roles. Read only."
        )
    ]
    public CallToolResult WhoAmI(RequestContext<CallToolRequestParams> context)
    {
        Result<NashaPrincipal> principal = McpPrincipal.From(
            McpCaller.From(context.User)
        );
        return principal.IsFailure
            ? McpToolResults.Failed(principal.Error)
            : McpToolResults.Json(meApi.Get(principal.Value));
    }
}
