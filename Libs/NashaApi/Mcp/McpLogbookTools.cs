/*
 * Module Name
 *
 *      McpLogbookTools.cs
 *
 * Reference
 *
 *      docs/architecture/common/mcp-tools.md section 2
 *      docs/architecture/logbook/maintenance.md section 5
 *
 * Abstract
 *
 *      The logbook and maintenance reads: each forwards to LogbookApi as the caller. Maintenance jobs are projects of kind Maintenance, as on the site.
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
public sealed class McpLogbookTools(
    LogbookApi logbookApi,
    InventoryMediaApi inventoryMediaApi
)
{
    [
        McpServerTool(Name = "list_projects", ReadOnly = true),
        McpToolAccess(McpToolAreas.Connector, Role.Crew),
        Description(
            "Logbook projects as JSON with a nextCursor; pass it back as "
                + "cursor for the next page. kind is Project (default) or "
                + "Maintenance (the maintenance jobs; use view or section "
                + "for what is due or overdue). series is one repeating "
                + "series of jobs. section, view and limit are the "
                + "projects page's own. What you may see depends on your "
                + "role. vesselId defaults to 'nasha'. Read only."
        )
    ]
    public Task<CallToolResult> ListProjects(
        RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken,
        string? vesselId = null,
        string? section = null,
        string? view = null,
        string? kind = null,
        string? series = null,
        string? cursor = null,
        string? limit = null
    ) =>
        McpToolCalls.AsCallerAsync(context, async principal =>
            McpToolResults.From(
                await logbookApi.ListProjectsAsync(
                    principal,
                    new ListProjectsQuery(vesselId ?? Vessels.Nasha)
                    {
                        Section = section,
                        View = view,
                        Cursor = cursor,
                        Limit = limit,
                        Kind = kind,
                        Series = series,
                    },
                    cancellationToken
                )
            )
        );

    [
        McpServerTool(Name = "get_project", ReadOnly = true),
        McpToolAccess(McpToolAreas.Connector, Role.Crew),
        Description(
            "One logbook project or maintenance job by its id, with its "
                + "tasks, as JSON. Read only."
        )
    ]
    public Task<CallToolResult> GetProject(
        RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken,
        string projectId,
        string? vesselId = null
    ) =>
        McpToolCalls.AsCallerAsync(context, async principal =>
            McpToolResults.From(
                await logbookApi.GetProjectAsync(
                    principal,
                    new ProjectRef(vesselId ?? Vessels.Nasha, projectId),
                    cancellationToken
                )
            )
        );

    [
        McpServerTool(Name = "list_project_notes", ReadOnly = true),
        McpToolAccess(McpToolAreas.Connector, Role.Crew),
        Description(
            "The notes of one project or maintenance job, as JSON. "
                + "Attachments are listed by name, never their bytes. "
                + "Read only."
        )
    ]
    public Task<CallToolResult> ListProjectNotes(
        RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken,
        string projectId,
        string? vesselId = null
    ) =>
        McpToolCalls.AsCallerAsync(context, async principal =>
            McpToolResults.From(
                await logbookApi.ListNotesAsync(
                    principal,
                    new ProjectRef(vesselId ?? Vessels.Nasha, projectId),
                    cancellationToken
                )
            )
        );

    [
        McpServerTool(Name = "get_attachment_download", ReadOnly = true),
        McpToolAccess(McpToolAreas.Connector, Role.Crew),
        Description(
            "The address (url, expiresAt) of ONE file, photo or link of a "
                + "note (projectId and noteId) or of an inventory item "
                + "(spareId), exactly one of the two, as JSON. For a file it "
                + "is short-lived and read-only: fetch it yourself "
                + "(for example curl -o); it expires in minutes. For a link "
                + "it is the link's own web address and expiresAt is null. Get the "
                + "attachment id from list_project_notes or list_spares. A photo "
                + "can carry GPS data (EXIF): never pass the address or the "
                + "file on, post it or share it publicly. A file that is "
                + "not Ready and a Money receipt you may not "
                + "read are 'not found'. vesselId defaults to 'nasha'. "
                + "Read only."
        )
    ]
    public Task<CallToolResult> GetAttachmentDownload(
        RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken,
        string attachmentId,
        string? projectId = null,
        string? noteId = null,
        string? spareId = null,
        string? vesselId = null
    ) => McpToolCalls.AsCallerAsync(context, async principal =>
        {
            Error? refused = McpAttachmentOwner.Check(
                projectId,
                noteId,
                spareId
            );
            if (refused is not null)
            {
                return McpToolResults.Failed(refused);
            }

            string vessel = vesselId ?? Vessels.Nasha;
            if (spareId is not null)
            {
                return McpToolResults.From(
                    await inventoryMediaApi.GetAttachmentReadAsync(
                        principal,
                        new SpareAttachmentRef(vessel, spareId, attachmentId),
                        cancellationToken
                    )
                );
            }

            return McpToolResults.From(
                await logbookApi.GetAttachmentReadAsync(
                    principal,
                    new AttachmentRef(
                        vessel,
                        projectId!,
                        noteId!,
                        attachmentId
                    ),
                    cancellationToken
                )
            );
        });

    [
        McpServerTool(Name = "get_logbook_dashboard", ReadOnly = true),
        McpToolAccess(McpToolAreas.Connector, Role.Crew),
        Description(
            "The logbook's counts and first projects per status as JSON. "
                + "kind Maintenance gives the maintenance view: what is "
                + "due soon and overdue. Read only."
        )
    ]
    public Task<CallToolResult> LogbookDashboard(
        RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken,
        string? vesselId = null,
        string? kind = null
    ) =>
        McpToolCalls.AsCallerAsync(context, async principal =>
            McpToolResults.From(
                await logbookApi.GetDashboardAsync(
                    principal,
                    vesselId ?? Vessels.Nasha,
                    kind,
                    cancellationToken
                )
            )
        );

    [
        McpServerTool(Name = "search_logbook", ReadOnly = true),
        McpToolAccess(McpToolAreas.Connector, Role.Crew),
        Description(
            "Searches projects (or, with kind Maintenance, jobs) by a word "
                + "in their text, tasks or notes, as JSON. q is the search "
                + "text. Read only."
        )
    ]
    public Task<CallToolResult> LogbookSearch(
        RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken,
        string q,
        string? vesselId = null,
        string? kind = null
    ) =>
        McpToolCalls.AsCallerAsync(context, async principal =>
            McpToolResults.From(
                await logbookApi.SearchAsync(
                    principal,
                    new SearchLogbookQuery(vesselId ?? Vessels.Nasha, q)
                    {
                        Kind = kind,
                    },
                    cancellationToken
                )
            )
        );
}
