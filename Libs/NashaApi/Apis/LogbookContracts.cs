/*
 * Module Name
 *
 *      LogbookContracts.cs
 *
 * Abstract
 *
 *      The logbook API's routes, requests and responses (P1–P3, decision #37). NashaWeb publishes them as
 *      OpenAPI, and the site's TypeScript types are generated from that document (never hand-written).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;

using NashaLib;
using NashaLib.Domain.Logbook;

namespace NashaApi.Apis;

public static class LogbookRoutes
{
    public const string Settings = "vessels/{vesselId}/logbook/settings";

    public const string Dashboard = "vessels/{vesselId}/logbook/dashboard";

    public const string Projects = "vessels/{vesselId}/projects";

    public const string Project = "vessels/{vesselId}/projects/{projectId}";

    public const string Tasks = "vessels/{vesselId}/projects/{projectId}/tasks";

    public const string Task = "vessels/{vesselId}/projects/{projectId}/tasks/{taskId}";

    // Updates and deletes carry the ETag the caller read (RFC 9110 §13.1.1).
    public const string IfMatchHeader = "If-Match";
}

// Money is null unless the caller may read the Money area (decision #36), whatever is stored.
public sealed record ProjectResponse(
    string Id,
    string VesselId,
    string Title,
    string? Description,
    string Category,
    ProjectPriority Priority,
    ProjectStatus Status,
    string? BlockedReason,
    DateTimeOffset? StartDate,
    DateTimeOffset? CompletedDate,
    DateTimeOffset? DueDate,
    string? Notes,
    ProjectMoney? Money,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string Etag);

public sealed record ProjectTaskResponse(
    string Id,
    string ProjectId,
    string Name,
    ProjectTaskStatus Status,
    DateTimeOffset? DueDate,
    string? AssignedTo,
    string? Notes,
    DateTimeOffset UpdatedAt,
    string Etag);

public sealed record ProjectListResponse(IReadOnlyList<ProjectResponse> Projects);

public sealed record ProjectDetailResponse(ProjectResponse Project, IReadOnlyList<ProjectTaskResponse> Tasks);

// Used for create and for update; Money from a caller who can't edit the Money area is refused, not ignored.
public sealed record ProjectRequest(
    string Title,
    string? Description,
    string Category,
    ProjectPriority Priority,
    ProjectStatus Status,
    string? BlockedReason,
    DateTimeOffset? StartDate,
    DateTimeOffset? CompletedDate,
    DateTimeOffset? DueDate,
    string? Notes,
    ProjectMoney? Money);

public sealed record ProjectTaskRequest(
    string Name,
    ProjectTaskStatus Status,
    DateTimeOffset? DueDate,
    string? AssignedTo,
    string? Notes);

// Total counts every project in the panel; Projects holds at most LogbookLimits.DashboardPanelSize of them.
public sealed record DashboardPanelResponse(DashboardPanel Panel, int Total, IReadOnlyList<ProjectResponse> Projects);

public sealed record DashboardResponse(IReadOnlyList<DashboardPanelResponse> Panels);

// What the site needs to draw forms and hide what the caller can't do; the server checks again on every call.
public sealed record LogbookSettingsResponse(
    IReadOnlyList<string> Categories,
    IReadOnlyList<LogbookAssignee> Assignees,
    IReadOnlyList<ProjectStatus> ProjectStatuses,
    IReadOnlyList<ProjectPriority> Priorities,
    IReadOnlyList<ProjectTaskStatus> TaskStatuses,
    bool CanEdit,
    bool CanSeeMoney);

public sealed record ProjectRef(string VesselId, string ProjectId);

public sealed record TaskRef(string VesselId, string ProjectId, string TaskId);

public sealed record CreateProjectCommand(string VesselId, ProjectRequest Request);

public sealed record UpdateProjectCommand(ProjectRef Project, ProjectRequest Request, string IfMatch);

public sealed record DeleteProjectCommand(ProjectRef Project, string IfMatch);

public sealed record CreateTaskCommand(ProjectRef Project, ProjectTaskRequest Request);

public sealed record UpdateTaskCommand(TaskRef Task, ProjectTaskRequest Request, string IfMatch);

public sealed record DeleteTaskCommand(TaskRef Task, string IfMatch);
