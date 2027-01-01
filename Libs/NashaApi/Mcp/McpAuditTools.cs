/*
 * Module Name
 *
 *      McpAuditTools.cs
 *
 * Reference
 *
 *      docs/architecture/common/mcp-tools.md section 2
 *      docs/architecture/common/audit-search.md section 5
 *
 * Abstract
 *
 *      The audit search read: forwards to AuditSearchApi as the caller, Owner
 *      only. Nothing here writes, reindexes or deletes; the call itself is
 *      audited by the gate as mcp.tool-call.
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
public sealed class McpAuditTools(AuditSearchApi auditSearchApi)
{
    [
        McpServerTool(Name = "search_audit_log", ReadOnly = true),
        McpToolAccess(McpToolAreas.Connector, Role.Owner),
        Description(
            "Search the audit log of edits and commands, newest first, as "
                + "JSON: time, actor (an object id or system), action, target "
                + "type and id, the project a note, task or attachment "
                + "belongs to, and the names of the fields changed (never "
                + "values). Filters are optional and combine: from and to "
                + "(ISO 8601 UTC), action (exact, such as project.update) or "
                + "actionPrefix (such as note.), targetType, targetId, "
                + "parentId (a project id), relatedTo (a project id: the "
                + "project itself and its notes, tasks and attachments), "
                + "actor. One page at a time: pass nextCursor back as cursor "
                + "for the next one. Owner only. Read only."
        )
    ]
    public Task<CallToolResult> SearchAuditLog(
        RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken,
        string? from = null,
        string? to = null,
        string? action = null,
        string? actionPrefix = null,
        string? targetType = null,
        string? targetId = null,
        string? parentId = null,
        string? relatedTo = null,
        string? actor = null,
        string? pageSize = null,
        string? cursor = null
    ) =>
        McpToolCalls.AsCallerAsync(context, async principal =>
            McpToolResults.From(
                await auditSearchApi.SearchAsync(
                    principal,
                    new AuditSearchRequest
                    {
                        From = from,
                        To = to,
                        Action = action,
                        ActionPrefix = actionPrefix,
                        TargetType = targetType,
                        TargetId = targetId,
                        ParentId = parentId,
                        RelatedTo = relatedTo,
                        Actor = actor,
                        PageSize = pageSize,
                        Cursor = cursor,
                    },
                    cancellationToken
                )
            )
        );
}
