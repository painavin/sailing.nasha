/*
 * Module Name
 *
 *      LogbookApi.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 1
 *      docs/architecture/logbook/logbook.md section 5
 *      docs/architecture/common/security.md section 1
 *      docs/architecture/people/people.md section 1
 *      docs/architecture/logbook/logbook.md section 9
 *      docs/architecture/people/people.md section 3
 *      docs/architecture/logbook/logbook.md section 6
 *      docs/architecture/tracking/gps-fix-privacy.md section 1
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *      docs/architecture/common/observability.md section 1
 *
 * Abstract
 *
 *      Project tracking operations, independent of the host. Every operation
 *      checks the vessel (Vessels.ReadRole) and its area (AreaRules: Logbook to
 *      read, Editor to edit, Money for the money fields), then calls
 *      ILogbookStore, then appends to IAuditLog after any successful write.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Logbook;
using NashaLib.People;
using NashaLib.Readings;
using NashaLib.Settings;

namespace NashaApi.Apis;

// The directory call throws on an infrastructure failure, which reaches the
// host as a 5xx: never a made-up list.
public sealed partial class LogbookApi(
    ILogbookStore store,
    IMediaStore media,
    IOptionsMonitor<MediaOptions> mediaOptions,
    IAuditLog auditLog,
    IPeopleDirectory directory,
    RoleGuard roleGuard,
    IOptionsMonitor<LogbookOptions> options,
    TimeProvider timeProvider,
    IRateLimiter rateLimiter,
    IReadingsReader readings,
    ILogger<LogbookApi> logger
)
{
    // Hosts refuse a larger body unread; the value and its reasoning are in
    // logbook section 9.
    [FixedLimit(
        FixedLimitArea.Requests,
        "Largest body the logbook calls accept",
        "bytes"
    )]
    public const int MaxRequestBytes = 32 * 1024;

    // The append outlives a caller who disconnects after the write, but never
    // hangs a request.
    [FixedLimit(
        FixedLimitArea.Retries,
        "How long an audit log write may run after the caller disconnects"
    )]
    public static readonly TimeSpan AuditAppendTimeout = TimeSpan.FromSeconds(
        30
    );

    // Each search reads the vessel's tasks and notes, so one person gets a few
    // a minute, per server instance.
    [FixedLimit(
        FixedLimitArea.Requests,
        "Logbook searches one signed-in person may run per minute, per server instance",
        "searches"
    )]
    public const int SearchesPerMinute = 20;

    private const string ProjectTarget = "project";

    private const string TaskTarget = "task";

    private const string NoteTarget = "note";

    private static readonly IReadOnlyList<string> _noFields = [];

    private LogbookOptions Settings => options.CurrentValue;

    // The vessel and area check every operation starts with, so a host can run
    // it before reading a request body.
    public Result CheckAccess(
        NashaPrincipal principal,
        string vesselId,
        bool edit
    )
    {
        Result<IReadOnlySet<Role>> access = Authorize(
            principal,
            vesselId,
            edit
        );
        return access.IsSuccess ? Result.Success() : access.Error;
    }

    // Vessel first (sim needs Editor), then the Logbook area. A signed-in
    // caller who may not read or write is told 404, never 403, as for the
    // inventory; a caller who is not signed in is still told 401.
    private Result<IReadOnlySet<Role>> Authorize(
        NashaPrincipal principal,
        string vesselId,
        bool edit
    )
    {
        ArgumentNullException.ThrowIfNull(principal);

        if (!Vessels.IsKnown(vesselId))
        {
            return NoSuchVessel();
        }

        Result<IReadOnlySet<Role>> vessel = roleGuard.RequireRole(
            principal,
            Vessels.ReadRole(vesselId)
        );
        if (vessel.IsFailure)
        {
            return Refused(principal, vessel);
        }

        Result<IReadOnlySet<Role>> area = roleGuard.RequireRole(
            principal,
            edit
                ? AreaRules.EditRole(Area.Logbook)
                : AreaRules.ReadRole(Area.Logbook)
        );
        return area.IsSuccess ? area : Refused(principal, area);
    }

    private static Result<IReadOnlySet<Role>> Refused(
        NashaPrincipal principal,
        Result<IReadOnlySet<Role>> refusal
    ) => principal.IsAuthenticated ? NoSuchVessel() : refusal;

    private static Error NoSuchVessel() =>
        Error.NotFound("There is no such vessel.");

    private Result<IReadOnlySet<Role>> AuthorizeProject(
        NashaPrincipal principal,
        ProjectRef project,
        bool edit
    )
    {
        ArgumentNullException.ThrowIfNull(project);

        Result<IReadOnlySet<Role>> access = Authorize(
            principal,
            project.VesselId,
            edit
        );
        return access.IsSuccess && !IsId(project.ProjectId)
            ? ProjectNotFound()
            : access;
    }

    // Writes to a task or note: editing rights, and ids that could exist.
    private Result<IReadOnlySet<Role>> AuthorizeIds(
        NashaPrincipal principal,
        string vesselId,
        string[] ids,
        bool edit = true
    )
    {
        Result<IReadOnlySet<Role>> access = Authorize(
            principal,
            vesselId,
            edit
        );
        return access.IsSuccess && !ids.All(IsId)
            ? Error.NotFound("It was not found.")
            : access;
    }

    // Defence in depth, as for notes: no role today writes the Logbook without
    // being able to edit Money.
    private static Result CheckProjectRequest(
        IReadOnlySet<Role> roles,
        ProjectRequest? request
    ) =>
        request is null
            ? MissingBody()
            : LogbookRules.CheckMoneyEdit(request.Money is not null, roles);

    // "*" would match any version, which is what If-Match is here to prevent.
    private static Result CheckIfMatch(string? ifMatch) =>
        string.IsNullOrWhiteSpace(ifMatch) || ifMatch.Trim() == "*"
            ? Error.Validation(
                LogbookRoutes.IfMatchHeader,
                $"Send the etag you read in an {LogbookRoutes.IfMatchHeader} header."
            )
            : Result.Success();

    // Ids are LogbookIds.NewId(): anything else can't name a record.
    private static bool IsId(string? id) =>
        id is { Length: 32 } && Guid.TryParseExact(id, "N", out _);

    private static string Actor(NashaPrincipal principal) =>
        principal.User?.Value
        ?? throw new InvalidOperationException(
            "A write reached the store without a signed-in actor."
        );

    // A caller who can't edit money keeps what is stored; CheckProjectRequest
    // has already refused any they sent.
    private static Project Apply(
        Project baseline,
        ProjectRequest request,
        bool canEditMoney
    ) =>
        baseline with
        {
            Title = request.Title,
            Description = EmptyToNull(request.Description),
            Category = request.Category,
            Priority = request.Priority,
            Status = request.Status,
            BlockedReason = EmptyToNull(request.BlockedReason),
            StartDate = request.StartDate?.ToUniversalTime(),
            CompletedDate = request.CompletedDate?.ToUniversalTime(),
            DueDate = request.DueDate?.ToUniversalTime(),
            Money = canEditMoney ? request.Money : baseline.Money,
            Maintenance = MaintenanceOf(baseline, request),
        };

    // The kind is the baseline's and never changes; the series id is the
    // baseline's too (the server's, never the request's).
    private static MaintenanceInfo? MaintenanceOf(
        Project baseline,
        ProjectRequest request
    )
    {
        if (
            request.Maintenance is null
            && baseline.Kind != ProjectKind.Maintenance
        )
        {
            return null;
        }

        MaintenanceRequest asked = request.Maintenance ?? new();
        return new MaintenanceInfo(
            baseline.Maintenance?.SeriesId ?? LogbookIds.NewId()
        )
        {
            RepeatDays = asked.RepeatDays,
            RemindDays = asked.RemindDays,
            MeterId = EmptyToNull(asked.MeterId),
            RepeatUsage = asked.RepeatUsage,
            RemindUsage = asked.RemindUsage,
            DueReading = asked.DueReading,
            DoneReading = asked.DoneReading,
            Renewal = asked.Renewal,
        };
    }

    private static ProjectTask Apply(
        ProjectTask baseline,
        ProjectTaskRequest request
    ) =>
        baseline with
        {
            Name = request.Name,
            Status = request.Status,
            DueDate = request.DueDate?.ToUniversalTime(),
            Notes = EmptyToNull(request.Notes),
        };

    // The request's person key becomes the object id stored; every bad field is
    // reported together.
    private static Result<ProjectTask> BuildTask(
        ProjectTask baseline,
        ProjectTaskRequest request,
        LogbookPeople people
    )
    {
        Result<string?> assignee = ResolveAssignee(
            request.AssignedTo,
            baseline.AssignedTo,
            people,
            "task"
        );
        ProjectTask task = Apply(baseline, request) with
        {
            AssignedTo = assignee.IsSuccess ? assignee.Value : null,
        };
        Result merged = MergeErrors(assignee, LogbookRules.ValidateTask(task));
        return merged.IsSuccess ? task : merged.Error;
    }

    // A project's owner is resolved exactly as a task's assignee is.
    private Result<Project> BuildProject(
        Project applied,
        ProjectRequest request,
        Project? before,
        string? currentObjectId,
        LogbookPeople people
    )
    {
        Result<string?> assignee = ResolveAssignee(
            request.AssignedTo,
            currentObjectId,
            people,
            "project"
        );
        Project project = applied with
        {
            AssignedTo = assignee.IsSuccess ? assignee.Value : null,
        };
        Result merged = MergeErrors(
            assignee,
            Combine(
                Combine(
                    LogbookRules.ValidateProject(project, Settings),
                    MaintenanceRules.Validate(project, BoatCalendarNow())
                ),
                MaintenanceRules.ValidateRenewal(
                    before,
                    project,
                    RenewalChoiceOf(request)
                )
            )
        );
        return merged.IsSuccess ? project : merged.Error;
    }

    private static RenewalChoice? RenewalChoiceOf(ProjectRequest request) =>
        request.Maintenance is { } asked
            ? new RenewalChoice(asked.RenewedTo, asked.NotRenewing)
            : null;

    private BoatCalendar BoatCalendarNow() =>
        new(
            TimeZoneInfo.FindSystemTimeZoneById(Settings.BoatTimeZone),
            timeProvider.GetUtcNow()
        );

    // Both lists of field errors, a field's messages together.
    private static Result Combine(Result first, Result second)
    {
        if (first.IsSuccess || second.IsSuccess)
        {
            return first.IsSuccess ? second : first;
        }

        Dictionary<string, string[]> fields = new(
            first.Error.FieldErrors!,
            StringComparer.Ordinal
        );
        foreach ((string field, string[] messages) in second.Error.FieldErrors!)
        {
            fields[field] = fields.TryGetValue(field, out string[]? earlier)
                ? [.. earlier, .. messages]
                : messages;
        }

        return Error.Validation(fields);
    }

    private static Result MergeErrors(Result<string?> assignee, Result valid)
    {
        if (assignee.IsSuccess)
        {
            return valid;
        }

        Dictionary<string, string[]> fields = new(
            assignee.Error.FieldErrors!,
            StringComparer.Ordinal
        );
        foreach (
            (string? field, string[]? messages) in valid.Error?.FieldErrors
                ?? new Dictionary<string, string[]>()
        )
        {
            fields[field] = fields.TryGetValue(field, out string[]? earlier)
                ? [.. earlier, .. messages]
                : messages;
        }

        return Error.Validation(fields);
    }

    // Someone assignable now, or the current assignee kept as they are, even if
    // they've since lost their role.
    private static Result<string?> ResolveAssignee(
        string? key,
        string? currentObjectId,
        LogbookPeople people,
        string noun
    )
    {
        if (string.IsNullOrEmpty(key))
        {
            return Result.Success<string?>(null);
        }

        if (
            IdentityKey.TryParse(currentObjectId, out IdentityKey? current)
            && PersonKeys.For(current) == key
        )
        {
            return current.Value;
        }

        if (people.AssignableObjectId(key) is { } id)
        {
            return id.Value;
        }

        // Only a change to a former person is refused; keeping the current one
        // returned above.
        return people.IsFormerKey(key)
            ? Error.Validation(
                "assignedTo",
                $"That person has left, so the {noun} can't be assigned to them. Choose someone else, or no one."
            )
            : Error.Validation(
                "assignedTo",
                $"Assign the {noun} to someone in the logbook settings, or to no one."
            );
    }

    // Field names only, never values. A create lists every field it set.
    private static List<string> ProjectChanges(
        Project? before,
        Project after
    ) =>
        Present([
            IfChanged("title", before?.Title, after.Title),
            IfChanged("description", before?.Description, after.Description),
            IfChanged("category", before?.Category, after.Category),
            IfChanged("priority", before?.Priority, after.Priority),
            IfChanged("status", before?.Status, after.Status),
            IfChanged(
                "blockedReason",
                before?.BlockedReason,
                after.BlockedReason
            ),
            IfChanged("startDate", before?.StartDate, after.StartDate),
            IfChanged(
                "completedDate",
                before?.CompletedDate,
                after.CompletedDate
            ),
            IfChanged("dueDate", before?.DueDate, after.DueDate),
            IfChanged("money", before?.Money, after.Money),
            IfChanged("assignedTo", before?.AssignedTo, after.AssignedTo),
            after.Kind == ProjectKind.Maintenance && before is null
                ? "kind"
                : null,
            IfChanged("maintenance", before?.Maintenance, after.Maintenance),
        ]);

    private static List<string> TaskChanges(
        ProjectTask? before,
        ProjectTask after
    ) =>
        Present([
            IfChanged("name", before?.Name, after.Name),
            IfChanged("status", before?.Status, after.Status),
            IfChanged("dueDate", before?.DueDate, after.DueDate),
            IfChanged("assignedTo", before?.AssignedTo, after.AssignedTo),
            IfChanged("notes", before?.Notes, after.Notes),
        ]);

    private static string? IfChanged<T>(string field, T before, T after) =>
        EqualityComparer<T>.Default.Equals(before, after) ? null : field;

    private static List<string> Present(string?[] fields) =>
        [.. fields.OfType<string>()];

    // What a maintenance job's computed fields are worked out from; read once
    // per request, and only for the Maintenance kind.
    private sealed record MaintenanceContext(
        BoatCalendar Calendar,
        IReadOnlyDictionary<string, decimal> Readings,
        IReadOnlySet<string> ReadableMeters,
        int DefaultRemindDays
    );

    private async Task<MaintenanceContext?> MaintenanceContextAsync(
        string vesselId,
        bool needed,
        IReadOnlySet<Role> roles,
        CancellationToken cancellationToken
    )
    {
        if (!needed)
        {
            return null;
        }

        List<SeriesSummary> meters = await ReadableCountersAsync(
            vesselId,
            roles,
            cancellationToken
        );
        return new MaintenanceContext(
            BoatCalendarNow(),
            meters
                .Where(series => series.Latest is not null)
                .ToDictionary(
                    series => series.Id,
                    series => (decimal)series.Latest!.Value,
                    StringComparer.Ordinal
                ),
            meters
                .Select(series => series.Id)
                .ToHashSet(StringComparer.Ordinal),
            Settings.RemindDays
        );
    }

    // The counter series the caller may read; one they may not is absent, as
    // it is from the Readings routes.
    private async Task<List<SeriesSummary>> ReadableCountersAsync(
        string vesselId,
        IReadOnlySet<Role> roles,
        CancellationToken cancellationToken
    ) =>
        [
            .. (
                await readings.ListSeriesAsync(vesselId, cancellationToken)
            ).Where(series =>
                series.Kind == SeriesKind.Counter
                && SeriesAudiences.CanRead(series.Audience, roles)
            ),
        ];

    // The meter must be a counter series of Readings that exists now and that
    // the caller may read (otherwise it is answered as one that does not exist).
    private async Task<Result> CheckMeterAsync(
        Project project,
        IReadOnlySet<Role> roles,
        CancellationToken cancellationToken
    )
    {
        if (project.Maintenance?.MeterId is not { } meterId)
        {
            return Result.Success();
        }

        List<SeriesSummary> series = await ReadableCountersAsync(
            project.VesselId,
            roles,
            cancellationToken
        );
        return series.Any(found => found.Id == meterId)
            ? Result.Success()
            : Error.Validation(
                "maintenance.meterId",
                "Choose a meter that exists and counts (a counter)."
            );
    }

    private static decimal? ReadingOf(
        Project project,
        MaintenanceContext? context
    )
    {
        if (
            context is not null
            && project.Maintenance?.MeterId is { } meter
            && context.Readings.TryGetValue(meter, out decimal reading)
        )
        {
            return reading;
        }

        return null;
    }

    private static MaintenanceResponse? ToResponse(
        Project project,
        MaintenanceContext? context
    )
    {
        if (project.Maintenance is not { } info)
        {
            return null;
        }

        decimal? reading = ReadingOf(project, context);
        MaintenanceState state = context is null
            ? new MaintenanceState(false, false)
            : MaintenanceRules.StateOf(
                project,
                reading,
                context.Calendar,
                context.DefaultRemindDays
            );
        return new MaintenanceResponse(info.SeriesId)
        {
            RepeatDays = info.RepeatDays,
            RemindDays = info.RemindDays,
            MeterId =
                info.MeterId is { } meter
                && context?.ReadableMeters.Contains(meter) == true
                    ? meter
                    : null,
            RepeatUsage = info.RepeatUsage,
            RemindUsage = info.RemindUsage,
            DueReading = info.DueReading,
            DoneReading = info.DoneReading,
            Renewal = info.Renewal,
            Overdue = state.Overdue,
            DueSoon = state.DueSoon,
            CurrentReading = reading,
        };
    }

    // Money is null for anyone who can't read the Money area, whatever is
    // stored. The dashboard reads no directory, so with no `people` a project
    // carries its owner's key and no name. `spent` is the sum of the notes'
    // costs (null: none, or Crew); nothing stored stands in for it.
    private static ProjectResponse ToResponse(
        Versioned<Project> stored,
        bool canSeeMoney,
        LogbookPeople? people,
        decimal? spent,
        MaintenanceContext? maintenance = null
    )
    {
        Project project = stored.Value;
        ProjectMoneyResponse? money =
            canSeeMoney && (project.Money is not null || spent is not null)
                ? new ProjectMoneyResponse(
                    project.Money?.Budget,
                    spent,
                    project.Money?.Currency ?? ProjectMoney.DefaultCurrency
                )
                : null;
        (string? assignee, string? assigneeName) = people is not null
            ? LogbookRules.AssigneeOf(project, people)
            : (
                IdentityKey.TryParse(project.AssignedTo, out IdentityKey? owner)
                    ? PersonKeys.For(owner)
                    : null,
                (string?)null
            );
        return new ProjectResponse(
            project.Id,
            project.VesselId,
            project.Title,
            project.Description,
            project.Category,
            project.Priority,
            project.Status,
            project.BlockedReason,
            project.StartDate,
            project.CompletedDate,
            project.DueDate,
            money,
            assignee,
            assigneeName,
            project.Stamp.CreatedAt,
            project.Stamp.UpdatedAt,
            stored.ETag
        )
        {
            AssignedToFormer = people is null
                ? null
                : LogbookRules.FormerFlag(project.AssignedTo, people),
            Kind = project.Kind,
            Maintenance = ToResponse(project, maintenance),
        };
    }

    private static ProjectTaskSummaryResponse ToSummary(
        ProjectTask task,
        LogbookPeople people
    )
    {
        (string? key, string? name) = LogbookRules.AssigneeOf(task, people);
        return new(task.Id, task.Name, task.Status, key, name, task.DueDate)
        {
            AssignedToFormer = LogbookRules.FormerFlag(task.AssignedTo, people),
        };
    }

    private static ProjectTaskResponse ToResponse(
        Versioned<ProjectTask> stored,
        LogbookPeople people
    )
    {
        ProjectTask task = stored.Value;
        (string? key, string? name) = LogbookRules.AssigneeOf(task, people);
        return new ProjectTaskResponse(
            task.Id,
            task.ProjectId,
            task.Name,
            task.Status,
            task.DueDate,
            key,
            name,
            task.Notes,
            task.Stamp.UpdatedAt,
            stored.ETag
        )
        {
            AssignedToFormer = LogbookRules.FormerFlag(task.AssignedTo, people),
        };
    }

    internal static IReadOnlyList<NoteLinkInput?>? ToInputs(
        IReadOnlyList<NoteLinkRequest>? links
    ) =>
        links
            ?.Select(link =>
                link is null ? null : new NoteLinkInput(link.Url, link.Title)
            )
            .ToList();

    private static IEnumerable<string> LinkUrls(
        IReadOnlyList<NoteAttachment> attachments
    ) =>
        attachments
            .Where(attachment => NoteLinks.IsLink(attachment.Kind))
            .Select(attachment => $"{attachment.Url}\n{attachment.Title}");

    private static ProjectNoteResponse ToResponse(
        Versioned<ProjectNote> stored,
        IReadOnlySet<Role> roles,
        LogbookPeople people
    )
    {
        ProjectNote note = stored.Value;
        List<NoteAttachmentResponse> attachments = LogbookRules
            .VisibleAttachments(note, roles)
            .Select(attachment => ToResponse(attachment, roles))
            .ToList();
        return new ProjectNoteResponse(
            note.Id,
            note.ProjectId,
            note.Text,
            note.RecordedAt,
            LogbookRules.AuthorName(note, people),
            attachments,
            note.Stamp.UpdatedAt,
            stored.ETag
        )
        {
            Cost = AreaRules.CanRead(roles, Area.Money) ? note.Cost : null,
            AuthorFormer = LogbookRules.FormerFlag(
                note.Stamp.CreatedBy,
                people
            ),
        };
    }

    // Caption goes to everyone who may see the attachment; Capture only to
    // Owner and Editors.
    internal static NoteAttachmentResponse ToResponse(
        NoteAttachment attachment,
        IReadOnlySet<Role> roles
    ) =>
        new(
            attachment.Id,
            attachment.Kind,
            attachment.FileName,
            attachment.ContentType,
            attachment.SizeBytes,
            attachment.IsMoney,
            attachment.Status
        )
        {
            Url = attachment.Url,
            Title = attachment.Title,
            VideoId = attachment.VideoId,
            Caption = attachment.Caption,
            Capture = NoteMedia.CanSeeCapture(roles)
                ? attachment.Capture
                : null,
        };

    // The write has happened, but an edit that can't be audited must not look
    // successful, so this rethrows (a 500). Not the request's token: a caller
    // who disconnects now must not leave the write unaudited.
    private async Task AppendAuditAsync(AuditEntry entry)
    {
        using CancellationTokenSource timeout = new(
            AuditAppendTimeout,
            timeProvider
        );
        try
        {
            await auditLog.AppendAsync(entry, timeout.Token);
        }
        catch (Exception exception)
        {
            LogAuditFailed(
                logger,
                exception,
                entry.Action,
                entry.TargetType,
                entry.TargetId
            );
            throw;
        }
    }

    private static string? EmptyToNull(string? text) =>
        string.IsNullOrEmpty(text) ? null : text;

    private static Error MissingBody() =>
        Error.Validation("The request needs a body.");

    private static Error ProjectNotFound() =>
        Error.NotFound("The project was not found.");

    private static Error Changed() =>
        Error.Conflict(
            "It was changed by someone else since you opened it. Reload and try again."
        );

    // Counts and flags only, never the text or a link.
    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "NoteWritten {Action} note {NoteId}: text {TextLength} chars, {LinkCount} link(s), {AttachmentCount} attachment(s), cost {HasCost}, filesFollow {FilesFollow}"
    )]
    private static partial void LogNoteWritten(
        ILogger logger,
        string action,
        string noteId,
        int textLength,
        int linkCount,
        int attachmentCount,
        bool hasCost,
        bool filesFollow
    );

    // Counts only: the query text may be anything and is never logged.
    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "LogbookSearch: {WordCount} word(s), {MatchCount} project(s) matched, truncated {Truncated}"
    )]
    private static partial void LogSearched(
        ILogger logger,
        int wordCount,
        int matchCount,
        bool truncated
    );

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "Logbook: the audit append failed after a successful {Action} of {TargetType} {TargetId}"
    )]
    private static partial void LogAuditFailed(
        ILogger logger,
        Exception exception,
        string action,
        string targetType,
        string targetId
    );
}
