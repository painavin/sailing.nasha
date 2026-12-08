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

    public const string Project = "vessels/{vesselId}/projects/{projectId}";

    public const string Tasks = "vessels/{vesselId}/projects/{projectId}/tasks";

    public const string Task = "vessels/{vesselId}/projects/{projectId}/tasks/{taskId}";

    public const string Notes = "vessels/{vesselId}/projects/{projectId}/notes";

    public const string Note = "vessels/{vesselId}/projects/{projectId}/notes/{noteId}";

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

// Slice 2 adds where to fetch the file; IsMoney attachments are left out for anyone who can't read the Money area.
public sealed record NoteAttachmentResponse(
    string Id,
    NoteAttachmentKind Kind,
    string FileName,
    string ContentType,
    long SizeBytes,
    bool IsMoney,
    NoteAttachmentStatus Status);

// AuthorName comes from LogbookOptions.Assignees by object id, else "Owner" or "Editor"; the object id isn't sent.
public sealed record ProjectNoteResponse(
    string Id,
    string ProjectId,
    string Text,
    DateTimeOffset RecordedAt,
    string AuthorName,
    IReadOnlyList<NoteAttachmentResponse> Attachments,
    DateTimeOffset UpdatedAt,
    string Etag);

// Newest first.
public sealed record ProjectNoteListResponse(IReadOnlyList<ProjectNoteResponse> Notes);

// LatestNotes holds at most LogbookLimits.NotesOnProjectDetail, newest first; NotesTotal counts them all.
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
    ProjectMoney? Money);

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

// The server sets RecordedAt and the author. Slice 1 refuses any attachments (400) until slice 2 can store them.
public sealed record ProjectNoteRequest(string Text, IReadOnlyList<NoteAttachmentRequest>? Attachments);

// Only the text can change; RecordedAt, the author and the attachments stay as they were.
public sealed record ProjectNoteUpdateRequest(string Text);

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
