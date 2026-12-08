/*
 * Module Name
 *
 *      Projects.cs
 *
 * Abstract
 *
 *      Projects and tasks (P1, P2): the records the logbook API, the stores and the site share.
 *      Limits are named here; their values are documented in architecture §8 only.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Text.Json.Serialization;

namespace NashaLib.Domain.Logbook;

// P1's statuses, in the order a project moves through them. Names, not numbers, on the wire.
[JsonConverter(typeof(JsonStringEnumConverter<ProjectStatus>))]
public enum ProjectStatus
{
    Planned = 0,
    InProgress = 1,
    // Waiting on something (parts, a rigger, weather); BlockedReason says what (P1).
    Blocked = 2,
    Testing = 3,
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

// Actors are External ID object ids, never names or emails (architecture §4).
public sealed record AuditStamp(string CreatedBy, DateTimeOffset CreatedAt, string UpdatedBy, DateTimeOffset UpdatedAt);

// Money area (decision #36): only Editor and Owner ever see these values.
public sealed record ProjectMoney(decimal? Budget, decimal? ActualCost, string Currency = ProjectMoney.DefaultCurrency)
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
    string? Notes,
    ProjectMoney? Money,
    AuditStamp Stamp);

// AssignedTo is an assignee key from LogbookOptions (decision #37), never a person's name or email.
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

public static class LogbookLimits
{
    public const int MaxTitleLength = 200;

    public const int MaxDescriptionLength = 4000;

    public const int MaxNotesLength = 4000;

    public const int MaxBlockedReasonLength = 500;

    public const int MaxTaskNameLength = 200;

    public const int MaxTasksPerProject = 100;

    // Each dashboard panel shows at most this many projects.
    public const int DashboardPanelSize = 10;
}

public static class LogbookIds
{
    // Version 7: time-ordered, so new records sort last without a separate sequence.
    public static string NewId() => Guid.CreateVersion7().ToString("N");
}
