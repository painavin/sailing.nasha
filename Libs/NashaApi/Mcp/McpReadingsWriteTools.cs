/*
 * Module Name
 *
 *      McpReadingsWriteTools.cs
 *
 * Reference
 *
 *      docs/architecture/common/mcp-tools.md section 9
 *      docs/architecture/readings/readings.md
 *
 * Abstract
 *
 *      The readings writes (exposure levels 2 and 3): each forwards to the
 *      ReadingsApi method its route calls, as the caller.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using NashaApi.Apis;
using NashaLib.Common;
using NashaLib.Readings;
using Role = NashaLib.Common.Role;

namespace NashaApi.Mcp;

[McpServerToolType]
public sealed class McpReadingsWriteTools(ReadingsApi readingsApi)
{
    [
        McpServerTool(
            Name = "create_reading",
            ReadOnly = false,
            Destructive = false,
            Idempotent = false
        ),
        McpToolAccess(McpToolAreas.Connector, Role.Editor),
        Description(
            "WRITES: adds a manual reading to a series (for a counter or "
                + "gauge, value is the reading; for an event, the run's "
                + "length in seconds and at is when it started) and "
                + "returns the series as JSON. A counter value moves "
                + "maintenance due dates. acceptLower allows a value "
                + "below the latest. Repeating the call adds another "
                + "reading. vesselId defaults to 'nasha'."
        )
    ]
    public Task<CallToolResult> CreateReading(
        RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken,
        string seriesId,
        double value,
        DateTimeOffset at,
        bool acceptLower = false,
        string? vesselId = null
    ) =>
        McpToolCalls.AsCallerAsync(context, async principal =>
            McpToolResults.From(
                await readingsApi.AddReadingAsync(
                    principal,
                    new AddReadingCommand(
                        vesselId ?? Vessels.Nasha,
                        seriesId,
                        new AddReadingRequest(value, at, acceptLower)
                    ),
                    cancellationToken
                )
            )
        );

    [
        McpServerTool(
            Name = "update_reading_series",
            ReadOnly = false,
            Destructive = false,
            Idempotent = true
        ),
        McpToolAccess(McpToolAreas.Connector, Role.Owner),
        Description(
            "WRITES: creates the series with this id, or updates it "
                + "(name, unit, category, feed from a boat path), and "
                + "returns the series as JSON. A rename or new unit "
                + "affects every reading under it and what maintenance "
                + "reads. kind (Counter, Gauge, Event) is for a new "
                + "series only. audience (Crew, Lookout or Public) is who "
                + "sees the series; left out it keeps the series' own (a "
                + "new one starts Crew). Owner only. vesselId defaults to 'nasha'."
        )
    ]
    public Task<CallToolResult> UpdateReadingSeries(
        RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken,
        string seriesId,
        string name,
        string unit,
        FeedRequest? feed = null,
        SeriesKind? kind = null,
        SeriesCategory? category = null,
        SeriesAudience? audience = null,
        string? vesselId = null
    ) => McpToolCalls.AsCallerAsync(context, async principal =>
        {
            Result<SeriesWriteResult> saved = await readingsApi.SaveSeriesAsync(
                principal,
                new SaveSeriesCommand(
                    vesselId ?? Vessels.Nasha,
                    seriesId,
                    new SeriesRequest(name, unit, feed)
                    {
                        Kind = kind,
                        Category = category,
                        Audience = audience,
                    }
                ),
                cancellationToken
            );
            return saved.IsSuccess
                ? McpToolResults.Json(saved.Value.Series)
                : McpToolResults.Failed(saved.Error);
        });

    [
        McpServerTool(
            Name = "update_latest_reading",
            ReadOnly = false,
            Destructive = false,
            Idempotent = true
        ),
        McpToolAccess(McpToolAreas.Connector, Role.Editor),
        Description(
            "WRITES: replaces the value of a series' newest reading (the "
                + "API corrects only the newest) and returns the series as "
                + "JSON. It can move maintenance due dates. vesselId "
                + "defaults to 'nasha'."
        )
    ]
    public Task<CallToolResult> UpdateLatestReading(
        RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken,
        string seriesId,
        double value,
        string? vesselId = null
    ) =>
        McpToolCalls.AsCallerAsync(context, async principal =>
            McpToolResults.From(
                await readingsApi.CorrectLatestAsync(
                    principal,
                    new CorrectLatestCommand(
                        vesselId ?? Vessels.Nasha,
                        seriesId,
                        new CorrectLatestRequest(value)
                    ),
                    cancellationToken
                )
            )
        );
}
