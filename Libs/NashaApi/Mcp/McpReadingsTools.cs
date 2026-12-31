/*
 * Module Name
 *
 *      McpReadingsTools.cs
 *
 * Reference
 *
 *      docs/architecture/common/mcp-tools.md section 2
 *
 * Abstract
 *
 *      get_readings: ReadingsApi.GetAsync with the route's own parameters. The API gives each role its own series and refuses a series above the caller.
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
using NashaLib.Common;
using Role = NashaLib.Common.Role;

namespace NashaApi.Mcp;

[McpServerToolType]
public sealed class McpReadingsTools(ReadingsApi readingsApi)
{
    [
        McpServerTool(Name = "get_readings", ReadOnly = true),
        McpToolAccess(McpToolAreas.Connector, Role.Public),
        Description(
            "The boat's meters and gauges (engine hours, tank levels and "
                + "so on) with their latest values, as JSON; you see the "
                + "series your role may read. Pass series (a series id) to "
                + "add that series' history, newest first, with from and "
                + "to (UTC times) to narrow it, and limit; pass the "
                + "history's nextCursor back as cursor for the next page. "
                + "Read only."
        )
    ]
    public Task<CallToolResult> GetReadings(
        RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken,
        string? series = null,
        string? from = null,
        string? to = null,
        string? cursor = null,
        string? limit = null
    ) => McpToolCalls.AsCallerAsync(context, async principal =>
        {
            Result<ReadingsReadResult> result = await readingsApi.GetAsync(
                principal,
                new ReadingsGetQuery(
                    series,
                    from,
                    to,
                    cursor,
                    limit,
                    McpToolCalls.KeyOf(principal)
                ),
                cancellationToken
            );
            return result.IsFailure
                ? McpToolResults.Failed(result.Error)
                : McpToolResults.Json(result.Value.Body);
        });
}
