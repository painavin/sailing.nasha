/*
 * Module Name
 *
 *      LogbookContracts.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 1
 *      docs/architecture/logbook/logbook.md section 5
 *      docs/architecture/logbook/logbook.md section 7
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *      docs/architecture/common/security.md section 1
 *      docs/architecture/people/people.md section 1
 *      docs/architecture/people/people.md section 3
 *      docs/architecture/logbook/logbook.md section 6
 *      docs/architecture/logbook/photos-and-attachments.md section 3
 *      docs/architecture/tracking/gps-fix-privacy.md section 1
 *      docs/architecture/logbook/logbook.md section 4
 *      docs/architecture/common/time-and-dates.md section 1
 *
 * Abstract
 *
 *      The logbook API's routes, requests and responses. NashaWeb publishes
 *      them as OpenAPI, and the site's TypeScript types are generated from that
 *      document (never hand-written).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using NashaLib.Logbook;

namespace NashaApi.Apis;

public static class LogbookRoutes
{
    public const string Settings = "vessels/{vesselId}/logbook/settings";

    public const string Dashboard = "vessels/{vesselId}/logbook/dashboard";

    // GET with `q`: search over projects, tasks and notes.
    public const string Search = "vessels/{vesselId}/logbook/search";

    public const string QueryParameter = "q";

    public const string Projects = "vessels/{vesselId}/projects";

    // The query-string names of GET Projects.
    public const string SectionParameter = "section";

    public const string CursorParameter = "cursor";

    public const string LimitParameter = "limit";

    public const string ViewParameter = "view";

    // Project (the default) or Maintenance; on the projects list, the
    // dashboard and the search. Series is the projects list's alone.
    public const string KindParameter = "kind";

    public const string SeriesParameter = "series";

    public const string Project = "vessels/{vesselId}/projects/{projectId}";

    public const string Tasks = "vessels/{vesselId}/projects/{projectId}/tasks";

    public const string Task =
        "vessels/{vesselId}/projects/{projectId}/tasks/{taskId}";

    public const string Notes = "vessels/{vesselId}/projects/{projectId}/notes";

    public const string Note =
        "vessels/{vesselId}/projects/{projectId}/notes/{noteId}";

    // Files, photos and links: POST adds one (a file asks for an upload slot),
    // GET gives the address to read it, PUT changes a caption or a title,
    // DELETE removes it.
    public const string Attachments =
        "vessels/{vesselId}/projects/{projectId}/notes/{noteId}/attachments";

    public const string Attachment =
        "vessels/{vesselId}/projects/{projectId}/notes/{noteId}/attachments/{attachmentId}";

    // POST after the browser has uploaded: the server checks the file and marks
    // it Ready.
    public const string AttachmentComplete =
        "vessels/{vesselId}/projects/{projectId}/notes/{noteId}/attachments/{attachmentId}/complete";

    // POST for a fresh upload link for a file still Pending (the first one
    // expired).
    public const string AttachmentUpload =
        "vessels/{vesselId}/projects/{projectId}/notes/{noteId}/attachments/{attachmentId}/upload";

    // Updates and deletes carry the ETag the caller read (RFC 9110 §13.1.1).
    public const string IfMatchHeader = "If-Match";
}

// Money is null unless the caller may read the Money area, whatever is stored.
// Money.Spent is the sum of the project's notes' costs, computed on read, null
// when no note has a cost; it is never an input. AssignedTo is an opaque person
// key and AssignedToName "Former member" once they leave, as for tasks.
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
    string Etag
)
{
    // Present (true) only when the owner has left; the name is still theirs.
    public bool? AssignedToFormer { get; init; }

    public ProjectKind Kind { get; init; } = ProjectKind.Project;

    // Only for a Maintenance project.
    public MaintenanceResponse? Maintenance { get; init; }
}

// A job's repeat rule and readings. Overdue, DueSoon and CurrentReading are
// worked out on read and never accepted; CurrentReading is the meter's reading
// now, or null.
public sealed record MaintenanceResponse(string SeriesId)
{
    public int? RepeatDays { get; init; }

    public int? RemindDays { get; init; }

    // The id of a counter series of Readings.
    public string? MeterId { get; init; }

    public decimal? RepeatUsage { get; init; }

    public decimal? RemindUsage { get; init; }

    public decimal? DueReading { get; init; }

    public decimal? DoneReading { get; init; }

    public bool Renewal { get; init; }

    public bool Overdue { get; init; }

    public bool DueSoon { get; init; }

    public decimal? CurrentReading { get; init; }
}

// The repeat rule and readings a request may carry; the series id and the
// computed fields are the server's.
public sealed record MaintenanceRequest
{
    public int? RepeatDays { get; init; }

    public int? RemindDays { get; init; }

    // The id of a counter series of Readings.
    public string? MeterId { get; init; }

    public decimal? RepeatUsage { get; init; }

    public decimal? RemindUsage { get; init; }

    public decimal? DueReading { get; init; }

    public decimal? DoneReading { get; init; }

    public bool Renewal { get; init; }

    // Only when a renewal is being completed: the new due date as sent, or
    // that it is not renewing (no next job). Never stored.
    public DateTimeOffset? RenewedTo { get; init; }

    public bool NotRenewing { get; init; }
}

// AssignedTo is an opaque person key, never an object id; AssignedToName is
// "Former member" once they leave.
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
    string Etag
)
{
    // Present (true) only when the assignee has left.
    public bool? AssignedToFormer { get; init; }
}

// Enough of a task for the projects page's "Tasks for" filter; the full task is
// in the project detail.
public sealed record ProjectTaskSummaryResponse(
    string Id,
    string Name,
    ProjectTaskStatus Status,
    string? AssignedTo,
    string? AssignedToName,
    DateTimeOffset? DueDate
)
{
    // Present (true) only when the assignee has left.
    public bool? AssignedToFormer { get; init; }
}

// One request draws the projects page. Tasks holds at most
// LogbookLimits.TasksOnProjectList; TasksTotal counts them all. The counts
// cover only what the caller may see (money attachments are left out below
// Editor).
public sealed record ProjectListItemResponse(
    ProjectResponse Project,
    IReadOnlyList<ProjectTaskSummaryResponse> Tasks,
    int TasksTotal,
    int NoteCount,
    int PhotoCount,
    int DocumentCount
);

// One section of the projects page. Total counts every project in the section;
// Items holds a page of them. NextCursor is opaque: send it back as `cursor`
// with `section` for the next page, or null when there is none.
public sealed record ProjectSectionResponse(
    ProjectSection Section,
    IReadOnlyList<ProjectListItemResponse> Items,
    int Total,
    string? NextCursor
);

// The one list pane a tile or the Show select picks: a page of the view's
// projects with the view's exact Total. NextCursor is opaque: send it back as
// `cursor` with the same `view`, or null when there is none.
public sealed record ProjectPaneResponse(
    ProjectView View,
    IReadOnlyList<ProjectListItemResponse> Items,
    int Total,
    string? NextCursor
);

// With `view`: Pane is set and Sections is empty. Otherwise Pane is null and
// Sections holds every section in ProjectSection order, or just the one asked
// for (each project is in exactly one section).
public sealed record ProjectListResponse(
    IReadOnlyList<ProjectSectionResponse> Sections,
    ProjectPaneResponse? Pane = null
);

// Section, view, cursor and limit are the raw query strings, parsed by
// LogbookApi so both hosts answer a bad one the same way.
public sealed record ListProjectsQuery(string VesselId)
{
    public string? Section { get; init; }

    public string? View { get; init; }

    public string? Cursor { get; init; }

    public string? Limit { get; init; }

    // Project (the default) or Maintenance, and the id of one repeating
    // series; raw strings, parsed by LogbookApi.
    public string? Kind { get; init; }

    public string? Series { get; init; }
}

// One project that matched, drawn as the projects list draws it (Money null
// below Editor). MatchedIn names the parts where a word was found (the
// project's own text, a task, a note), never the text itself.
public sealed record LogbookSearchResultResponse(
    ProjectListItemResponse Item,
    IReadOnlyList<LogbookSearchSource> MatchedIn
);

// Every matching project, latest update first. Total counts all matches;
// Results holds at most the ceiling of them, and Truncated says the ceiling cut
// the list.
public sealed record LogbookSearchResponse(
    IReadOnlyList<LogbookSearchResultResponse> Results,
    int Total,
    bool Truncated
);

// Q is the raw query string, parsed by LogbookApi so both hosts answer a bad
// one the same way.
public sealed record SearchLogbookQuery(string VesselId, string? Q)
{
    // Project (the default) or Maintenance, a raw string.
    public string? Kind { get; init; }
}

// IsMoney attachments are left out for anyone who can't read the Money area. A
// file is read through its own route.
public sealed record NoteAttachmentResponse(
    string Id,
    NoteAttachmentKind Kind,
    string FileName,
    string ContentType,
    long SizeBytes,
    bool IsMoney,
    NoteAttachmentStatus Status
)
{
    // Links only: an https address that is never fetched; Title is optional,
    // VideoId is set for Kind YouTube.
    public string? Url { get; init; }

    public string? Title { get; init; }

    public string? VideoId { get; init; }

    // Files only. Capture (when and where a photo was taken) is sent to Owner
    // and Editors only: null for everyone else, whatever is stored.
    public string? Caption { get; init; }

    public AttachmentCapture? Capture { get; init; }
}

// AuthorName is the author display name, else "Owner" or "Editor"; the object
// id isn't sent.
public sealed record ProjectNoteResponse(
    string Id,
    string ProjectId,
    string Text,
    DateTimeOffset RecordedAt,
    string AuthorName,
    IReadOnlyList<NoteAttachmentResponse> Attachments,
    DateTimeOffset UpdatedAt,
    string Etag
)
{
    // Null for anyone who can't read the Money area, and when the note has no
    // cost.
    public decimal? Cost { get; init; }

    // Present (true) only when the author has left; AuthorName is still theirs.
    public bool? AuthorFormer { get; init; }
}

// Newest first.
public sealed record ProjectNoteListResponse(
    IReadOnlyList<ProjectNoteResponse> Notes
);

// LatestNotes holds at most the LatestNotes setting, newest first; NotesTotal
// counts them all.
public sealed record ProjectMoneyResponse(
    decimal? Budget,
    decimal? Spent,
    string Currency
);

public sealed record ProjectDetailResponse(
    ProjectResponse Project,
    IReadOnlyList<ProjectTaskResponse> Tasks,
    IReadOnlyList<ProjectNoteResponse> LatestNotes,
    int NotesTotal
);

// Used for create and for update; Money from a caller who can't edit the Money
// area is refused, not ignored.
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
    string? AssignedTo = null
)
{
    // Create only: Project when absent. A change on update is a 400.
    public ProjectKind? Kind { get; init; }

    // Only for a Maintenance project.
    public MaintenanceRequest? Maintenance { get; init; }
}

// AssignedTo is a person key from the settings' assignees, or empty for no one.
public sealed record ProjectTaskRequest(
    string Name,
    ProjectTaskStatus Status,
    DateTimeOffset? DueDate,
    string? AssignedTo,
    string? Notes
);

// Slice 2 uploads the file; IsMoney from someone who can't edit the Money area
// is refused (400).
public sealed record NoteAttachmentRequest(
    NoteAttachmentKind Kind,
    string FileName,
    string ContentType,
    long SizeBytes,
    bool IsMoney
);

// One attachment to add. A file (Photo or Document): the browser has already
// shrunk and re-encoded a photo; Capture is refused (400) from a caller who
// can't see it. A link (Kind Link; the server decides Link or YouTube): Url
// and optional Title only, and any file field is refused (400).
public sealed record UploadAttachmentRequest(
    NoteAttachmentKind Kind,
    string? FileName = null,
    string? ContentType = null,
    long SizeBytes = 0,
    bool IsMoney = false
)
{
    public string? Caption { get; init; }

    public AttachmentCapture? Capture { get; init; }

    public string? Url { get; init; }

    public string? Title { get; init; }
}

// The caption of a file or the title of a link; null leaves it as it is, an
// empty text clears it. A file takes Caption only, a link Title only.
public sealed record UpdateAttachmentRequest
{
    public string? Caption { get; init; }

    public string? Title { get; init; }
}

// Send the bytes to Url with Method and Headers until ExpiresAt, then call
// complete. The link works for this one file only and can only write. With
// BlockUpload (Azure), stage blocks of BlockSizeBytes and commit them;
// otherwise one PUT of the whole file.
public sealed record UploadGrantResponse(
    string Url,
    string Method,
    DateTimeOffset ExpiresAt,
    IReadOnlyDictionary<string, string> Headers,
    bool BlockUpload,
    int BlockSizeBytes
);

// The new attachment and the note's new etag. A file is Pending and Upload says
// where to send it; a link is Ready at once and Upload is null.
public sealed record UploadAttachmentResponse(
    NoteAttachmentResponse Attachment,
    UploadGrantResponse? Upload,
    string NoteEtag
);

// A read-only address for one Ready attachment, good until ExpiresAt; the
// answer is served `Cache-Control: private, no-store`. A link answers with its
// own address and a null ExpiresAt.
public sealed record AttachmentReadResponse(
    string Url,
    DateTimeOffset? ExpiresAt
);

// The server sets RecordedAt and the author. File attachments are refused (400)
// here: files and links go through the attachment route. Cost
// is optional, not negative, in the project's currency; a caller who can't edit
// the Money area is refused (400).
public sealed record ProjectNoteRequest(
    string Text,
    IReadOnlyList<NoteAttachmentRequest>? Attachments
)
{
    public decimal? Cost { get; init; }

    // True when attachments are added right after this call; lets the text
    // be blank.
    public bool FilesFollow { get; init; }
}

// The text and the cost can change (null cost clears it, logbook section 5);
// RecordedAt, the author and the attachments stay as they were.
public sealed record ProjectNoteUpdateRequest(string Text)
{
    public decimal? Cost { get; init; }
}

// Total counts every project in the panel; Projects holds at most
// LogbookLimits.DashboardPanelSize of them.
public sealed record DashboardPanelResponse(
    DashboardPanel Panel,
    int Total,
    IReadOnlyList<ProjectResponse> Projects
);

// The money card, one entry per currency (security section 1: Money readers
// only). Budget, Spent and ProjectCount count only open projects with a budget
// above 0; SpentWithoutBudget is what the other open projects' notes cost. The
// Completed fields are the same three figures over Complete projects.
// Cancelled projects are in neither.
public sealed record DashboardMoneyResponse(
    string Currency,
    decimal Budget,
    decimal Spent,
    int ProjectCount,
    decimal SpentWithoutBudget
)
{
    public decimal CompletedBudget { get; init; }

    public decimal CompletedSpent { get; init; }

    public int CompletedProjectCount { get; init; }

    public decimal CompletedSpentWithoutBudget { get; init; }
}

// Every panel, in DashboardPanel order. OverdueTaskCount counts the tasks (the
// OverdueTasks panel counts their projects). Money is null for anyone who can't
// read the Money area.
public sealed record DashboardResponse(
    IReadOnlyList<DashboardPanelResponse> Panels,
    int OverdueTaskCount,
    IReadOnlyList<DashboardMoneyResponse>? Money
)
{
    // The next three open renewals by due date, whatever the kind asked for.
    public IReadOnlyList<ProjectResponse> NextRenewals { get; init; } = [];
}

// Someone tasks can be assigned to: Key is the opaque person key tasks carry,
// Name their display name.
public sealed record LogbookAssigneeResponse(string Key, string Name);

// The upload limits the browser shrinks and checks against before it sends
// (Nasha:Media settings); the server enforces them again.
public sealed record MediaLimitsResponse(
    long MaxPhotoBytes,
    long MaxPdfBytes,
    int PhotoLongEdgePx
);

// What the site needs to draw forms and hide what the caller can't do; the
// server checks again on every call. Assignees are everyone holding an
// assignable role, sorted by name. BoatTimeZone is an IANA id: the site shows
// every date in it. CurrentAssignee is the caller as an assignee (key and
// name), or null when they aren't assignable; forms start on them.
public sealed record LogbookSettingsResponse(
    IReadOnlyList<string> Categories,
    IReadOnlyList<LogbookAssigneeResponse> Assignees,
    IReadOnlyList<ProjectStatus> ProjectStatuses,
    IReadOnlyList<ProjectPriority> Priorities,
    IReadOnlyList<ProjectTaskStatus> TaskStatuses,
    bool CanEdit,
    bool CanSeeMoney,
    string BoatTimeZone,
    MediaLimitsResponse Media,
    LogbookAssigneeResponse? CurrentAssignee = null
)
{
    // The default of a job's "remind me before" days.
    public int MaintenanceRemindDays { get; init; } = 14;
}

public sealed record ProjectRef(string VesselId, string ProjectId);

public sealed record TaskRef(string VesselId, string ProjectId, string TaskId);

public sealed record NoteRef(string VesselId, string ProjectId, string NoteId);

public sealed record CreateProjectCommand(
    string VesselId,
    ProjectRequest Request
);

public sealed record UpdateProjectCommand(
    ProjectRef Project,
    ProjectRequest Request,
    string IfMatch
);

public sealed record DeleteProjectCommand(ProjectRef Project, string IfMatch);

public sealed record CreateTaskCommand(
    ProjectRef Project,
    ProjectTaskRequest Request
);

public sealed record UpdateTaskCommand(
    TaskRef Task,
    ProjectTaskRequest Request,
    string IfMatch
);

public sealed record DeleteTaskCommand(TaskRef Task, string IfMatch);

public sealed record CreateNoteCommand(
    ProjectRef Project,
    ProjectNoteRequest Request
);

public sealed record UpdateNoteCommand(
    NoteRef Note,
    ProjectNoteUpdateRequest Request,
    string IfMatch
);

public sealed record DeleteNoteCommand(NoteRef Note, string IfMatch);

public sealed record AttachmentRef(
    string VesselId,
    string ProjectId,
    string NoteId,
    string AttachmentId
)
{
    public NoteRef Note => new(VesselId, ProjectId, NoteId);
}

public sealed record UploadAttachmentCommand(
    NoteRef Note,
    UploadAttachmentRequest Request
);

public sealed record UpdateAttachmentCommand(
    AttachmentRef Target,
    UpdateAttachmentRequest Request
);
