/*
 * Module Name
 *
 *      Projects.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 1
 *      docs/architecture/logbook/logbook.md section 5
 *      docs/architecture/logbook/logbook.md section 9
 *      docs/architecture/logbook/logbook.md section 6
 *      docs/architecture/common/security.md section 1
 *      docs/architecture/people/people.md section 1
 *      docs/architecture/logbook/photos-and-attachments.md section 3
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *      docs/architecture/logbook/photos-and-attachments.md section 5
 *
 * Abstract
 *
 *      Projects, tasks and project notes: the records the logbook API, the
 *      stores and the site share. Limits are named here; their values are
 *      documented in logbook section 9 only.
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

// logbook section 1's statuses, in the order a project moves through them.
// Names, not numbers, on the wire; the gap at 3 is the retired Testing; the
// stored names InProgress and Testing are no longer read.
[JsonConverter(typeof(JsonStringEnumConverter<ProjectStatus>))]
public enum ProjectStatus
{
    Planned = 0,
    Active = 1,

    // Waiting on something (parts, a rigger, weather); BlockedReason says what.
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

// Actors are External ID object ids, never names or emails.
public sealed record AuditStamp(
    string CreatedBy,
    DateTimeOffset CreatedAt,
    string UpdatedBy,
    DateTimeOffset UpdatedAt
);

// Money area: only Editor and Owner ever see these values. What was spent is
// not stored: the response's `money.spent` is the sum of the notes' costs. All
// amounts are USD; a leftover `actualCost` or `currency` property in a stored
// document is ignored and dropped the next time the project is written.
public sealed record ProjectMoney(decimal? Budget);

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
    AuditStamp Stamp
)
{
    // The project's owner as an object id, like a task's; null in older
    // documents and for no one.
    public string? AssignedTo { get; init; }

    // Project (the default, and what an older document is read as) or
    // Maintenance (maintenance.md); fixed at create.
    public ProjectKind Kind { get; init; } = ProjectKind.Project;

    // Only for a Maintenance project.
    public MaintenanceInfo? Maintenance { get; init; }
}

// AssignedTo is an assignee key from LogbookOptions, never a person's name or
// email.
public sealed record ProjectTask(
    string Id,
    string VesselId,
    string ProjectId,
    string Name,
    ProjectTaskStatus Status,
    DateTimeOffset? DueDate,
    string? AssignedTo,
    string? Notes,
    AuditStamp Stamp
);

[JsonConverter(typeof(JsonStringEnumConverter<NoteAttachmentKind>))]
public enum NoteAttachmentKind
{
    Photo = 0,

    // A PDF: a receipt, an invoice, a manual.
    Document = 1,

    // A link or a YouTube link: no blob, size or content type; Url is the
    // content. The server picks the kind.
    Link = 2,
    YouTube = 3,
}

// Pending from the upload request until the server has checked the stored file;
// only Ready files are served.
[JsonConverter(typeof(JsonStringEnumConverter<NoteAttachmentStatus>))]
public enum NoteAttachmentStatus
{
    Pending = 0,
    Ready = 1,
}

// IsMoney puts a receipt or invoice in the Money area; every other attachment
// is Logbook.
public sealed record NoteAttachment(
    string Id,
    NoteAttachmentKind Kind,
    string FileName,
    string ContentType,
    long SizeBytes,
    bool IsMoney,
    NoteAttachmentStatus Status
)
{
    // Links only: https, never fetched. Files have FileName, ContentType and
    // SizeBytes instead, a link has "", "" and 0.
    public string? Url { get; init; }

    public string? Title { get; init; }

    // YouTube only: the 11-character video id.
    public string? VideoId { get; init; }

    // Files only. Capture is Owner and Editor eyes only: LogbookApi leaves it
    // out of every other response.
    public string? Caption { get; init; }

    public AttachmentCapture? Capture { get; init; }

    // Files only: when the upload slot was issued, so a Pending file nobody
    // completed can be cleaned (`logbook clean-pending`).
    public DateTimeOffset? RequestedAt { get; init; }
}

// Where and when a photo was taken, as the browser read it before stripping the
// photo's metadata.
public sealed record AttachmentCapture(
    DateTimeOffset? CapturedAt,
    double? Latitude,
    double? Longitude
);

// One dated entry in a project's log. RecordedAt is set by the server at
// creation and never changes; Stamp.CreatedBy is the author's object id, and
// AuthorRole (Editor or Owner) names them when no assignee matches.
public sealed record ProjectNote(
    string Id,
    string VesselId,
    string ProjectId,
    string Text,
    DateTimeOffset RecordedAt,
    IReadOnlyList<NoteAttachment> Attachments,
    [property: JsonConverter(typeof(JsonStringEnumConverter<Role>))]
        Role AuthorRole,
    AuditStamp Stamp
)
{
    // The cost of what the entry records, in USD; null for
    // none, and absent in older notes.
    public decimal? Cost { get; init; }

    // The day the cost was spent, when that differs from RecordedAt; null
    // means RecordedAt. Only with a Cost.
    public DateTimeOffset? SpentOn { get; init; }
}

public static class LogbookLimits
{
    [FixedLimit(FixedLimitArea.Logbook, "Longest project title", "characters")]
    public const int MaxTitleLength = 200;

    [FixedLimit(
        FixedLimitArea.Logbook,
        "Longest project description",
        "characters"
    )]
    public const int MaxDescriptionLength = 4000;

    [FixedLimit(FixedLimitArea.Logbook, "Longest task notes", "characters")]
    public const int MaxTaskNotesLength = 4000;

    [FixedLimit(FixedLimitArea.Logbook, "Longest blocked reason", "characters")]
    public const int MaxBlockedReasonLength = 500;

    [FixedLimit(FixedLimitArea.Logbook, "Longest task name", "characters")]
    public const int MaxTaskNameLength = 200;

    [FixedLimit(
        FixedLimitArea.Logbook,
        "Most tasks one project can hold",
        "tasks"
    )]
    public const int MaxTasksPerProject = 100;

    [FixedLimit(FixedLimitArea.Logbook, "Longest note text", "characters")]
    public const int MaxNoteTextLength = 4000;

    [FixedLimit(FixedLimitArea.Logbook, "Largest cost of one note", "USD")]
    public const int MaxNoteCost = 1000000;

    // The earliest spent-on date, the Money card's first year.
    public static readonly DateTimeOffset EarliestSpentOn = new(
        1900,
        1,
        1,
        0,
        0,
        0,
        TimeSpan.Zero
    );

    // How far past now a spent-on date may be (clock and time zone).
    public static readonly TimeSpan SpentOnAllowance = TimeSpan.FromDays(1);

    // GET notes isn't paged, so this also bounds that response.
    [FixedLimit(
        FixedLimitArea.Logbook,
        "Most notes one project can hold",
        "notes"
    )]
    public const int MaxNotesPerProject = 500;

    // The project detail response carries this many of the newest notes, plus
    // the total.
    public const int NotesOnProjectDetail = LogbookOptions.DefaultLatestNotes;

    // Each project list item carries this many task summaries, plus the total;
    // every task today.
    public const int TasksOnProjectList = MaxTasksPerProject;

    // Files and links together; the values and their reasons are in logbook
    // section 9.
    [FixedLimit(
        FixedLimitArea.Logbook,
        "Most files and links one note can hold",
        "attachments"
    )]
    public const int MaxAttachmentsPerNote = 1000;

    [FixedLimit(
        FixedLimitArea.Logbook,
        "Longest attachment caption",
        "characters"
    )]
    public const int MaxCaptionLength = 300;

    // Estimated stored size of one attachment apart from its text, and the
    // budget for a note's attachments, so a note stays under Cosmos's 2 MB item
    // limit.
    [FixedLimit(
        FixedLimitArea.Logbook,
        "Stored size assumed for one attachment apart from its text",
        "bytes"
    )]
    public const int AttachmentOverheadBytes = 512;

    [FixedLimit(
        FixedLimitArea.Logbook,
        "Estimated stored size allowed for one note's attachments, so a note stays under the database item limit",
        "bytes"
    )]
    public const int MaxAttachmentsDocumentBytes = 1_800_000;

    [FixedLimit(
        FixedLimitArea.Logbook,
        "Longest web address in a note link",
        "characters"
    )]
    public const int MaxLinkUrlLength = 2048;

    [FixedLimit(
        FixedLimitArea.Logbook,
        "Longest note link title",
        "characters"
    )]
    public const int MaxLinkTitleLength = 120;

    // Each dashboard panel shows at most this many projects.
    [FixedLimit(
        FixedLimitArea.Requests,
        "Items on each logbook dashboard panel",
        "items"
    )]
    public const int DashboardPanelSize = 10;
}

public static class LogbookIds
{
    // Version 7: time-ordered, so new records sort last without a separate
    // sequence.
    public static string NewId() => Guid.CreateVersion7().ToString("N");
}

// Records written by a one-off verb carry this fixed actor instead of a
// person's object id, and display as "Import".
public static class ImportActor
{
    public const string Id = "import";

    public const string Name = "Import";
}
