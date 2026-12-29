/*
 * Module Name
 *
 *      McpToolGate.cs
 *
 * Reference
 *
 *      docs/architecture/common/mcp-connector.md section 7
 *      docs/architecture/common/security.md section 1
 *
 * Abstract
 *
 *      The server-side gate on every connector tool: tools/list shows a
 *      caller only the tools their roles allow, a call to any other tool is
 *      refused exactly like an unknown one, and every call is audited.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using NashaLib.Common;
using Role = NashaLib.Common.Role;

namespace NashaApi.Mcp;

public static class McpToolGate
{
    // The lowest role of a tool, from its attribute. A tool without the
    // attribute has none, so nobody may use it.
    public static Role? MinimumRoleOf(McpServerTool tool)
    {
        ArgumentNullException.ThrowIfNull(tool);

        return tool
            .Metadata.OfType<McpToolAccessAttribute>()
            .FirstOrDefault()
            ?.MinimumRole;
    }

    public static bool MayUse(McpCaller caller, McpServerTool tool)
    {
        ArgumentNullException.ThrowIfNull(caller);

        Role? minimum = MinimumRoleOf(tool);
        return minimum is not null && caller.MayUse(minimum.Value);
    }

    public static McpRequestFilter<
        ListToolsRequestParams,
        ListToolsResult
    > ListFilter() =>
        next =>
            async (context, cancellationToken) =>
            {
                ListToolsResult result = await next(context, cancellationToken)
                    .ConfigureAwait(false);
                McpCaller caller = McpCaller.From(context.User);
                HashSet<string> allowed = context
                    .Services!.GetServices<McpServerTool>()
                    .Where(tool => MayUse(caller, tool))
                    .Select(tool => tool.ProtocolTool.Name)
                    .ToHashSet(StringComparer.Ordinal);
                result.Tools = result
                    .Tools.Where(tool => allowed.Contains(tool.Name))
                    .ToList();
                return result;
            };

    public static McpRequestFilter<
        CallToolRequestParams,
        CallToolResult
    > CallFilter() =>
        next =>
            async (context, cancellationToken) =>
            {
                McpCaller caller = McpCaller.From(context.User);
                string name = context.Params?.Name ?? string.Empty;
                IAuditLog audit =
                    context.Services!.GetRequiredService<IAuditLog>();
                TimeProvider time =
                    context.Services!.GetRequiredService<TimeProvider>();

                McpServerTool? tool = context.MatchedPrimitive as McpServerTool;
                if (tool is null || !MayUse(caller, tool))
                {
                    await AppendAsync(
                            audit,
                            time,
                            caller,
                            name,
                            "refused",
                            cancellationToken
                        )
                        .ConfigureAwait(false);
                    // The same error as a tool that does not exist.
                    throw new McpProtocolException(
                        $"Unknown tool: '{name}'",
                        McpErrorCode.InvalidParams
                    );
                }

                CallToolResult result;
                try
                {
                    result = await next(context, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch
                {
                    await AppendAsync(
                            audit,
                            time,
                            caller,
                            name,
                            "error",
                            cancellationToken
                        )
                        .ConfigureAwait(false);
                    throw;
                }

                await AppendAsync(
                        audit,
                        time,
                        caller,
                        name,
                        result.IsError == true ? "tool-error" : "ok",
                        cancellationToken
                    )
                    .ConfigureAwait(false);
                return result;
            };

    // Who (oid), the roles and scopes held, the tool and the outcome. Names
    // only, never an argument or a result. A failed append fails the call.
    private static Task AppendAsync(
        IAuditLog audit,
        TimeProvider time,
        McpCaller caller,
        string tool,
        string outcome,
        CancellationToken cancellationToken
    )
    {
        List<string> fields = [$"outcome:{outcome}"];
        fields.AddRange(caller.RoleNames.Select(role => $"role:{role}"));
        fields.AddRange(caller.Scopes.Select(scope => $"scope:{scope}"));
        return audit.AppendAsync(
            new AuditEntry(
                time.GetUtcNow(),
                caller.ObjectId,
                Vessels.Nasha,
                AuditActions.McpToolCall,
                "mcp-tool",
                tool.Length > AuditLimits.MaxTargetIdLength
                    ? tool[..AuditLimits.MaxTargetIdLength]
                    : tool,
                fields
            ),
            cancellationToken
        );
    }
}
