/*
 * Module Name
 *
 *      ProjectViewsFacts.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 6
 *
 * Abstract
 *
 *      The pure rules of the single-pane list: each view's filter, the tile
 *      views matching the dashboard's panels, and the open-first order with its
 *      paging.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using NashaLib.Logbook;
using Xunit;

namespace NashaLib.Tests;

public class ProjectViewsFacts
{
    private static readonly DateTimeOffset _t0 = new(
        2026,
        6,
        1,
        0,
        0,
        0,
        TimeSpan.Zero
    );

    private static ProjectRow Row(
        string id,
        ProjectStatus status,
        ProjectPriority priority,
        int updatedHour,
        int? completedHour = null
    ) =>
        new(
            id,
            status,
            priority,
            _t0.AddHours(updatedHour),
            completedHour is { } hour ? _t0.AddHours(hour) : null
        );

    [Fact]
    public void EveryTileViewUsesTheDashboardPanelsFilterSoACountAndItsListAgree()
    {
        foreach (
            ProjectView view in ProjectViews.All.Where(view =>
                ProjectViews.PanelOf(view) is not null
                && view != ProjectView.Overdue
            )
        )
        {
            ProjectFilter panel = ProjectSections.FilterOf(
                ProjectViews.PanelOf(view)!.Value
            );
            foreach (ProjectStatus status in Enum.GetValues<ProjectStatus>())
            {
                foreach (
                    ProjectPriority priority in Enum.GetValues<ProjectPriority>()
                )
                {
                    Assert.Equal(
                        panel.Matches(status, priority),
                        ProjectViews.FilterOf(view).Matches(status, priority)
                    );
                }
            }
        }
    }

    [Fact]
    public void OverdueIsNotAStoreFilter() =>
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ProjectViews.FilterOf(ProjectView.Overdue)
        );

    [Theory]
    [InlineData(
        ProjectView.Open,
        ProjectStatus.Active,
        ProjectPriority.Low,
        true
    )]
    [InlineData(
        ProjectView.Open,
        ProjectStatus.Cancelled,
        ProjectPriority.High,
        false
    )]
    [InlineData(
        ProjectView.All,
        ProjectStatus.Cancelled,
        ProjectPriority.Low,
        true
    )]
    [InlineData(
        ProjectView.HighPriority,
        ProjectStatus.Blocked,
        ProjectPriority.High,
        true
    )]
    [InlineData(
        ProjectView.HighPriority,
        ProjectStatus.Planned,
        ProjectPriority.Normal,
        false
    )]
    [InlineData(
        ProjectView.HighPriority,
        ProjectStatus.Complete,
        ProjectPriority.High,
        false
    )]
    [InlineData(
        ProjectView.Completed,
        ProjectStatus.Cancelled,
        ProjectPriority.Normal,
        false
    )]
    [InlineData(
        ProjectView.Completed,
        ProjectStatus.Complete,
        ProjectPriority.Normal,
        true
    )]
    [InlineData(
        ProjectView.Cancelled,
        ProjectStatus.Cancelled,
        ProjectPriority.Normal,
        true
    )]
    [InlineData(
        ProjectView.Active,
        ProjectStatus.Active,
        ProjectPriority.Normal,
        true
    )]
    [InlineData(
        ProjectView.Planned,
        ProjectStatus.Planned,
        ProjectPriority.High,
        true
    )]
    public void AViewMatchesTheProjectsItShould(
        ProjectView view,
        ProjectStatus status,
        ProjectPriority priority,
        bool expected
    ) =>
        Assert.Equal(
            expected,
            ProjectViews.FilterOf(view).Matches(status, priority)
        );

    [Fact]
    public void OpenFirstListsBlockedThenActiveThenPlannedByPriorityThenClosedWorkNewestCompletionFirst()
    {
        ProjectRow[] rows = new[]
        {
            Row(
                "done-old",
                ProjectStatus.Complete,
                ProjectPriority.High,
                updatedHour: 99,
                completedHour: 1
            ),
            Row("low", ProjectStatus.Planned, ProjectPriority.Low, 50),
            Row("normal", ProjectStatus.Planned, ProjectPriority.Normal, 10),
            Row("high", ProjectStatus.Planned, ProjectPriority.High, 5),
            Row("active-old", ProjectStatus.Active, ProjectPriority.Low, 20),
            Row("active-new", ProjectStatus.Active, ProjectPriority.Normal, 30),
            Row("blocked", ProjectStatus.Blocked, ProjectPriority.Low, 1),
            Row(
                "done-new",
                ProjectStatus.Cancelled,
                ProjectPriority.Low,
                2,
                completedHour: 8
            ),
        };

        ProjectSlice slice = ProjectSections.Page(
            rows,
            ProjectOrder.OpenFirst,
            null,
            100
        );

        Assert.Equal(
            [
                "blocked",
                "active-new",
                "active-old",
                "high",
                "normal",
                "low",
                "done-new",
                "done-old",
            ],
            slice.Ids
        );
        Assert.Null(slice.Next);
    }

    [Fact]
    public void OpenFirstPagesWithoutGapsOrRepeatsAcrossEveryGroupBoundary()
    {
        ProjectRow[] rows = new[]
        {
            Row("b", ProjectStatus.Blocked, ProjectPriority.Normal, 1),
            Row("a", ProjectStatus.Active, ProjectPriority.Normal, 1),
            Row("h", ProjectStatus.Planned, ProjectPriority.High, 1),
            Row("n1", ProjectStatus.Planned, ProjectPriority.Normal, 1),
            Row("n2", ProjectStatus.Planned, ProjectPriority.Normal, 1),
            Row("l", ProjectStatus.Planned, ProjectPriority.Low, 1),
            Row("c", ProjectStatus.Complete, ProjectPriority.Normal, 1),
        };

        List<string> seen = new System.Collections.Generic.List<string>();
        ProjectPosition? after = null;
        do
        {
            ProjectSlice slice = ProjectSections.Page(
                rows,
                ProjectOrder.OpenFirst,
                after,
                2
            );
            seen.AddRange(slice.Ids);
            after = slice.Next;
        } while (after is not null);

        // Equal times tie-break on the id, descending, as every order does.
        Assert.Equal(["b", "a", "h", "n2", "n1", "l", "c"], seen);
    }

    [Fact]
    public void NoRankIsAboveTheMaximumTheCursorAccepts()
    {
        foreach (ProjectStatus status in Enum.GetValues<ProjectStatus>())
        {
            foreach (
                ProjectPriority priority in Enum.GetValues<ProjectPriority>()
            )
            {
                int rank = ProjectSections
                    .PositionOf(
                        Row("x", status, priority, 1),
                        ProjectOrder.OpenFirst
                    )
                    .Rank;

                Assert.InRange(rank, 0, ProjectSections.MaxRank);
            }
        }
    }

    [Theory]
    [InlineData(ProjectView.Open, 10)]
    [InlineData(ProjectView.All, 10)]
    [InlineData(ProjectView.Planned, 10)]
    [InlineData(ProjectView.Completed, 10)]
    [InlineData(ProjectView.Cancelled, 10)]
    [InlineData(ProjectView.Active, 200)]
    [InlineData(ProjectView.Overdue, 200)]
    public void ViewPageSizesComeFromTheOptions(
        ProjectView view,
        int expected
    ) => Assert.Equal(expected, new LogbookOptions().PageSizeFor(view));
}
