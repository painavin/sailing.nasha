/*
 * Module Name
 *
 *      Projects.cs
 *
 * Abstract
 *
 *      Projects, tasks and project notes (docs/architecture/logbook/logbook.md sections 1 and 5): the records the logbook API, the stores and
 *      the site share.
 *      Limits are named here; their values are documented in docs/architecture/logbook/logbook.md section 9 only.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

using NashaLib.Common;
using NashaLib.Settings;

namespace NashaLib.Logbook;

// docs/architecture/logbook/logbook.md section 1's statuses, in the order a project moves through them. Names, not numbers, on the wire; the gap at 3 is the retired
// Testing (docs/architecture/logbook/logbook.md section 6); the stored names InProgress and Testing are no longer read.
[JsonConverter(typeof(JsonStringEnumConverter<ProjectStatus>))]
public enum ProjectStatus
{
    Planned = 0,
    Active = 1,
    // Waiting on something (parts, a rigger, weather); BlockedReason says what (docs/architecture/logbook/logbook.md section 1).
    Blocked = 2,
    Complete = 4,
    Cancelled = 5,
}

[JsonConverter(typeof(JsonStringEnumConverter<ProjectPriority>))]
public enum ProjectPriority
{
    Low = 0,
    Normal = 1,
    High = 2,
}

[JsonConverter(typeof(JsonStringEnumConverter<ProjectTaskStatus>))]
public enum ProjectTaskStatus
{
    ToDo = 0,
    InProgress = 1,
    Blocked = 2,
    Done = 3,
}

// Actors are External ID object ids, never names or emails (docs/architecture/common/security.md section 1).
public sealed record AuditStamp(string CreatedBy, DateTimeOffset CreatedAt, string UpdatedBy, DateTimeOffset UpdatedAt);

// Money area (docs/architecture/common/security.md section 1): only Editor and Owner ever see these values. What was spent is not stored: the response's
// `money.spent` is the sum of the notes' costs (docs/architecture/logbook/logbook.md section 5), and a leftover `actualCost` property in a stored document is ignored.
public sealed record ProjectMoney(decimal? Budget, string Currency = ProjectMoney.DefaultCurrency)
{
    public const string DefaultCurrency = "USD";
}

public sealed record Project(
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
    AuditStamp Stamp)
{
    // The project's owner as an object id, like a task's (docs/architecture/people/people.md section 1); null in older documents and for no one.
    public string? AssignedTo { get; init; }
}

// AssignedTo is an assignee key from LogbookOptions (docs/architecture/logbook/logbook.md section 1), never a person's name or email.
public sealed record ProjectTask(
    string Id,
    string VesselId,
    string ProjectId,
    string Name,
    ProjectTaskStatus Status,
    DateTimeOffset? DueDate,
    string? AssignedTo,
    string? Notes,
    AuditStamp Stamp);

[JsonConverter(typeof(JsonStringEnumConverter<NoteAttachmentKind>))]
public enum NoteAttachmentKind
{
    Photo = 0,
    // A PDF: a receipt, an invoice, a manual.
    Document = 1,

    // A link or a YouTube link: no blob, size or content type; Url is the content (docs/architecture/logbook/photos-and-attachments.md section 3). The server picks the kind.
    Link = 2,
    YouTube = 3,
}

// Pending from the upload request until the server has checked the stored file (docs/architecture/logbook/photos-and-attachments.md section 1); only Ready files are served.
[JsonConverter(typeof(JsonStringEnumConverter<NoteAttachmentStatus>))]
public enum NoteAttachmentStatus
{
    Pending = 0,
    Ready = 1,
}

// IsMoney puts a receipt or invoice in the Money area (docs/architecture/logbook/logbook.md section 5); every other attachment is Logbook.
public sealed record NoteAttachment(
    string Id,
    NoteAttachmentKind Kind,
    string FileName,
    string ContentType,
    long SizeBytes,
    bool IsMoney,
    NoteAttachmentStatus Status)
{
    // Links only (docs/architecture/logbook/photos-and-attachments.md section 3): https, never fetched. Files have FileName, ContentType and SizeBytes instead, a link has "", "" and 0.
    public string? Url { get; init; }

    public string? Title { get; init; }

    // YouTube only: the 11-character video id.
    public string? VideoId { get; init; }

    // Files only (docs/architecture/logbook/photos-and-attachments.md section 1). Capture is Owner and Editor eyes only: LogbookApi leaves it out of every other response.
    public string? Caption { get; init; }

    public AttachmentCapture? Capture { get; init; }

    // Files only: when the upload slot was issued, so a Pending file nobody completed can be cleaned (`logbook clean-pending`).
    public DateTimeOffset? RequestedAt { get; init; }
}

// Where and when a photo was taken, as the browser read it before stripping the photo's metadata (docs/architecture/logbook/photos-and-attachments.md sections 5 and 1).
public sealed record AttachmentCapture(DateTimeOffset? CapturedAt, double? Latitude, double? Longitude);

// One dated entry in a project's log (docs/architecture/logbook/logbook.md sections 1 and 5). RecordedAt is set by the server at creation and never
// changes; Stamp.CreatedBy is the author's object id, and AuthorRole (Editor or Owner) names them when no assignee matches.
public sealed record ProjectNote(
    string Id,
    string VesselId,
    string ProjectId,
    string Text,
    DateTimeOffset RecordedAt,
    IReadOnlyList<NoteAttachment> Attachments,
    [property: JsonConverter(typeof(JsonStringEnumConverter<Role>))] Role AuthorRole,
    AuditStamp Stamp)
{
    // The cost of what the entry records, in the project's currency; null for none, and absent in older notes (docs/architecture/logbook/logbook.md section 5).
    public decimal? Cost { get; init; }
}

public static class LogbookLimits
{
    [FixedLimit(FixedLimitArea.Logbook, "Longest project title", "characters")]
    public const int MaxTitleLength = 200;

    [FixedLimit(FixedLimitArea.Logbook, "Longest project description", "characters")]
    public const int MaxDescriptionLength = 4000;

    [FixedLimit(FixedLimitArea.Logbook, "Longest task notes", "characters")]
    public const int MaxTaskNotesLength = 4000;

    [FixedLimit(FixedLimitArea.Logbook, "Longest blocked reason", "characters")]
    public const int MaxBlockedReasonLength = 500;

    [FixedLimit(FixedLimitArea.Logbook, "Longest task name", "characters")]
    public const int MaxTaskNameLength = 200;

    [FixedLimit(FixedLimitArea.Logbook, "Most tasks one project can hold", "tasks")]
    public const int MaxTasksPerProject = 100;

    [FixedLimit(FixedLimitArea.Logbook, "Longest note text", "characters")]
    public const int MaxNoteTextLength = 4000;

    // GET notes isn't paged, so this also bounds that response.
    [FixedLimit(FixedLimitArea.Logbook, "Most notes one project can hold", "notes")]
    public const int MaxNotesPerProject = 500;

    // The project detail response carries this many of the newest notes, plus the total.
    public const int NotesOnProjectDetail = LogbookOptions.DefaultLatestNotes;

    // Each project list item carries this many task summaries, plus the total; every task today.
    public const int TasksOnProjectList = MaxTasksPerProject;

    // Files and links together (docs/architecture/logbook/photos-and-attachments.md section 1); the values and their reasons are in docs/architecture/logbook/logbook.md section 9.
    [FixedLimit(FixedLimitArea.Logbook, "Most files and links one note can hold", "attachments")]
    public const int MaxAttachmentsPerNote = 1000;

    [FixedLimit(FixedLimitArea.Logbook, "Longest attachment caption", "characters")]
    public const int MaxCaptionLength = 300;

    [FixedLimit(FixedLimitArea.Logbook, "Longest attachment file name", "characters")]
    public const int MaxFileNameLength = 255;

    // Defaults and range ends of the two upload-size settings (Nasha:Media, MediaOptions); the browser shrinks photos, the server does no image processing (docs/architecture/logbook/photos-and-attachments.md section 1).
    public const int DefaultMaxPhotoBytes = 1_000_000;

    public const int MinMaxPhotoBytes = 200_000;

    public const int CeilingMaxPhotoBytes = 5_000_000;

    public const int DefaultMaxPdfMiB = 50;

    public const int MinMaxPdfMiB = 5;

    public const int CeilingMaxPdfMiB = 200;

    // The photo long edge setting: the top rung of the browser's shrink ladder (served to the browser, not checked by the server).
    public const int DefaultPhotoLongEdgePx = 2048;

    public const int MinPhotoLongEdgePx = 1024;

    public const int CeilingPhotoLongEdgePx = 4096;

    // Estimated stored size of one attachment apart from its text, and the budget for a note's attachments, so a note stays under Cosmos's 2 MB item limit.
    [FixedLimit(FixedLimitArea.Logbook, "Stored size assumed for one attachment apart from its text", "bytes")]
    public const int AttachmentOverheadBytes = 512;

    [FixedLimit(FixedLimitArea.Logbook, "Estimated stored size allowed for one note's attachments, so a note stays under the database item limit", "bytes")]
    public const int MaxAttachmentsDocumentBytes = 1_800_000;

    [FixedLimit(FixedLimitArea.Logbook, "Longest web address in a note link", "characters")]
    public const int MaxLinkUrlLength = 2048;

    [FixedLimit(FixedLimitArea.Logbook, "Longest note link title", "characters")]
    public const int MaxLinkTitleLength = 120;

    // The largest any upload can be whatever the setting says: the range ends, for stored-file checks and the local upload cap.
    [FixedLimit(FixedLimitArea.Requests, "Largest PDF the local development upload endpoint accepts, whatever the Largest PDF setting says", "bytes")]
    public const long MaxAttachmentBytes = CeilingMaxPdfMiB * 1024L * 1024;

    // Each dashboard panel shows at most this many projects.
    [FixedLimit(FixedLimitArea.Requests, "Items on each logbook dashboard panel", "items")]
    public const int DashboardPanelSize = 10;
}

public static class LogbookIds
{
    // Version 7: time-ordered, so new records sort last without a separate sequence.
    public static string NewId() => Guid.CreateVersion7().ToString("N");
}

// The sheet importer is not a person: its records carry this fixed actor instead of an object id, and display as "Import".
public static class ImportActor
{
    public const string Id = "import";

    public const string Name = "Import";
}
