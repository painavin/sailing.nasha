/*
 * Module Name
 *
 *      McpAlertTools.cs
 *
 * Reference
 *
 *      docs/architecture/common/mcp-tools.md section 2
 *
 * Abstract
 *
 *      The alerts reads: forward to AlertsApi as the caller. Nothing here
 *      subscribes, sends, checks Pushover or touches a token.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using NashaApi.Apis;
using NashaLib.Common;
using NashaLib.Notify;
using Role = NashaLib.Common.Role;

namespace NashaApi.Mcp;

[McpServerToolType]
public sealed class McpAlertTools(AlertsApi alertsApi)
{
    [
        McpServerTool(Name = "get_alert_status", ReadOnly = true),
        McpToolAccess(McpToolAreas.Connector, Role.Crew),
        Description(
            "Whether you are subscribed to boat alerts on Pushover, and "
                + "since when, as JSON. Read only: it never subscribes "
                + "or sends anything."
        )
    ]
    public Task<CallToolResult> GetAlertStatus(
        RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken
    ) =>
        McpToolCalls.AsCallerAsync(context, async principal =>
            McpToolResults.From(
                await alertsApi.GetStatusAsync(principal, cancellationToken)
            )
        );

    [
        McpServerTool(Name = "list_alert_people", ReadOnly = true),
        McpToolAccess(McpToolAreas.Connector, Role.Owner),
        Description(
            "The people who can get boat alerts, as JSON: name, roles, "
                + "whether subscribed to Pushover, masked email, place on "
                + "the alert list and whether eligible. Read only: it "
                + "never sends or changes anything."
        )
    ]
    public Task<CallToolResult> ListAlertPeople(
        RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken
    ) =>
        McpToolCalls.AsCallerAsync(context, async principal =>
            McpToolResults.From(
                Hidden(
                    await alertsApi.ListPeopleAsync(
                        principal,
                        cancellationToken
                    )
                )
            )
        );

    // The person id is never sent; the email is already masked.
    public static Result<AlertPeopleResponse> Hidden(
        Result<AlertPeopleResponse> listed
    )
    {
        if (listed.IsFailure)
        {
            return listed;
        }

        return new AlertPeopleResponse(
            listed
                .Value.People.Select(person => person with { PersonId = "" })
                .ToList()
        );
    }
}
