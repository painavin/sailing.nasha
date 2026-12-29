/*
 * Module Name
 *
 *      McpPingTools.cs
 *
 * Reference
 *
 *      docs/architecture/common/mcp-connector.md section 2
 *
 * Abstract
 *
 *      The two ping tools of the first connector version: no real data.
 *      Each declares the lowest role that may use it; McpToolGate enforces
 *      the role.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.ComponentModel;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Role = NashaLib.Common.Role;

namespace NashaApi.Mcp;

[McpServerToolType]
public sealed class McpPingTools
{
    [
        McpServerTool(Name = "ping"),
        McpToolAccess(McpToolAreas.Connector, Role.Public),
        Description("Answers pong. Open to any signed-in person.")
    ]
    public CallToolResult Ping() => Reply("pong");

    [
        McpServerTool(Name = "ping_crew"),
        McpToolAccess(McpToolAreas.Connector, Role.Crew),
        Description("Answers pong. Needs the Crew role or higher.")
    ]
    public CallToolResult PingCrew() => Reply("pong (crew)");

    private static CallToolResult Reply(string text) =>
        new() { Content = [new TextContentBlock { Text = text }] };
}
