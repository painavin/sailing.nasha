/*
 * Module Name
 *
 *      McpToolCalls.cs
 *
 * Reference
 *
 *      docs/architecture/common/mcp-tools.md section 3
 *
 * Abstract
 *
 *      Runs a tool body as the caller: builds the principal from the token, or
 *      answers the refusal. Shared by every read tool.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Threading.Tasks;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using NashaApi.Helpers;
using NashaLib.Common;

namespace NashaApi.Mcp;

public static class McpToolCalls
{
    public static async Task<CallToolResult> AsCallerAsync(
        RequestContext<CallToolRequestParams> context,
        Func<NashaPrincipal, Task<CallToolResult>> call
    )
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(call);

        Result<NashaPrincipal> principal = McpPrincipal.From(
            McpCaller.From(context.User)
        );
        return principal.IsFailure
            ? McpToolResults.Failed(principal.Error)
            : await call(principal.Value);
    }

    // The caller's object id, the key the API's rate limits count by.
    public static string? KeyOf(NashaPrincipal principal) =>
        principal.User?.Value;
}
