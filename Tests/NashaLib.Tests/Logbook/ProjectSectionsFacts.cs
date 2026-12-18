/*
 * Module Name
 *
 *      ProjectSectionsFacts.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 6
 *
 * Abstract
 *
 *      The pure rules of the projects page: which section a project is in, the
 *      keyset paging both stores share, the options' sizes, and the start of
 *      the boat's day the overdue count filters on.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NashaLib.Common;
using NashaLib.Logbook;
using Xunit;

namespace NashaLib.Tests;

public class ProjectSectionsFacts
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
        int updatedHour,
        ProjectPriority priority = ProjectPriority.Normal,
        int? completedHour = null
    ) =>
        new(
            id,
            ProjectStatus.Complete,
            priority,
            _t0.AddHours(updatedHour),
            completedHour is { } hour ? _t0.AddHours(hour) : null
        );

    private static Project ProjectOf(
        ProjectStatus status,
        ProjectPriority priority
    ) =>
        new(
            "p",
            "nasha",
            "T",
            null,
            "Hull",
            priority,
            status,
            null,
            null,
            null,
            null,
            null,
            new AuditStamp("a", _t0, "a", _t0)
        );

    [Fact]
    public void EveryStatusAndPriorityIsInExactlyOneSectionAndItsFilterSaysSo()
    {
        foreach (ProjectStatus status in Enum.GetValues<ProjectStatus>())
        {
            foreach (
                ProjectPriority priority in Enum.GetValues<ProjectPriority>()
            )
            {
                Project project = ProjectOf(status, priority);
                List<ProjectSection> matching = ProjectSections
                    .All.Where(section =>
                        ProjectSections
                            .FilterOf(section)
                            .Matches(status, priority)
                    )
                    .ToList();

                Assert.Equal([ProjectSections.SectionOf(project)], matching);
            }
        }
    }

    [Theory]
    [InlineData(
        ProjectStatus.Blocked,
        ProjectPriority.High,
        ProjectSection.Blocked
    )]
    [InlineData(
        ProjectStatus.Active,
        ProjectPriority.High,
        ProjectSection.Active
    )]
    [InlineData(
        ProjectStatus.Planned,
        ProjectPriority.High,
        ProjectSection.HighPriority
    )]
    [InlineData(
        ProjectStatus.Planned,
        ProjectPriority.Normal,
        ProjectSection.Planned
    )]
    [InlineData(
        ProjectStatus.Planned,
        ProjectPriority.Low,
        ProjectSection.Planned
    )]
    [InlineData(
        ProjectStatus.Complete,
        ProjectPriority.High,
        ProjectSection.Completed
    )]
    [InlineData(
        ProjectStatus.Cancelled,
        ProjectPriority.High,
        ProjectSection.Completed
    )]
    public void SectionsFollowTheDecidedPrecedence(
        ProjectStatus status,
        ProjectPriority priority,
        ProjectSection expected
    ) =>
        Assert.Equal(
            expected,
            ProjectSections.SectionOf(ProjectOf(status, priority))
        );

    // The dashboard's panels keep PanelsFor's membership, so the two can't
    // drift apart.
    [Fact]
    public void ADashboardPanelsFilterAgreesWithPanelsFor()
    {
        DashboardPanel[] filtered = new[]
        {
            DashboardPanel.Active,
            DashboardPanel.Planned,
            DashboardPanel.Blocked,
            DashboardPanel.HighPriority,
            DashboardPanel.Completed,
            DashboardPanel.Cancelled,
            DashboardPanel.RecentlyUpdated,
        };
        foreach (ProjectStatus status in Enum.GetValues<ProjectStatus>())
        {
            foreach (
                ProjectPriority priority in Enum.GetValues<ProjectPriority>()
            )
            {
                IReadOnlySet<DashboardPanel> panels = LogbookRules.PanelsFor(
                    ProjectOf(status, priority),
                    overdueTasks: 0
                );
                foreach (DashboardPanel panel in filtered)
                {
                    Assert.Equal(
                        panels.Contains(panel),
                        ProjectSections
                            .FilterOf(panel)
                            .Matches(status, priority)
                    );
                }
            }
        }

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ProjectSections.FilterOf(DashboardPanel.OverdueTasks)
        );
    }

    [Fact]
    public void PagingRunsNewestFirstWithTheIdBreakingTies()
    {
        ProjectRow[] rows = new[]
        {
            Row("a", 5),
            Row("c", 5),
            Row("b", 5),
            Row("d", 9),
            Row("e", 1),
        };

        ProjectSlice slice = ProjectSections.Page(
            rows,
            ProjectOrder.UpdatedDesc,
            null,
            10
        );

        Assert.Equal(["d", "c", "b", "a", "e"], slice.Ids);
        Assert.Null(slice.Next);
    }

    [Fact]
    public void PriorityComesBeforeTheUpdateTimeAndCompletedFallsBackToTheUpdate()
    {
        ProjectRow[] rows = new[]
        {
            Row("low-new", 9, ProjectPriority.Low),
            Row("high-old", 1, ProjectPriority.High),
            Row("normal", 5),
        };
        ProjectRow[] completed = new[]
        {
            Row("by-update", 7),
            Row("by-completion", 1, completedHour: 8),
            Row("older", 2, completedHour: 3),
        };

        Assert.Equal(
            ["high-old", "normal", "low-new"],
            ProjectSections
                .Page(rows, ProjectOrder.PriorityThenUpdatedDesc, null, 10)
                .Ids
        );
        Assert.Equal(
            ["by-completion", "by-update", "older"],
            ProjectSections
                .Page(completed, ProjectOrder.CompletedDesc, null, 10)
                .Ids
        );
    }

    [Fact]
    public void NextPointsAtTheLastRowOfAFullPageOnlyWhenMoreRemain()
    {
        List<ProjectRow> rows = Enumerable
            .Range(0, 5)
            .Select(idx => Row($"p{idx}", idx))
            .ToList();

        ProjectSlice first = ProjectSections.Page(
            rows,
            ProjectOrder.UpdatedDesc,
            null,
            2
        );
        ProjectSlice second = ProjectSections.Page(
            rows,
            ProjectOrder.UpdatedDesc,
            first.Next,
            2
        );
        ProjectSlice third = ProjectSections.Page(
            rows,
            ProjectOrder.UpdatedDesc,
            second.Next,
            2
        );
        ProjectSlice exact = ProjectSections.Page(
            rows,
            ProjectOrder.UpdatedDesc,
            null,
            5
        );

        Assert.Equal(["p4", "p3"], first.Ids);
        Assert.Equal(["p2", "p1"], second.Ids);
        Assert.Equal(["p0"], third.Ids);
        Assert.NotNull(second.Next);
        Assert.Null(third.Next);
        Assert.Null(exact.Next);
        Assert.Empty(
            ProjectSections.Page(rows, ProjectOrder.UpdatedDesc, null, 0).Ids
        );
        Assert.Null(
            ProjectSections.Page(rows, ProjectOrder.UpdatedDesc, null, 0).Next
        );
        Assert.Empty(
            ProjectSections.Page([], ProjectOrder.UpdatedDesc, null, 3).Ids
        );
    }

    // A project changed between pages must not be skipped or shown twice
    // because of a position that no longer exists.
    [Fact]
    public void APositionThatNoLongerExistsStillSplitsTheListAtThatPoint()
    {
        ProjectRow[] rows = new[]
        {
            Row("a", 1),
            Row("b", 2),
            Row("c", 3),
            Row("d", 4),
        };
        ProjectPosition gone = new(0, _t0.AddHours(3), "c");

        Assert.Equal(
            ["b", "a"],
            ProjectSections
                .Page(
                    rows.Where(row => row.Id != "c"),
                    ProjectOrder.UpdatedDesc,
                    gone,
                    10
                )
                .Ids
        );
        Assert.Empty(
            ProjectSections
                .Page(
                    rows,
                    ProjectOrder.UpdatedDesc,
                    new ProjectPosition(0, _t0, "a"),
                    10
                )
                .Ids
        );
    }

    [Fact]
    public void ADefaultOptionsSetHasTheDocumentedSizes()
    {
        LogbookOptions options = new();

        Assert.Equal(
            (10, 10, 200, 100),
            (
                options.PlannedPageSize,
                options.CompletedPageSize,
                options.OpenSectionLimit,
                options.MaxPageSize
            )
        );
        Assert.Equal(
            [200, 200, 200, 10, 10],
            ProjectSections.All.Select(options.PageSizeFor)
        );
    }

    private static LogbookOptions Bind(
        params (string Key, string Value)[] settings
    )
    {
        Dictionary<string, string?> values = settings.ToDictionary(
            setting => $"Nasha:Logbook:{setting.Key}",
            setting => (string?)setting.Value
        );
        values[NashaOptions.EnvironmentKey] = "Local";
        IConfigurationRoot configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(values)
            .Build();
        using ServiceProvider services = new ServiceCollection()
            .AddNashaLib(configuration)
            .BuildServiceProvider();
        return services.GetRequiredService<IOptions<LogbookOptions>>().Value;
    }

    [Fact]
    public void ConfiguredSizesBind() =>
        Assert.Equal(
            25,
            Bind(
                ("PlannedPageSize", "25"),
                ("MaxPageSize", "50")
            ).PlannedPageSize
        );

    [Theory]
    [InlineData("PlannedPageSize", "0")]
    [InlineData("CompletedPageSize", "-1")]
    [InlineData("PlannedPageSize", "101")]
    [InlineData("MaxPageSize", "0")]
    [InlineData("MaxPageSize", "1001")]
    [InlineData("OpenSectionLimit", "0")]
    [InlineData("OpenSectionLimit", "1001")]
    public void ASizeOutsideItsRangeStopsStartup(string key, string value) =>
        Assert.Throws<OptionsValidationException>(() => Bind((key, value)));

    // The day's first instant: the instant before it is still yesterday, in
    // every kind of zone.
    [Theory]
    [InlineData("America/New_York", 2026, 12, 8)]
    [InlineData("America/New_York", 2026, 3, 8)]
    [InlineData("America/New_York", 2026, 11, 1)]
    [InlineData("America/Havana", 2026, 3, 8)]
    [InlineData("America/Havana", 2026, 11, 1)]
    [InlineData("Pacific/Auckland", 2026, 9, 27)]
    [InlineData("Asia/Kolkata", 2026, 1, 1)]
    [InlineData("UTC", 2026, 1, 1)]
    public void StartOfTodayIsTheFirstInstantOfTheBoatsDay(
        string zoneId,
        int year,
        int month,
        int day
    )
    {
        TimeZoneInfo zone = TimeZoneInfo.FindSystemTimeZoneById(zoneId);
        DateTime noon = TimeZoneInfo.ConvertTimeToUtc(
            new DateTime(year, month, day, 12, 0, 0, DateTimeKind.Unspecified),
            zone
        );
        BoatCalendar calendar = new(
            zone,
            new DateTimeOffset(noon, TimeSpan.Zero)
        );

        DateTimeOffset start = calendar.StartOfToday;

        Assert.Equal(calendar.Today, calendar.DayOf(start));
        Assert.Equal(
            calendar.Today.AddDays(-1),
            calendar.DayOf(start.AddTicks(-1))
        );
        Assert.True(start <= calendar.Now);
    }
}
