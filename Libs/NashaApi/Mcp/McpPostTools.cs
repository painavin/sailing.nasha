/*
 * Module Name
 *
 *      McpPostTools.cs
 *
 * Reference
 *
 *      docs/architecture/common/mcp-tools.md section 2
 *
 * Abstract
 *
 *      list_posts and get_post: ContentApi.ReadJournalAsync with the route's own parameters, as the caller. The API's role checks decide what comes back.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.ComponentModel;
using System.Globalization;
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
public sealed class McpPostTools(ContentApi contentApi)
{
    [
        McpServerTool(Name = "list_posts", ReadOnly = true),
        McpToolAccess(McpToolAreas.Connector, Role.Public),
        Description(
            "Posts you may read, newest first, as JSON with a nextCursor. "
                + "Pass nextCursor back as cursor for the next page. kind "
                + "and excludeKind filter by post kind; state (Draft, "
                + "Published, Unpublished, All) is for Editor and Owner. "
                + "limit is 1 to 20 (default 10). vesselId defaults to "
                + "'nasha'. Read only."
        )
    ]
    public Task<CallToolResult> ListPosts(
        RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken,
        string? vesselId = null,
        string? kind = null,
        string? excludeKind = null,
        string? state = null,
        string? cursor = null,
        int? limit = null
    ) =>
        ReadAsync(
            context,
            new JournalQuery(vesselId ?? Vessels.Nasha)
            {
                Kind = kind,
                ExcludeKind = excludeKind,
                State = state,
                Cursor = cursor,
                Limit = limit?.ToString(CultureInfo.InvariantCulture),
            },
            cancellationToken
        );

    [
        McpServerTool(Name = "get_post", ReadOnly = true),
        McpToolAccess(McpToolAreas.Connector, Role.Public),
        Description(
            "One post by its id, as JSON in a page of one. A post you may "
                + "not read is reported as not found. vesselId defaults to "
                + "'nasha'. Read only."
        )
    ]
    public Task<CallToolResult> GetPost(
        RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken,
        string postId,
        string? vesselId = null
    ) =>
        ReadAsync(
            context,
            new JournalQuery(vesselId ?? Vessels.Nasha) { PostId = postId },
            cancellationToken
        );

    private async Task<CallToolResult> ReadAsync(
        RequestContext<CallToolRequestParams> context,
        JournalQuery query,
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

        Result<JournalReadResult> result = await contentApi.ReadJournalAsync(
            principal.Value,
            query with
            {
                CallerAddress = principal.Value.User?.Value,
            },
            cancellationToken
        );
        return result.IsFailure
            ? McpToolResults.Failed(result.Error)
            : McpToolResults.Json(result.Value.Page);
    }
}
