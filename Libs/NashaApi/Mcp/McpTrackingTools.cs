/*
 * Module Name
 *
 *      McpTrackingTools.cs
 *
 * Reference
 *
 *      docs/architecture/common/mcp-tools.md section 2
 *      docs/architecture/tracking/gps-fix-privacy.md
 *
 * Abstract
 *
 *      list_timelapse_years, get_timelapse_year, get_latest_gps_fix and list_track_segments: each forwards to its API class as the caller. The API decides what position the caller may see.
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
public sealed class McpTrackingTools(
    TimelapseApi timelapseApi,
    TrackingApi trackingApi,
    SegmentsApi segmentsApi
)
{
    [
        McpServerTool(Name = "list_timelapse_years", ReadOnly = true),
        McpToolAccess(McpToolAreas.Connector, Role.Public),
        Description(
            "The years that have a season timelapse, as JSON. Data only, "
                + "no video. Read only."
        )
    ]
    public Task<CallToolResult> TimelapseYears(
        RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken
    ) =>
        McpToolCalls.AsCallerAsync(context, async principal =>
            McpToolResults.From(
                await timelapseApi.GetYearsAsync(
                    principal,
                    McpToolCalls.KeyOf(principal),
                    cancellationToken
                )
            )
        );

    [
        McpServerTool(Name = "get_timelapse_year", ReadOnly = true),
        McpToolAccess(McpToolAreas.Connector, Role.Public),
        Description(
            "One year's season timelapse data (the legs and their "
                + "geometry) as JSON, as the site's timelapse draws it for "
                + "your role. Can be long. Read only."
        )
    ]
    public Task<CallToolResult> TimelapseYear(
        RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken,
        int year
    ) =>
        McpToolCalls.AsCallerAsync(context, async principal =>
            McpToolResults.From(
                await timelapseApi.GetYearAsync(
                    principal,
                    year,
                    McpToolCalls.KeyOf(principal),
                    cancellationToken
                )
            )
        );

    [
        McpServerTool(Name = "get_latest_gps_fix", ReadOnly = true),
        McpToolAccess(McpToolAreas.Connector, Role.Crew),
        Description(
            "The boat's newest valid GPS fix (time, latitude, longitude) "
                + "as JSON. Crew and above only; anyone else is refused. "
                + "vessel defaults to 'nasha'. Read only."
        )
    ]
    public Task<CallToolResult> LatestGpsFix(
        RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken,
        string? vessel = null
    ) =>
        McpToolCalls.AsCallerAsync(context, async principal =>
            McpToolResults.From(
                await trackingApi.GetLatestAsync(
                    principal,
                    vessel,
                    cancellationToken
                )
            )
        );

    [
        McpServerTool(Name = "list_track_segments", ReadOnly = true),
        McpToolAccess(McpToolAreas.Connector, Role.Crew),
        Description(
            "The boat's track as segments (passages and stays), as JSON. "
                + "Crew and above only. With no from and until it is the "
                + "whole log newest first, a page at a time: pass "
                + "nextCursor back as cursor. from and until (UTC times) "
                + "give one range, with no cursor. Can be long. Read only."
        )
    ]
    public Task<CallToolResult> TrackSegments(
        RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken,
        string? vessel = null,
        string? from = null,
        string? until = null,
        string? cursor = null
    ) =>
        McpToolCalls.AsCallerAsync(context, async principal =>
            McpToolResults.From(
                await segmentsApi.GetSegmentsAsync(
                    principal,
                    new SegmentsQuery
                    {
                        Vessel = vessel,
                        From = from,
                        Until = until,
                        Cursor = cursor,
                    },
                    cancellationToken
                )
            )
        );
}
