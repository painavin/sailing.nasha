/*
 * Module Name
 *
 *      McpPeopleTools.cs
 *
 * Reference
 *
 *      docs/architecture/common/mcp-tools.md section 2
 *      docs/architecture/people/people.md section 5
 *
 * Abstract
 *
 *      The people list with their roles: forwards to SettingsApi.PeopleAsync
 *      as the caller. Names and roles only, as the settings page shows.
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
public sealed class McpPeopleTools(SettingsApi settingsApi)
{
    [
        McpServerTool(Name = "list_people", ReadOnly = true),
        McpToolAccess(McpToolAreas.Connector, Role.Editor),
        Description(
            "The site's people with their roles, as JSON: the counts and "
                + "a page of names for each role. role (owner, editor, crew, "
                + "lookout or guest) narrows it, search matches a name, take "
                + "is the page size and after is a group's next cursor. "
                + "Names and roles only. Read only."
        )
    ]
    public Task<CallToolResult> ListPeople(
        RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken,
        string? role = null,
        string? search = null,
        string? take = null,
        string? after = null
    ) =>
        McpToolCalls.AsCallerAsync(context, async principal =>
            McpToolResults.From(
                await settingsApi.PeopleAsync(
                    principal,
                    role,
                    search,
                    take,
                    after,
                    cancellationToken
                )
            )
        );
}
