/*
 * Module Name
 *
 *      McpLogbookWriteTools.cs
 *
 * Reference
 *
 *      docs/architecture/common/mcp-tools.md section 9
 *      docs/architecture/logbook/logbook.md
 *
 * Abstract
 *
 *      The logbook writes (exposure levels 1 to 3): each forwards to the
 *      LogbookApi method its route calls, as the caller.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using NashaApi.Apis;
using NashaLib.Common;
using NashaLib.Logbook;
using Role = NashaLib.Common.Role;

namespace NashaApi.Mcp;

[McpServerToolType]
public sealed class McpLogbookWriteTools(LogbookApi logbookApi)
{
    [
        McpServerTool(
            Name = "create_note",
            ReadOnly = false,
            Destructive = false,
            Idempotent = false
        ),
        McpToolAccess(McpToolAreas.Connector, Role.Editor),
        Description(
            "WRITES: adds a note to a logbook project or job and returns "
                + "it as JSON. text is the note; cost (Editor and Owner "
                + "only, as the site) is optional; spentOn is the day "
                + "the cost was spent (only with a cost, not in the "
                + "future), and a blank one counts the cost on the day "
                + "the note is saved. Files, photos and "
                + "links go through create_attachment, after the note "
                + "exists; filesFollow true says they come next, so text "
                + "may be blank. Repeating the call adds another note. vesselId "
                + "defaults to 'nasha'."
        )
    ]
    public Task<CallToolResult> CreateNote(
        RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken,
        string projectId,
        string text,
        decimal? cost = null,
        DateTimeOffset? spentOn = null,
        bool filesFollow = false,
        string? vesselId = null
    ) =>
        McpToolCalls.AsCallerAsync(context, async principal =>
            McpToolResults.From(
                await logbookApi.CreateNoteAsync(
                    principal,
                    new CreateNoteCommand(
                        new ProjectRef(vesselId ?? Vessels.Nasha, projectId),
                        new ProjectNoteRequest(text)
                        {
                            Cost = cost,
                            SpentOn = spentOn,
                            FilesFollow = filesFollow,
                        }
                    ),
                    cancellationToken
                )
            )
        );

    [
        McpServerTool(
            Name = "create_task",
            ReadOnly = false,
            Destructive = false,
            Idempotent = false
        ),
        McpToolAccess(McpToolAreas.Connector, Role.Editor),
        Description(
            "WRITES: adds a task to a logbook project or job and returns "
                + "it as JSON. status is ToDo, InProgress, Blocked or "
                + "Done; assignedTo is a person key from the logbook "
                + "settings. Repeating the call adds another task. "
                + "vesselId defaults to 'nasha'."
        )
    ]
    public Task<CallToolResult> CreateTask(
        RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken,
        string projectId,
        string name,
        ProjectTaskStatus status,
        DateTimeOffset? dueDate = null,
        string? assignedTo = null,
        string? notes = null,
        string? vesselId = null
    ) =>
        McpToolCalls.AsCallerAsync(context, async principal =>
            McpToolResults.From(
                await logbookApi.CreateTaskAsync(
                    principal,
                    new CreateTaskCommand(
                        new ProjectRef(vesselId ?? Vessels.Nasha, projectId),
                        new ProjectTaskRequest(
                            name,
                            status,
                            dueDate,
                            assignedTo,
                            notes
                        )
                    ),
                    cancellationToken
                )
            )
        );

    [
        McpServerTool(
            Name = "create_project",
            ReadOnly = false,
            Destructive = false,
            Idempotent = false
        ),
        McpToolAccess(McpToolAreas.Connector, Role.Editor),
        Description(
            "WRITES: creates a logbook project (kind Project, the "
                + "default) or a maintenance job (kind Maintenance, with "
                + "maintenance: repeat and reminder rules, meterId) and "
                + "returns it as JSON. priority is Low, Normal or High; "
                + "status is Planned, Active, Blocked, Complete or "
                + "Cancelled. money (budget, in USD) is the API's own "
                + "Editor and Owner field. Repeating the call creates "
                + "another project. vesselId defaults to 'nasha'."
        )
    ]
    public Task<CallToolResult> CreateProject(
        RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken,
        string title,
        string category,
        ProjectPriority priority,
        ProjectStatus status,
        string? description = null,
        string? blockedReason = null,
        DateTimeOffset? startDate = null,
        DateTimeOffset? completedDate = null,
        DateTimeOffset? dueDate = null,
        ProjectMoney? money = null,
        string? assignedTo = null,
        ProjectKind? kind = null,
        MaintenanceRequest? maintenance = null,
        string? vesselId = null
    ) =>
        McpToolCalls.AsCallerAsync(context, async principal =>
            McpToolResults.From(
                await logbookApi.CreateProjectAsync(
                    principal,
                    new CreateProjectCommand(
                        vesselId ?? Vessels.Nasha,
                        new ProjectRequest(
                            title,
                            description,
                            category,
                            priority,
                            status,
                            blockedReason,
                            startDate,
                            completedDate,
                            dueDate,
                            money,
                            assignedTo
                        )
                        {
                            Kind = kind,
                            Maintenance = maintenance,
                        }
                    ),
                    cancellationToken
                )
            )
        );

    [
        McpServerTool(
            Name = "update_task",
            ReadOnly = false,
            Destructive = false,
            Idempotent = true
        ),
        McpToolAccess(McpToolAreas.Connector, Role.Editor),
        Description(
            "WRITES: replaces a task's name, status, due date, assignee "
                + "and notes and returns it as JSON. ifMatch is the etag "
                + "read with the task (get_project); a stale one is "
                + "refused. Send every field, as the site's form does. "
                + "vesselId defaults to 'nasha'."
        )
    ]
    public Task<CallToolResult> UpdateTask(
        RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken,
        string projectId,
        string taskId,
        string name,
        ProjectTaskStatus status,
        string ifMatch,
        DateTimeOffset? dueDate = null,
        string? assignedTo = null,
        string? notes = null,
        string? vesselId = null
    ) =>
        McpToolCalls.AsCallerAsync(context, async principal =>
            McpToolResults.From(
                await logbookApi.UpdateTaskAsync(
                    principal,
                    new UpdateTaskCommand(
                        new TaskRef(
                            vesselId ?? Vessels.Nasha,
                            projectId,
                            taskId
                        ),
                        new ProjectTaskRequest(
                            name,
                            status,
                            dueDate,
                            assignedTo,
                            notes
                        ),
                        ifMatch
                    ),
                    cancellationToken
                )
            )
        );

    [
        McpServerTool(
            Name = "update_note",
            ReadOnly = false,
            Destructive = false,
            Idempotent = true
        ),
        McpToolAccess(McpToolAreas.Connector, Role.Editor),
        Description(
            "WRITES: replaces a note's text, cost and spent-on day "
                + "it as JSON; the last write wins. ifMatch is the etag "
                + "read with the note (list_project_notes); a stale one "
                + "is refused. A null cost clears it, and a null spentOn "
                + "clears the day (the cost counts on the day the note "
                + "was saved); spentOn needs a cost. The note's files, "
                + "photos and links are never touched: use "
                + "create_attachment, update_attachment and delete_attachment. vesselId "
                + "defaults to 'nasha'."
        )
    ]
    public Task<CallToolResult> UpdateNote(
        RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken,
        string projectId,
        string noteId,
        string text,
        string ifMatch,
        decimal? cost = null,
        DateTimeOffset? spentOn = null,
        string? vesselId = null
    ) =>
        McpToolCalls.AsCallerAsync(context, async principal =>
            McpToolResults.From(
                await logbookApi.UpdateNoteAsync(
                    principal,
                    new UpdateNoteCommand(
                        new NoteRef(
                            vesselId ?? Vessels.Nasha,
                            projectId,
                            noteId
                        ),
                        new ProjectNoteUpdateRequest(text)
                        {
                            Cost = cost,
                            SpentOn = spentOn,
                        },
                        ifMatch
                    ),
                    cancellationToken
                )
            )
        );

    [
        McpServerTool(
            Name = "update_project",
            ReadOnly = false,
            Destructive = false,
            Idempotent = true
        ),
        McpToolAccess(McpToolAreas.Connector, Role.Editor),
        Description(
            "WRITES: replaces a project's or job's fields (title, "
                + "category, priority, status, dates, money, assignee, "
                + "maintenance rules) and returns it as JSON. It can "
                + "change money, renewals and due dates. ifMatch is the "
                + "etag read with the project (get_project); a stale one "
                + "is refused. Send every field, as the site's form "
                + "does. vesselId defaults to 'nasha'."
        )
    ]
    public Task<CallToolResult> UpdateProject(
        RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken,
        string projectId,
        string title,
        string category,
        ProjectPriority priority,
        ProjectStatus status,
        string ifMatch,
        string? description = null,
        string? blockedReason = null,
        DateTimeOffset? startDate = null,
        DateTimeOffset? completedDate = null,
        DateTimeOffset? dueDate = null,
        ProjectMoney? money = null,
        string? assignedTo = null,
        ProjectKind? kind = null,
        MaintenanceRequest? maintenance = null,
        string? vesselId = null
    ) =>
        McpToolCalls.AsCallerAsync(context, async principal =>
            McpToolResults.From(
                await logbookApi.UpdateProjectAsync(
                    principal,
                    new UpdateProjectCommand(
                        new ProjectRef(vesselId ?? Vessels.Nasha, projectId),
                        new ProjectRequest(
                            title,
                            description,
                            category,
                            priority,
                            status,
                            blockedReason,
                            startDate,
                            completedDate,
                            dueDate,
                            money,
                            assignedTo
                        )
                        {
                            Kind = kind,
                            Maintenance = maintenance,
                        },
                        ifMatch
                    ),
                    cancellationToken
                )
            )
        );
}
