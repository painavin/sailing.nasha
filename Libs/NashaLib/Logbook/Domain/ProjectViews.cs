/*
 * Module Name
 *
 *      ProjectViews.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 6
 *
 * Abstract
 *
 *      The views of the single-pane projects list: the set of projects a count
 *      tile or the Show select picks, with the filter and order each one uses.
 *      A view is a filter, not a partition: unlike the sections, one project
 *      can be in several (a Blocked High project is in Blocked and High
 *      priority). The tile views use the dashboard panels' filters, so a tile's
 *      count and its list's total are the same number.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NashaLib.Logbook;

[JsonConverter(typeof(JsonStringEnumConverter<ProjectView>))]
public enum ProjectView
{
    // Every open project, Blocked first, then Active, High priority, the rest
    // of Planned (the page's default).
    Open = 0,

    // Open projects in that order, then Complete and Cancelled.
    All = 1,

    // The count tiles (the dashboard's panels).
    Active = 2,
    Planned = 3,
    Blocked = 4,
    HighPriority = 5,
    Completed = 6,

    // Open projects with a task past its due date; not a store filter.
    Overdue = 7,

    // A single status that is a tile. 8 and 9 were the retired InProgress and
    // Testing views.
    Cancelled = 10,
}

public static class ProjectViews
{
    public static IReadOnlyList<ProjectView> All { get; } =
        Enum.GetValues<ProjectView>();

    public static ProjectFilter FilterOf(ProjectView view) =>
        view switch
        {
            ProjectView.Open => ProjectFilter.Open,
            ProjectView.All => ProjectFilter.Any,
            ProjectView.Active => ProjectSections.FilterOf(
                DashboardPanel.Active
            ),
            ProjectView.Planned => ProjectSections.FilterOf(
                DashboardPanel.Planned
            ),
            ProjectView.Blocked => ProjectSections.FilterOf(
                DashboardPanel.Blocked
            ),
            ProjectView.HighPriority => ProjectSections.FilterOf(
                DashboardPanel.HighPriority
            ),
            ProjectView.Completed => ProjectSections.FilterOf(
                DashboardPanel.Completed
            ),
            ProjectView.Cancelled => ProjectSections.FilterOf(
                DashboardPanel.Cancelled
            ),
            _ => throw new ArgumentOutOfRangeException(
                nameof(view),
                view,
                "This view isn't a project filter."
            ),
        };

    public static ProjectOrder OrderOf(ProjectView view) =>
        view switch
        {
            ProjectView.Open or ProjectView.All => ProjectOrder.OpenFirst,
            ProjectView.Completed or ProjectView.Cancelled =>
                ProjectOrder.CompletedDesc,
            ProjectView.HighPriority => ProjectOrder.UpdatedDesc,
            _ => ProjectOrder.PriorityThenUpdatedDesc,
        };

    // The dashboard panel whose count the tile for this view shows, when there
    // is one.
    public static DashboardPanel? PanelOf(ProjectView view) =>
        view switch
        {
            ProjectView.Active => DashboardPanel.Active,
            ProjectView.Planned => DashboardPanel.Planned,
            ProjectView.Blocked => DashboardPanel.Blocked,
            ProjectView.HighPriority => DashboardPanel.HighPriority,
            ProjectView.Completed => DashboardPanel.Completed,
            ProjectView.Cancelled => DashboardPanel.Cancelled,
            ProjectView.Overdue => DashboardPanel.OverdueTasks,
            _ => null,
        };
}
