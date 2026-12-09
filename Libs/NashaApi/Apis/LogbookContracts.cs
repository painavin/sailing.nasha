/*
 * Module Name
 *
 *      LogbookContracts.cs
 *
 * Abstract
 *
 *      The logbook API's routes, requests and responses (P1–P3, decisions #37 and #40). NashaWeb publishes them as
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

    // The query-string names of GET Projects.
    public const string SectionParameter = "section";

    public const string CursorParameter = "cursor";

    public const string LimitParameter = "limit";

    public const string ViewParameter = "view";

    public const string Project = "vessels/{vesselId}/projects/{projectId}";

    public const string Tasks = "vessels/{vesselId}/projects/{projectId}/tasks";

    public const string Task = "vessels/{vesselId}/projects/{projectId}/tasks/{taskId}";

    public const string Notes = "vessels/{vesselId}/projects/{projectId}/notes";

    public const string Note = "vessels/{vesselId}/projects/{projectId}/notes/{noteId}";

    // Updates and deletes carry the ETag the caller read (RFC 9110 §13.1.1).
    public const string IfMatchHeader = "If-Match";
}

// Money is null unless the caller may read the Money area (decision #36), whatever is stored. Money.Spent is the sum of the
// project's notes' costs, computed on read, null when no note has a cost (decision #52); it is never an input.
// AssignedTo is an opaque person key and AssignedToName "Former member" once they leave, as for tasks (decision #49).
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
    ProjectMoneyResponse? Money,
    string? AssignedTo,
    string? AssignedToName,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string Etag);

// AssignedTo is an opaque person key (decision #43), never an object id; AssignedToName is "Former member" once they leave.
public sealed record ProjectTaskResponse(
    string Id,
    string ProjectId,
    string Name,
    ProjectTaskStatus Status,
    DateTimeOffset? DueDate,
    string? AssignedTo,
    string? AssignedToName,
    string? Notes,
    DateTimeOffset UpdatedAt,
    string Etag);

// Enough of a task for the projects page's "Tasks for" filter; the full task is in the project detail.
public sealed record ProjectTaskSummaryResponse(
    string Id,
    string Name,
    ProjectTaskStatus Status,
    string? AssignedTo,
    string? AssignedToName,
    DateTimeOffset? DueDate);

// One request draws the projects page. Tasks holds at most LogbookLimits.TasksOnProjectList; TasksTotal counts them all.
// The counts cover only what the caller may see (money attachments are left out below Editor).
public sealed record ProjectListItemResponse(
    ProjectResponse Project,
    IReadOnlyList<ProjectTaskSummaryResponse> Tasks,
    int TasksTotal,
    int NoteCount,
    int PhotoCount,
    int DocumentCount);

// One section of the projects page (decision #44). Total counts every project in the section; Items holds a page of them.
// NextCursor is opaque: send it back as `cursor` with `section` for the next page, or null when there is none.
public sealed record ProjectSectionResponse(
    ProjectSection Section,
    IReadOnlyList<ProjectListItemResponse> Items,
    int Total,
    string? NextCursor);

// The one list pane a tile or the Show select picks (decision #46): a page of the view's projects with the view's exact
// Total. NextCursor is opaque: send it back as `cursor` with the same `view`, or null when there is none.
public sealed record ProjectPaneResponse(
    ProjectView View,
    IReadOnlyList<ProjectListItemResponse> Items,
    int Total,
    string? NextCursor);

// With `view`: Pane is set and Sections is empty. Otherwise Pane is null and Sections holds every section in ProjectSection
// order, or just the one asked for (each project is in exactly one section).
public sealed record ProjectListResponse(IReadOnlyList<ProjectSectionResponse> Sections, ProjectPaneResponse? Pane = null);

// Section, view, cursor and limit are the raw query strings, parsed by LogbookApi so both hosts answer a bad one the same way.
public sealed record ListProjectsQuery(string VesselId)
{
    public string? Section { get; init; }

    public string? View { get; init; }

    public string? Cursor { get; init; }

    public string? Limit { get; init; }
}

// Slice 2 adds where to fetch the file; IsMoney attachments are left out for anyone who can't read the Money area.
public sealed record NoteAttachmentResponse(
    string Id,
    NoteAttachmentKind Kind,
    string FileName,
    string ContentType,
    long SizeBytes,
    bool IsMoney,
    NoteAttachmentStatus Status)
{
    // Links only (decision #57): an https address that is never fetched; Title is optional, VideoId is set for Kind YouTube.
    public string? Url { get; init; }

    public string? Title { get; init; }

    public string? VideoId { get; init; }
}

// AuthorName is the author display name (decision #43), else "Owner" or "Editor"; the object id isn't sent.
public sealed record ProjectNoteResponse(
    string Id,
    string ProjectId,
    string Text,
    DateTimeOffset RecordedAt,
    string AuthorName,
    IReadOnlyList<NoteAttachmentResponse> Attachments,
    DateTimeOffset UpdatedAt,
    string Etag)
{
    // Null for anyone who can't read the Money area (decision #36), and when the note has no cost (decision #52).
    public decimal? Cost { get; init; }
}

// Newest first.
public sealed record ProjectNoteListResponse(IReadOnlyList<ProjectNoteResponse> Notes);

// LatestNotes holds at most LogbookLimits.NotesOnProjectDetail, newest first; NotesTotal counts them all.
public sealed record ProjectMoneyResponse(decimal? Budget, decimal? Spent, string Currency);

public sealed record ProjectDetailResponse(
    ProjectResponse Project,
    IReadOnlyList<ProjectTaskResponse> Tasks,
    IReadOnlyList<ProjectNoteResponse> LatestNotes,
    int NotesTotal);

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
    ProjectMoney? Money,
    string? AssignedTo = null);

// AssignedTo is a person key from the settings' assignees, or empty for no one (decision #43).
public sealed record ProjectTaskRequest(
    string Name,
    ProjectTaskStatus Status,
    DateTimeOffset? DueDate,
    string? AssignedTo,
    string? Notes);

// Slice 2 uploads the file; IsMoney from someone who can't edit the Money area is refused (400).
public sealed record NoteAttachmentRequest(
    NoteAttachmentKind Kind,
    string FileName,
    string ContentType,
    long SizeBytes,
    bool IsMoney);

// A link on a note (decision #57): the server sets the id, the kind (Link or YouTube) and the video id.
public sealed record NoteLinkRequest(string Url, string? Title);

// The server sets RecordedAt and the author. File attachments are refused (400) until the upload job; Links are accepted.
// Cost is optional, not negative, in the project's currency; a caller who can't edit the Money area is refused (400).
public sealed record ProjectNoteRequest(string Text, IReadOnlyList<NoteAttachmentRequest>? Attachments)
{
    public decimal? Cost { get; init; }

    public IReadOnlyList<NoteLinkRequest>? Links { get; init; }
}

// The text, the cost and the links can change (null cost clears it, decision #52; null Links leaves the links alone, an empty list removes them);
// RecordedAt, the author and the file attachments stay as they were.
public sealed record ProjectNoteUpdateRequest(string Text)
{
    public decimal? Cost { get; init; }

    public IReadOnlyList<NoteLinkRequest>? Links { get; init; }
}

// Total counts every project in the panel; Projects holds at most LogbookLimits.DashboardPanelSize of them.
public sealed record DashboardPanelResponse(DashboardPanel Panel, int Total, IReadOnlyList<ProjectResponse> Projects);

// Prototype D's money tile, over open projects, one entry per currency (decision #36: Money readers only).
public sealed record DashboardMoneyResponse(string Currency, decimal Budget, decimal Spent, int ProjectCount);

// Every panel, in DashboardPanel order. OverdueTaskCount counts the tasks (the OverdueTasks panel counts their projects).
// Money is null for anyone who can't read the Money area.
public sealed record DashboardResponse(
    IReadOnlyList<DashboardPanelResponse> Panels,
    int OverdueTaskCount,
    IReadOnlyList<DashboardMoneyResponse>? Money);

// Someone tasks can be assigned to: Key is the opaque person key tasks carry, Name their display name (decision #43).
public sealed record LogbookAssigneeResponse(string Key, string Name);

// What the site needs to draw forms and hide what the caller can't do; the server checks again on every call.
// Assignees are everyone holding an assignable role, sorted by name. BoatTimeZone is an IANA id: the site shows every date in it (Q3).
// CurrentAssignee is the caller as an assignee (key and name), or null when they aren't assignable; forms start on them.
public sealed record LogbookSettingsResponse(
    IReadOnlyList<string> Categories,
    IReadOnlyList<LogbookAssigneeResponse> Assignees,
    IReadOnlyList<ProjectStatus> ProjectStatuses,
    IReadOnlyList<ProjectPriority> Priorities,
    IReadOnlyList<ProjectTaskStatus> TaskStatuses,
    bool CanEdit,
    bool CanSeeMoney,
    string BoatTimeZone,
    LogbookAssigneeResponse? CurrentAssignee = null);

public sealed record ProjectRef(string VesselId, string ProjectId);

public sealed record TaskRef(string VesselId, string ProjectId, string TaskId);

public sealed record NoteRef(string VesselId, string ProjectId, string NoteId);

public sealed record CreateProjectCommand(string VesselId, ProjectRequest Request);

public sealed record UpdateProjectCommand(ProjectRef Project, ProjectRequest Request, string IfMatch);

public sealed record DeleteProjectCommand(ProjectRef Project, string IfMatch);

public sealed record CreateTaskCommand(ProjectRef Project, ProjectTaskRequest Request);

public sealed record UpdateTaskCommand(TaskRef Task, ProjectTaskRequest Request, string IfMatch);

public sealed record DeleteTaskCommand(TaskRef Task, string IfMatch);

public sealed record CreateNoteCommand(ProjectRef Project, ProjectNoteRequest Request);

public sealed record UpdateNoteCommand(NoteRef Note, ProjectNoteUpdateRequest Request, string IfMatch);

public sealed record DeleteNoteCommand(NoteRef Note, string IfMatch);
