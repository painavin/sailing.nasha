/*
 * Module Name
 *
 *      ProjectSections.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 6
 *      docs/architecture/logbook/logbook.md section 9
 *
 * Abstract
 *
 *      How the projects page splits and pages the project list: the five
 *      sections, the filter and order each one (and each dashboard panel) uses,
 *      and the pure keyset paging both stores share. Section sizes and limits
 *      live in LogbookOptions; the rules are in logbook section 9.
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

namespace NashaLib.Logbook;

// Every project is in exactly one section, so the page never shows one twice
// and the counts add up.
[JsonConverter(typeof(JsonStringEnumConverter<ProjectSection>))]
public enum ProjectSection
{
    Blocked = 0,
    Active = 1,

    // Still-planned projects with High priority: the other open High projects
    // are already in Blocked or Active.
    HighPriority = 2,
    Planned = 3,

    // Complete and Cancelled: everything closed.
    Completed = 4,
}

public enum ProjectOrder
{
    UpdatedDesc = 0,
    PriorityThenUpdatedDesc = 1,

    // CompletedDate, else the last update.
    CompletedDesc = 2,

    // The single-pane list: Blocked, Active, Planned High, Planned Normal,
    // Planned Low, then closed work; inside each group, newest update first
    // (closed work by completion date).
    OpenFirst = 3,

    // Maintenance jobs: the due date, oldest first (no due date last).
    DueAsc = 4,
}

// Empty Statuses means any status. Only and Except each name one priority.
public sealed record ProjectFilter(IReadOnlyList<ProjectStatus> Statuses)
{
    // Declared first: the filters below are built from it when the type
    // initialises.
    public static readonly IReadOnlyList<ProjectStatus> OpenStatuses =
    [
        ProjectStatus.Planned,
        ProjectStatus.Active,
        ProjectStatus.Blocked,
    ];

    public static ProjectFilter Any { get; } = new([]);

    public static ProjectFilter Open { get; } = new(OpenStatuses);

    public ProjectPriority? Only { get; init; }

    public ProjectPriority? Except { get; init; }

    // Every query sees one kind; a maintenance job never shows in a project
    // view or count (maintenance.md section 4).
    public ProjectKind Kind { get; init; } = ProjectKind.Project;

    // Only the jobs of one repeating series.
    public string? SeriesId { get; init; }

    // Only the jobs that follow this Readings series.
    public string? MeterId { get; init; }

    public bool Matches(ProjectStatus status, ProjectPriority priority) =>
        (Statuses.Count == 0 || Statuses.Contains(status))
        && (Only is null || priority == Only)
        && (Except is null || priority != Except);

    public bool Matches(Project project) =>
        Matches(project.Status, project.Priority)
        && project.Kind == Kind
        && (
            SeriesId is null
            || string.Equals(
                project.Maintenance?.SeriesId,
                SeriesId,
                StringComparison.Ordinal
            )
        )
        && (
            MeterId is null
            || string.Equals(
                project.Maintenance?.MeterId,
                MeterId,
                StringComparison.Ordinal
            )
        );
}

// What ordering needs from a project, so a store can read only these (Cosmos
// projects them without the documents).
public sealed record ProjectRow(
    string Id,
    ProjectStatus Status,
    ProjectPriority Priority,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? CompletedDate
)
{
    public DateTimeOffset CompletedAt => CompletedDate ?? UpdatedAt;

    // Read only for DueAsc (a store's page read leaves it out).
    public DateTimeOffset? DueDate { get; init; }
}

// Where a page ended; the next page starts strictly after it. Rank is the
// priority for PriorityThenUpdatedDesc, else 0.
public sealed record ProjectPosition(int Rank, DateTimeOffset At, string Id);

public sealed record ProjectSlice(
    IReadOnlyList<string> Ids,
    ProjectPosition? Next
);

public static class ProjectSections
{
    // The highest Rank any order gives (OpenFirst's Blocked group), so a cursor
    // can be checked.
    public const int MaxRank = 5;

    public static IReadOnlyList<ProjectSection> All { get; } =
        Enum.GetValues<ProjectSection>();

    public static ProjectSection SectionOf(Project project)
    {
        ArgumentNullException.ThrowIfNull(project);

        return project.Status switch
        {
            ProjectStatus.Blocked => ProjectSection.Blocked,
            ProjectStatus.Active => ProjectSection.Active,
            ProjectStatus.Planned => project.Priority == ProjectPriority.High
                ? ProjectSection.HighPriority
                : ProjectSection.Planned,
            _ => ProjectSection.Completed,
        };
    }

    public static ProjectFilter FilterOf(ProjectSection section) =>
        section switch
        {
            ProjectSection.Blocked => new([ProjectStatus.Blocked]),
            ProjectSection.Active => new([ProjectStatus.Active]),
            ProjectSection.HighPriority => new([ProjectStatus.Planned])
            {
                Only = ProjectPriority.High,
            },
            ProjectSection.Planned => new([ProjectStatus.Planned])
            {
                Except = ProjectPriority.High,
            },
            ProjectSection.Completed => new([
                ProjectStatus.Complete,
                ProjectStatus.Cancelled,
            ]),
            _ => throw new ArgumentOutOfRangeException(
                nameof(section),
                section,
                "Unknown project section."
            ),
        };

    public static ProjectOrder OrderOf(ProjectSection section) =>
        section switch
        {
            ProjectSection.Planned => ProjectOrder.PriorityThenUpdatedDesc,
            ProjectSection.Completed => ProjectOrder.CompletedDesc,
            _ => ProjectOrder.UpdatedDesc,
        };

    // The dashboard's panels keep prototype D's membership
    // (LogbookRules.PanelsFor); OverdueTasks isn't a filter.
    public static ProjectFilter FilterOf(DashboardPanel panel) =>
        panel switch
        {
            DashboardPanel.Active => new([ProjectStatus.Active]),
            DashboardPanel.Planned => new([ProjectStatus.Planned]),
            DashboardPanel.Blocked => new([ProjectStatus.Blocked]),
            DashboardPanel.HighPriority => new(ProjectFilter.OpenStatuses)
            {
                Only = ProjectPriority.High,
            },
            DashboardPanel.Completed => new([ProjectStatus.Complete]),
            DashboardPanel.Cancelled => new([ProjectStatus.Cancelled]),
            DashboardPanel.RecentlyUpdated => ProjectFilter.Any,
            _ => throw new ArgumentOutOfRangeException(
                nameof(panel),
                panel,
                "This panel isn't a project filter."
            ),
        };

    public static ProjectOrder OrderOf(DashboardPanel panel) =>
        panel switch
        {
            DashboardPanel.Active
            or DashboardPanel.Planned
            or DashboardPanel.Blocked
            or DashboardPanel.OverdueTasks =>
                ProjectOrder.PriorityThenUpdatedDesc,
            DashboardPanel.Completed or DashboardPanel.Cancelled =>
                ProjectOrder.CompletedDesc,
            _ => ProjectOrder.UpdatedDesc,
        };

    public static ProjectPosition PositionOf(ProjectRow row, ProjectOrder order)
    {
        ArgumentNullException.ThrowIfNull(row);

        return order switch
        {
            ProjectOrder.UpdatedDesc => new(0, row.UpdatedAt, row.Id),
            ProjectOrder.PriorityThenUpdatedDesc => new(
                (int)row.Priority,
                row.UpdatedAt,
                row.Id
            ),
            ProjectOrder.CompletedDesc => new(0, row.CompletedAt, row.Id),
            ProjectOrder.OpenFirst => OpenFirstPosition(row),
            ProjectOrder.DueAsc => new(
                0,
                new DateTimeOffset(
                    row.DueDate is { } due
                        ? DateTime.MaxValue.Ticks - due.UtcTicks
                        : 0,
                    TimeSpan.Zero
                ),
                row.Id
            ),
            _ => throw new ArgumentOutOfRangeException(
                nameof(order),
                order,
                "Unknown project order."
            ),
        };
    }

    // Closed work ranks 0 and orders by when it closed; open work ranks by
    // group and orders by its last update.
    private static ProjectPosition OpenFirstPosition(ProjectRow row) =>
        row.Status switch
        {
            ProjectStatus.Blocked => new(5, row.UpdatedAt, row.Id),
            ProjectStatus.Active => new(4, row.UpdatedAt, row.Id),
            ProjectStatus.Planned => new(
                row.Priority switch
                {
                    ProjectPriority.High => 3,
                    ProjectPriority.Normal => 2,
                    _ => 1,
                },
                row.UpdatedAt,
                row.Id
            ),
            _ => new(0, row.CompletedAt, row.Id),
        };

    // Negative when a is listed before b: every key is descending, and the id
    // breaks ties so no two positions are equal.
    public static int Compare(ProjectPosition a, ProjectPosition b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);

        int byRank = b.Rank.CompareTo(a.Rank);
        if (byRank != 0)
        {
            return byRank;
        }

        int byTime = b.At.UtcTicks.CompareTo(a.At.UtcTicks);
        return byTime != 0 ? byTime : string.CompareOrdinal(b.Id, a.Id);
    }

    // The limit rows after `after`, in order; Next is set only when more
    // remain, so a last page has no cursor.
    public static ProjectSlice Page(
        IEnumerable<ProjectRow> rows,
        ProjectOrder order,
        ProjectPosition? after,
        int limit
    )
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentOutOfRangeException.ThrowIfNegative(limit);

        List<(ProjectRow Row, ProjectPosition Position)> remaining =
            rows.Select(row => (Row: row, Position: PositionOf(row, order)))
                .Where(entry =>
                    after is null || Compare(entry.Position, after) > 0
                )
                .OrderBy(
                    entry => entry.Position,
                    Comparer<ProjectPosition>.Create(Compare)
                )
                .ToList();
        List<(ProjectRow Row, ProjectPosition Position)> page = remaining
            .Take(limit)
            .ToList();
        return new ProjectSlice(
            [.. page.Select(entry => entry.Row.Id)],
            remaining.Count > page.Count && page.Count > 0
                ? page[^1].Position
                : null
        );
    }
}
