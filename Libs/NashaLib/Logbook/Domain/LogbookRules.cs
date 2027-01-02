/*
 * Module Name
 *
 *      LogbookRules.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 1
 *      docs/architecture/logbook/logbook.md section 5
 *      docs/architecture/logbook/logbook.md section 8
 *      docs/architecture/site/site-design.md section 8
 *      docs/architecture/logbook/logbook.md section 6
 *      docs/architecture/common/time-and-dates.md section 1
 *      docs/architecture/logbook/logbook.md section 4
 *      docs/architecture/logbook/logbook.md section 9
 *      docs/architecture/people/people.md section 1
 *      docs/architecture/logbook/logbook.md section 3
 *      docs/architecture/people/people.md section 3
 *      docs/architecture/common/security.md section 1
 *
 * Abstract
 *
 *      Pure rules for projects, tasks and notes: validation, the dashboard
 *      panels, note authors and money redaction.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using NashaLib.Common;

namespace NashaLib.Logbook;

// logbook section 8's panels as prototype D draws them; the page order follows
// this enum. Money is a total, not a panel.
[JsonConverter(typeof(JsonStringEnumConverter<DashboardPanel>))]
public enum DashboardPanel
{
    Active = 0,
    Planned = 1,
    Blocked = 2,
    HighPriority = 3,
    Completed = 4,
    OverdueTasks = 5,

    // Every project, newest update first: a list, not a count.
    RecentlyUpdated = 6,

    // A count only: the Cancelled tile; the closed projects are listed by the
    // Cancelled view.
    Cancelled = 7,
}

// Days as the boat lives them: "due today" and "overdue" turn over at the
// boat's midnight, not UTC's.
public sealed record BoatCalendar(TimeZoneInfo Zone, DateTimeOffset Now)
{
    // A day is its first instant (UTC), so days compare as instants.
    public DateTimeOffset Today => DayOf(Now);

    public DateTimeOffset DayOf(DateTimeOffset instant)
    {
        DateTime midnight = TimeZoneInfo.ConvertTime(instant, Zone).Date;

        // A zone that skips midnight starts its day at the first valid
        // time; one that repeats it starts at the earlier.
        while (Zone.IsInvalidTime(midnight))
        {
            midnight = midnight.AddMinutes(1);
        }

        TimeSpan offset = Zone.IsAmbiguousTime(midnight)
            ? Zone.GetAmbiguousTimeOffsets(midnight).Max()
            : Zone.GetUtcOffset(midnight);
        return new DateTimeOffset(midnight, offset).ToUniversalTime();
    }

    // "DayOf(due) < Today" is "due < StartOfToday" (a store can filter on it).
    public DateTimeOffset StartOfToday => Today;
}

public static class LogbookRules
{
    // logbook section 1 and 4; each rule and limit is listed in logbook section
    // 9. time-and-dates section 1: a date with an offset is refused.
    public static Result ValidateProject(
        Project project,
        LogbookOptions options
    )
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(options);

        FieldErrors errors = new();
        if (string.IsNullOrWhiteSpace(project.Title))
        {
            errors.Add("title", "A project needs a title.");
        }
        else if (project.Title.Length > LogbookLimits.MaxTitleLength)
        {
            errors.Add(
                "title",
                $"The title can be at most {LogbookLimits.MaxTitleLength} characters."
            );
        }

        if (LengthOf(project.Description) > LogbookLimits.MaxDescriptionLength)
        {
            errors.Add(
                "description",
                $"The description can be at most {LogbookLimits.MaxDescriptionLength} characters."
            );
        }

        if (
            project.Category is null
            || !options.EffectiveCategories.Contains(
                project.Category,
                StringComparer.Ordinal
            )
        )
        {
            errors.Add(
                "category",
                "Choose one of the categories in the logbook settings."
            );
        }

        if (!Enum.IsDefined(project.Priority))
        {
            errors.Add("priority", "Unknown priority.");
        }

        if (!Enum.IsDefined(project.Status))
        {
            errors.Add("status", "Unknown status.");
        }

        AddBlockedReasonErrors(errors, project);
        AddDateErrors(errors, project);
        AddMoneyErrors(errors, project.Money);
        if (
            !string.IsNullOrEmpty(project.AssignedTo)
            && !IdentityKey.TryParse(project.AssignedTo, out _)
        )
        {
            errors.Add(
                "assignedTo",
                "Assign the project to someone in the logbook settings, or to no one."
            );
        }

        return errors.ToResult();
    }

    // Name, lengths, and AssignedTo empty or an object id: the API has already
    // turned the request's person key into one.
    public static Result ValidateTask(ProjectTask task)
    {
        ArgumentNullException.ThrowIfNull(task);

        FieldErrors errors = new();
        if (string.IsNullOrWhiteSpace(task.Name))
        {
            errors.Add("name", "A task needs a name.");
        }
        else if (task.Name.Length > LogbookLimits.MaxTaskNameLength)
        {
            errors.Add(
                "name",
                $"The task name can be at most {LogbookLimits.MaxTaskNameLength} characters."
            );
        }

        if (!Enum.IsDefined(task.Status))
        {
            errors.Add("status", "Unknown task status.");
        }

        if (LengthOf(task.Notes) > LogbookLimits.MaxTaskNotesLength)
        {
            errors.Add(
                "notes",
                $"Task notes can be at most {LogbookLimits.MaxTaskNotesLength} characters."
            );
        }

        if (!IsUtcOrNull(task.DueDate))
        {
            errors.Add("dueDate", "Dates must be in UTC.");
        }

        // Stored as the object id, never a name, email or person key.
        if (
            !string.IsNullOrEmpty(task.AssignedTo)
            && !IdentityKey.TryParse(task.AssignedTo, out _)
        )
        {
            errors.Add(
                "assignedTo",
                "Assign the task to someone in the logbook settings, or to no one."
            );
        }

        return errors.ToResult();
    }

    // logbook section 5; the text, author and attachment rules are listed in
    // logbook section 3.
    public static Result ValidateNote(ProjectNote note) =>
        ValidateNote(note, filesFollow: false);

    // Text may be blank when the note has an attachment; filesFollow covers a
    // create whose files upload right after.
    public static Result ValidateNote(ProjectNote note, bool filesFollow) =>
        ValidateNote(note, filesFollow, now: null);

    // now bounds SpentOn from above; null skips that bound (a revalidation of
    // a stored note, such as when an attachment changes).
    public static Result ValidateNote(
        ProjectNote note,
        bool filesFollow,
        DateTimeOffset? now
    )
    {
        ArgumentNullException.ThrowIfNull(note);

        FieldErrors errors = new();
        if (IsEmpty(note) && !filesFollow)
        {
            errors.Add("text", "A note needs some text or an attachment.");
        }
        else if (note.Text?.Length > LogbookLimits.MaxNoteTextLength)
        {
            errors.Add(
                "text",
                $"A note can be at most {LogbookLimits.MaxNoteTextLength} characters."
            );
        }

        // Server-set fields: a failure here is the API's bug, reported as a 400
        // rather than stored.
        if (note.RecordedAt.Offset != TimeSpan.Zero)
        {
            errors.Add("recordedAt", "Dates must be in UTC.");
        }

        if (note.AuthorRole is not (Role.Editor or Role.Owner))
        {
            errors.Add(
                "authorRole",
                "Only an Editor or the Owner writes notes."
            );
        }

        if (
            note.Cost is { } cost
            && (
                cost < 0
                || cost > LogbookLimits.MaxNoteCost
                || decimal.Round(cost, 2) != cost
            )
        )
        {
            errors.Add(
                "cost",
                "The cost must be from 0 to "
                    + $"{LogbookLimits.MaxNoteCost}, with two decimals at most."
            );
        }

        AddSpentOnErrors(errors, note, now);
        AddAttachmentErrors(errors, note.Attachments ?? []);

        return errors.ToResult();
    }

    // logbook section 5: only with a cost, UTC, from 1900 to a day past now.
    private static void AddSpentOnErrors(
        FieldErrors errors,
        ProjectNote note,
        DateTimeOffset? now
    )
    {
        if (note.SpentOn is not { } spentOn)
        {
            return;
        }

        if (note.Cost is null)
        {
            errors.Add("spentOn", "A spent-on date needs a cost.");
        }
        else if (spentOn.Offset != TimeSpan.Zero)
        {
            errors.Add("spentOn", "Dates must be in UTC.");
        }
        else if (spentOn < LogbookLimits.EarliestSpentOn)
        {
            errors.Add("spentOn", "The spent-on date cannot be before 1900.");
        }
        else if (
            now is { } limit
            && spentOn > limit + LogbookLimits.SpentOnAllowance
        )
        {
            errors.Add("spentOn", "The spent-on date cannot be in the future.");
        }
    }

    // The note's attachment rules for any owner of files (an inventory item
    // too): the count, the stored size and each record.
    public static Result ValidateAttachments(
        IReadOnlyList<NoteAttachment> attachments
    )
    {
        ArgumentNullException.ThrowIfNull(attachments);

        FieldErrors errors = new();
        AddAttachmentErrors(errors, attachments);
        return errors.ToResult();
    }

    private static void AddAttachmentErrors(
        FieldErrors errors,
        IReadOnlyList<NoteAttachment> attachments
    )
    {
        if (attachments.Count > LogbookLimits.MaxAttachmentsPerNote)
        {
            errors.Add(
                "attachments",
                $"A note can have at most {LogbookLimits.MaxAttachmentsPerNote} attachments."
            );
        }

        if (
            attachments.Sum(attachment =>
                attachment is null ? 0 : NoteMedia.EstimatedBytes(attachment)
            ) > LogbookLimits.MaxAttachmentsDocumentBytes
        )
        {
            errors.Add(
                "attachments",
                "The attachments' names, captions and addresses are too long to store together on one note."
            );
        }

        for (
            int attachmentIdx = 0;
            attachmentIdx < attachments.Count;
            attachmentIdx++
        )
        {
            if (AttachmentProblem(attachments[attachmentIdx]) is { } problem)
            {
                errors.Add($"attachments[{attachmentIdx}]", problem);
            }
        }
    }

    // No text (blank counts) and no attachment of any kind: such a note is
    // never stored.
    public static bool IsEmpty(ProjectNote note)
    {
        ArgumentNullException.ThrowIfNull(note);
        return string.IsNullOrWhiteSpace(note.Text)
            && (note.Attachments ?? []).Count == 0;
    }

    // The author's directory name by object id; once they're gone from it,
    // "Owner" or "Editor" from AuthorRole.
    public static string AuthorName(ProjectNote note, LogbookPeople people)
    {
        ArgumentNullException.ThrowIfNull(note);
        ArgumentNullException.ThrowIfNull(people);

        return note.Stamp.CreatedBy == ImportActor.Id
            ? ImportActor.Name
            : people.NameOf(note.Stamp.CreatedBy)
                ?? (
                    note.AuthorRole == Role.Owner
                        ? nameof(Role.Owner)
                        : nameof(Role.Editor)
                );
    }

    // A task's assignee as the site sees them. Unknown to the directory is
    // "Unknown member", never an error.
    public static (string? Key, string? Name) AssigneeOf(
        ProjectTask task,
        LogbookPeople people
    )
    {
        ArgumentNullException.ThrowIfNull(task);

        return AssigneeOf(task.AssignedTo, people);
    }

    // A project's assignee, shown the same way.
    public static (string? Key, string? Name) AssigneeOf(
        Project project,
        LogbookPeople people
    )
    {
        ArgumentNullException.ThrowIfNull(project);

        return AssigneeOf(project.AssignedTo, people);
    }

    private static (string? Key, string? Name) AssigneeOf(
        string? assignedTo,
        LogbookPeople people
    )
    {
        ArgumentNullException.ThrowIfNull(people);

        if (string.IsNullOrEmpty(assignedTo))
        {
            return (null, null);
        }

        return IdentityKey.TryParse(assignedTo, out IdentityKey? id)
            ? (
                PersonKeys.For(id),
                people.NameOf(id.Value) ?? LogbookPeople.UnknownMember
            )
            : (null, LogbookPeople.UnknownMember);
    }

    // Money attachments only for callers who can read Area.Money; the rest keep
    // their order.
    public static IReadOnlyList<NoteAttachment> VisibleAttachments(
        ProjectNote note,
        IReadOnlySet<Role> effectiveRoles
    )
    {
        ArgumentNullException.ThrowIfNull(note);
        ArgumentNullException.ThrowIfNull(effectiveRoles);

        IReadOnlyList<NoteAttachment> attachments = note.Attachments ?? [];
        return AreaRules.CanRead(effectiveRoles, Area.Money)
            ? attachments
            : attachments.Where(attachment => !attachment.IsMoney).ToList();
    }

    // logbook section 8, following prototype D; the panel table is in logbook
    // section 1.
    public static IReadOnlySet<DashboardPanel> PanelsFor(
        Project project,
        int overdueTasks
    )
    {
        ArgumentNullException.ThrowIfNull(project);

        HashSet<DashboardPanel> panels = new()
        {
            DashboardPanel.RecentlyUpdated,
        };
        switch (project.Status)
        {
            case ProjectStatus.Active:
                panels.Add(DashboardPanel.Active);
                break;
            case ProjectStatus.Planned:
                panels.Add(DashboardPanel.Planned);
                break;
            case ProjectStatus.Blocked:
                panels.Add(DashboardPanel.Blocked);
                break;
            case ProjectStatus.Complete:
                panels.Add(DashboardPanel.Completed);
                break;
            case ProjectStatus.Cancelled:
                panels.Add(DashboardPanel.Cancelled);
                break;
        }

        if (project.Priority == ProjectPriority.High && IsOpen(project.Status))
        {
            panels.Add(DashboardPanel.HighPriority);
        }

        if (overdueTasks > 0)
        {
            panels.Add(DashboardPanel.OverdueTasks);
        }

        return panels;
    }

    // Prototype D: an open project's unfinished task whose due day, on the
    // boat's calendar, has passed. Due today isn't overdue.
    public static bool IsOverdue(
        ProjectTask task,
        Project project,
        BoatCalendar calendar
    )
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(calendar);

        return task.Status != ProjectTaskStatus.Done
            && IsOpen(project.Status)
            && task.DueDate is { } due
            && calendar.DayOf(due) < calendar.Today;
    }

    // Money from someone who can't edit the Money area is refused, never
    // silently dropped.
    public static Result CheckMoneyEdit(
        bool carriesMoney,
        IReadOnlySet<Role> effectiveRoles
    )
    {
        ArgumentNullException.ThrowIfNull(effectiveRoles);

        return carriesMoney && !AreaRules.CanEdit(effectiveRoles, Area.Money)
            ? Error.Validation(
                "money",
                "Only an Editor or the Owner can set the budget or cost, or attach receipts and invoices."
            )
            : Result.Success();
    }

    // A Complete project sent without a completed date is done when saved.
    public static Project WithDefaultCompletedDate(
        Project project,
        DateTimeOffset now
    )
    {
        ArgumentNullException.ThrowIfNull(project);

        return
            project.Status == ProjectStatus.Complete
            && project.CompletedDate is null
            ? project with
            {
                CompletedDate = now.ToUniversalTime(),
            }
            : project;
    }

    // Old Complete projects may have no completed date: they count from their
    // last update.
    public static DateTimeOffset CompletedAt(Project project)
    {
        ArgumentNullException.ThrowIfNull(project);

        return project.CompletedDate ?? project.Stamp.UpdatedAt;
    }

    public static bool IsOpen(ProjectStatus status) =>
        status is not (ProjectStatus.Complete or ProjectStatus.Cancelled);

    private static void AddBlockedReasonErrors(
        FieldErrors errors,
        Project project
    )
    {
        if (project.Status != ProjectStatus.Blocked)
        {
            if (!string.IsNullOrEmpty(project.BlockedReason))
            {
                errors.Add(
                    "blockedReason",
                    "Only a Blocked project has a blocked reason."
                );
            }
        }
        else if (string.IsNullOrWhiteSpace(project.BlockedReason))
        {
            errors.Add("blockedReason", "Say why the project is blocked.");
        }
        else if (
            project.BlockedReason.Length > LogbookLimits.MaxBlockedReasonLength
        )
        {
            errors.Add(
                "blockedReason",
                $"The blocked reason can be at most {LogbookLimits.MaxBlockedReasonLength} characters."
            );
        }
    }

    private static void AddDateErrors(FieldErrors errors, Project project)
    {
        foreach (
            (string? field, DateTimeOffset? date) in new[]
            {
                ("startDate", project.StartDate),
                ("completedDate", project.CompletedDate),
                ("dueDate", project.DueDate),
            }
        )
        {
            if (!IsUtcOrNull(date))
            {
                errors.Add(field, "Dates must be in UTC.");
            }
        }

        if (project.StartDate is { } start)
        {
            if (project.CompletedDate < start)
            {
                errors.Add(
                    "completedDate",
                    "The completed date can't be before the start date."
                );
            }

            if (project.DueDate < start)
            {
                errors.Add(
                    "dueDate",
                    "The due date can't be before the start date."
                );
            }
        }
    }

    private static void AddMoneyErrors(FieldErrors errors, ProjectMoney? money)
    {
        if (money is null)
        {
            return;
        }

        if (money.Budget < 0)
        {
            errors.Add("money.budget", "The budget can't be negative.");
        }
    }

    private static string? AttachmentProblem(NoteAttachment? attachment)
    {
        if (attachment is not null && NoteLinks.IsLink(attachment.Kind))
        {
            return NoteLinks.Problem(attachment);
        }

        return attachment is null
            ? "Each attachment needs a file name and a content type."
            : NoteMedia.FileProblem(attachment);
    }

    private static bool IsUtcOrNull(DateTimeOffset? date) =>
        date is null || date.Value.Offset == TimeSpan.Zero;

    private static int LengthOf(string? text) => text?.Length ?? 0;

    // Field names as on the wire (camelCase, dotted into money), in the order
    // they were found.
    private sealed class FieldErrors
    {
        private readonly Dictionary<string, List<string>> _byField = new(
            StringComparer.Ordinal
        );

        public void Add(string field, string message)
        {
            if (!_byField.TryGetValue(field, out List<string>? messages))
            {
                messages = [];
                _byField[field] = messages;
            }

            messages.Add(message);
        }

        public Result ToResult() =>
            _byField.Count == 0
                ? Result.Success()
                : Error.Validation(
                    _byField.ToDictionary(
                        field => field.Key,
                        field => field.Value.ToArray(),
                        StringComparer.Ordinal
                    )
                );
    }
}
