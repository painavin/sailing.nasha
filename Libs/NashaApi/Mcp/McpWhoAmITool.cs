/*
 * Module Name
 *
 *      McpWhoAmITool.cs
 *
 * Reference
 *
 *      docs/architecture/common/mcp-connector.md section 7
 *
 * Abstract
 *
 *      whoami: tells a connected person what the server knows of them from
 *      the token. Open to Public and above. The object id, the roles and the
 *      scopes only: no email, no tenant.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.ComponentModel;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using NashaLib.Common;
using Role = NashaLib.Common.Role;

namespace NashaApi.Mcp;

[McpServerToolType]
public sealed class McpWhoAmITool
{
    [
        McpServerTool(Name = "whoami", ReadOnly = true),
        McpToolAccess(McpToolAreas.Connector, Role.Public),
        Description("Your object id, site roles and scopes. Read only.")
    ]
    public CallToolResult WhoAmI(RequestContext<CallToolRequestParams> context)
    {
        McpCaller caller = McpCaller.From(context.User);
        string scopes =
            caller.Scopes.Count == 0 ? "none" : string.Join(' ', caller.Scopes);
        return new CallToolResult
        {
            Content =
            [
                new TextContentBlock
                {
                    Text =
                        $"Object id: {caller.ObjectId}. Roles: {string.Join(", ", caller.RoleNames)}. Scopes: {scopes}.",
                },
            ],
        };
    }
}
