/*
 * Module Name
 *
 *      LogbookViewFacts.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 6
 *      docs/architecture/logbook/logbook.md section 5
 *
 * Abstract
 *
 *      The single-pane projects list through LogbookApi: the view filters,
 *      their order, exact totals that equal the dashboard's tile counts, paging
 *      by cursor, bad queries, forged cursors and the Crew money filter.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Logbook;
using Xunit;
using F = NashaLib.Tests.LogbookApiFixture;

namespace NashaLib.Tests;

public class LogbookViewFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static DateTimeOffset Day(int day) => F.Now.AddDays(day - 100);

    private static async Task<Project> AddAsync(
        F fixture,
        ProjectStatus status,
        ProjectPriority priority = ProjectPriority.Normal,
        int day = 0,
        int? completedDay = null,
        ProjectMoney? money = null,
        decimal? cost = null
    )
    {
        Project project = new(
            LogbookIds.NewId(),
            Vessels.Nasha,
            $"{status} {priority} {day}",
            null,
            "Rigging",
            priority,
            status,
            status == ProjectStatus.Blocked ? "Waiting for parts" : null,
            null,
            completedDay is { } done ? Day(done) : null,
            null,
            money,
            F.Stamp(F.OwnerId, Day(day))
        );
        Project stored = (await fixture.Store.CreateProjectAsync(project, None))
            .Value
            .Value;

        // What was spent comes from a note's cost, so a project with money gets
        // one.
        if ((cost ?? (money is null ? (decimal?)null : 1234.5m)) is { } spent)
        {
            ProjectNote note = new(
                LogbookIds.NewId(),
                project.VesselId,
                project.Id,
                "Parts.",
                Day(day),
                [],
                Role.Editor,
                F.Stamp(F.OwnerId, Day(day))
            )
            {
                Cost = spent,
            };
            await fixture.Store.CreateNoteAsync(note, None);
        }

        return stored;
    }

    private static Task<Result<ProjectListResponse>> ViewAsync(
        F fixture,
        NashaPrincipal principal,
        string? view,
        string? cursor = null,
        string? limit = null,
        string vessel = Vessels.Nasha
    ) =>
        fixture.Api.ListProjectsAsync(
            principal,
            new ListProjectsQuery(vessel)
            {
                View = view,
                Cursor = cursor,
                Limit = limit,
            },
            None
        );

    private static async Task<ProjectPaneResponse> PaneAsync(
        F fixture,
        string view,
        string? cursor = null,
        string? limit = null,
        NashaPrincipal? who = null
    ) =>
        (await ViewAsync(fixture, who ?? F.Crew, view, cursor, limit))
            .Value
            .Pane!;

    // 3 Blocked (one High), 12 Active, 2 Planned High, 25 Planned (even: Low,
    // odd: Normal), 30 closed (every fifth Cancelled).
    private static async Task<F> BusyBoatAsync()
    {
        F fixture = new();
        foreach (int dayIdx in Enumerable.Range(0, 12))
        {
            await AddAsync(
                fixture,
                ProjectStatus.Active,
                dayIdx == 3 ? ProjectPriority.High : ProjectPriority.Normal,
                dayIdx
            );
        }

        foreach (int dayIdx in Enumerable.Range(0, 3))
        {
            await AddAsync(
                fixture,
                ProjectStatus.Blocked,
                dayIdx == 0 ? ProjectPriority.High : ProjectPriority.Low,
                dayIdx
            );
        }

        foreach (int dayIdx in Enumerable.Range(0, 2))
        {
            await AddAsync(
                fixture,
                ProjectStatus.Planned,
                ProjectPriority.High,
                dayIdx
            );
        }

        foreach (int dayIdx in Enumerable.Range(0, 25))
        {
            await AddAsync(
                fixture,
                ProjectStatus.Planned,
                (ProjectPriority)(dayIdx % 2),
                dayIdx
            );
        }

        foreach (int dayIdx in Enumerable.Range(0, 30))
        {
            await AddAsync(
                fixture,
                dayIdx % 5 == 0
                    ? ProjectStatus.Cancelled
                    : ProjectStatus.Complete,
                day: 50,
                completedDay: dayIdx
            );
        }

        return fixture;
    }

    [Fact]
    public async Task TheDefaultPaneHasEveryBlockedActiveAndHighProjectThenOnePageOfPlanned()
    {
        F fixture = await BusyBoatAsync();

        ProjectPaneResponse pane = await PaneAsync(fixture, "open");

        // 3 + 12 + 2 leading projects, then the first 10 of the 25 other
        // Planned: 27 of 42 open.
        Assert.Equal(
            (ProjectView.Open, 42, 27),
            (pane.View, pane.Total, pane.Items.Count)
        );
        Assert.NotNull(pane.NextCursor);
        List<ProjectStatus> statuses = pane
            .Items.Select(item => item.Project.Status)
            .ToList();
        Assert.Equal(
            [3, 12, 12],
            [
                statuses.Count(status => status == ProjectStatus.Blocked),
                statuses.Count(status => status == ProjectStatus.Active),
                statuses.Count(status => status == ProjectStatus.Planned),
            ]
        );
        Assert.Equal(
            [
                ProjectStatus.Blocked,
                ProjectStatus.Active,
                ProjectStatus.Planned,
            ],
            statuses.Distinct()
        );
        // After the Active ones come Planned High, and only then the rest of
        // Planned, Normal before Low.
        List<ProjectPriority> planned = pane
            .Items.Where(item => item.Project.Status == ProjectStatus.Planned)
            .Select(item => item.Project.Priority)
            .ToList();
        Assert.Equal(planned.OrderByDescending(priority => priority), planned);
        Assert.All(pane.Items, item =>
            Assert.DoesNotContain(
                item.Project.Status,
                new[] { ProjectStatus.Complete, ProjectStatus.Cancelled }
            )
        );
        Assert.Equal(
            pane.Items.Count,
            pane.Items.Select(item => item.Project.Id).Distinct().Count()
        );
    }

    [Fact]
    public async Task LoadMoreOfTheOpenPaneFollowsTheCursorToTheLastPlannedProjectWithoutRepeats()
    {
        F fixture = await BusyBoatAsync();
        List<string> seen = new();
        string? cursor = null;
        int pages = 0;
        do
        {
            ProjectPaneResponse pane = await PaneAsync(fixture, "open", cursor);
            seen.AddRange(pane.Items.Select(item => item.Project.Id));
            cursor = pane.NextCursor;
            pages++;
            Assert.Equal(42, pane.Total);
        } while (cursor is not null);

        // 27, then 10, then 5.
        Assert.Equal(3, pages);
        Assert.Equal(42, seen.Count);
        Assert.Equal(42, seen.Distinct().Count());
    }

    [Fact]
    public async Task TheAllPaneContinuesFromOpenWorkIntoClosedWorkNewestCompletionFirst()
    {
        F fixture = await BusyBoatAsync();
        ProjectPaneResponse first = await PaneAsync(fixture, "all");
        ProjectPaneResponse rest = await PaneAsync(
            fixture,
            "all",
            first.NextCursor,
            "100"
        );

        // 17 leading projects and the first 10 of the other Planned; the
        // remaining 15 Planned and 30 closed follow.
        Assert.Equal(
            (72, 27, 45),
            (first.Total, first.Items.Count, rest.Items.Count)
        );
        Assert.Null(rest.NextCursor);
        Assert.DoesNotContain(first.Items, item =>
            item.Project.Status
                is ProjectStatus.Complete
                    or ProjectStatus.Cancelled
        );
        List<ProjectListItemResponse> closed = rest
            .Items.Where(item =>
                item.Project.Status
                    is ProjectStatus.Complete
                        or ProjectStatus.Cancelled
            )
            .ToList();
        Assert.Equal(30, closed.Count);
        Assert.Equal(
            rest.Items.TakeLast(30).Select(item => item.Project.Id),
            closed.Select(item => item.Project.Id)
        );
        Assert.Equal(
            closed
                .OrderByDescending(item => item.Project.CompletedDate)
                .Select(item => item.Project.Id),
            closed.Select(item => item.Project.Id)
        );
    }

    [Fact]
    public async Task EveryTileViewTotalEqualsTheDashboardCountAndTheOverdueViewItsProjectCount()
    {
        F fixture = await BusyBoatAsync();
        DateTimeOffset start = new BoatCalendar(
            TimeZoneInfo.FindSystemTimeZoneById(fixture.Settings.BoatTimeZone),
            F.Now
        ).StartOfToday;
        Project late = await AddAsync(
            fixture,
            ProjectStatus.Blocked,
            ProjectPriority.High,
            7
        );
        await fixture.Store.CreateTaskAsync(
            new ProjectTask(
                "late",
                Vessels.Nasha,
                late.Id,
                "late",
                ProjectTaskStatus.ToDo,
                start.AddDays(-1),
                null,
                null,
                F.Stamp(F.OwnerId, Day(1))
            ),
            None
        );
        DashboardResponse dashboard = (
            await fixture.Api.GetDashboardAsync(F.Crew, Vessels.Nasha, None)
        ).Value;

        foreach (ProjectView view in ProjectViews.All)
        {
            if (ProjectViews.PanelOf(view) is not { } panel)
            {
                continue;
            }

            ProjectPaneResponse pane = await PaneAsync(
                fixture,
                view.ToString()
            );
            Assert.Equal(
                dashboard.Panels.Single(entry => entry.Panel == panel).Total,
                pane.Total
            );
        }

        // Completed is the 24 Complete projects (not the 6 Cancelled); High
        // priority is open High whatever the status.
        Assert.Equal(24, (await PaneAsync(fixture, "completed")).Total);
        ProjectPaneResponse high = await PaneAsync(fixture, "highpriority");
        Assert.Equal(5, high.Total);
        Assert.Equal(
            new[]
            {
                ProjectStatus.Blocked,
                ProjectStatus.Active,
                ProjectStatus.Planned,
            }.Order(),
            high.Items.Select(item => item.Project.Status).Distinct().Order()
        );
        Assert.Equal(
            [late.Id],
            (await PaneAsync(fixture, "overdue")).Items.Select(item =>
                item.Project.Id
            )
        );

        // The Cancelled tile is the 6 Cancelled projects, a count with no list
        // on the dashboard.
        DashboardPanelResponse cancelled = dashboard.Panels.Single(entry =>
            entry.Panel == DashboardPanel.Cancelled
        );
        Assert.Equal((6, 0), (cancelled.Total, cancelled.Projects.Count));
        ProjectPaneResponse cancelledPane = await PaneAsync(
            fixture,
            "cancelled"
        );
        Assert.Equal(6, cancelledPane.Total);
        Assert.All(cancelledPane.Items, item =>
            Assert.Equal(ProjectStatus.Cancelled, item.Project.Status)
        );
    }

    [Fact]
    public async Task CancelledProjectsStayOutOfTheOtherCountsTheMoneyAndTheOverdueTasks()
    {
        F fixture = new();
        DateTimeOffset start = new BoatCalendar(
            TimeZoneInfo.FindSystemTimeZoneById(fixture.Settings.BoatTimeZone),
            F.Now
        ).StartOfToday;
        Project open = await AddAsync(
            fixture,
            ProjectStatus.Planned,
            money: new ProjectMoney(100m),
            cost: 10m
        );
        Project cancelled = await AddAsync(
            fixture,
            ProjectStatus.Cancelled,
            ProjectPriority.High,
            completedDay: 1,
            money: new ProjectMoney(900m),
            cost: 90m
        );
        await fixture.Store.CreateTaskAsync(
            new ProjectTask(
                "late",
                Vessels.Nasha,
                cancelled.Id,
                "late",
                ProjectTaskStatus.ToDo,
                start.AddDays(-3),
                null,
                null,
                F.Stamp(F.OwnerId, Day(1))
            ),
            None
        );

        DashboardResponse editor = (
            await fixture.Api.GetDashboardAsync(F.Editor, Vessels.Nasha, None)
        ).Value;
        DashboardResponse crew = (
            await fixture.Api.GetDashboardAsync(F.Crew, Vessels.Nasha, None)
        ).Value;

        foreach (DashboardResponse? dashboard in new[] { editor, crew })
        {
            Dictionary<DashboardPanel, int> totals =
                dashboard.Panels.ToDictionary(
                    panel => panel.Panel,
                    panel => panel.Total
                );
            Assert.Equal(1, totals[DashboardPanel.Cancelled]);
            Assert.Equal(1, totals[DashboardPanel.Planned]);
            Assert.Equal(
                (0, 0, 0, 0, 0),
                (
                    totals[DashboardPanel.Active],
                    totals[DashboardPanel.Blocked],
                    totals[DashboardPanel.HighPriority],
                    totals[DashboardPanel.Completed],
                    totals[DashboardPanel.OverdueTasks]
                )
            );
            Assert.Equal(0, dashboard.OverdueTaskCount);
            Assert.Empty(
                dashboard
                    .Panels.Single(panel =>
                        panel.Panel == DashboardPanel.Cancelled
                    )
                    .Projects
            );
        }

        Assert.Equal(
            new DashboardMoneyResponse("USD", 100m, 10m, 1, 0m),
            Assert.Single(editor.Money!)
        );
        Assert.Null(crew.Money);
        Assert.Equal(
            2,
            editor
                .Panels.Single(panel =>
                    panel.Panel == DashboardPanel.RecentlyUpdated
                )
                .Total
        );
        Assert.Equal(
            open.Id,
            Assert
                .Single(
                    editor
                        .Panels.Single(panel =>
                            panel.Panel == DashboardPanel.Planned
                        )
                        .Projects
                )
                .Id
        );
        Assert.All(
            (await PaneAsync(fixture, "cancelled", who: F.Crew)).Items,
            item => Assert.Null(item.Project.Money)
        );
    }

    [Fact]
    public async Task EachStatusViewHoldsOnlyThatStatusWithItsExactTotal()
    {
        F fixture = await BusyBoatAsync();

        foreach (
            (string? view, ProjectStatus status, int total) in new[]
            {
                ("planned", ProjectStatus.Planned, 27),
                ("blocked", ProjectStatus.Blocked, 3),
                ("active", ProjectStatus.Active, 12),
                ("cancelled", ProjectStatus.Cancelled, 6),
                ("completed", ProjectStatus.Complete, 24),
            }
        )
        {
            ProjectPaneResponse pane = await PaneAsync(fixture, view);
            Assert.Equal(total, pane.Total);
            Assert.All(pane.Items, item =>
                Assert.Equal(status, item.Project.Status)
            );
        }

        Assert.Equal(12, (await PaneAsync(fixture, "active")).Total);
    }

    [Fact]
    public async Task ATileOfOpenWorkCarriesEveryProjectUpToTheLimitAndAClosedOneOnlyItsPage()
    {
        F fixture = await BusyBoatAsync();

        Assert.Equal(12, (await PaneAsync(fixture, "active")).Items.Count);
        Assert.Equal(10, (await PaneAsync(fixture, "completed")).Items.Count);
        Assert.Equal(10, (await PaneAsync(fixture, "planned")).Items.Count);
        Assert.NotNull((await PaneAsync(fixture, "completed")).NextCursor);
        Assert.Null((await PaneAsync(fixture, "active")).NextCursor);

        fixture.Settings.OpenSectionLimit = 5;
        ProjectPaneResponse first = await PaneAsync(fixture, "active");
        ProjectPaneResponse rest = await PaneAsync(
            fixture,
            "active",
            first.NextCursor
        );
        Assert.Equal(
            (12, 5, 5),
            (first.Total, first.Items.Count, rest.Items.Count)
        );
        Assert.Empty(
            first
                .Items.Select(item => item.Project.Id)
                .Intersect(rest.Items.Select(item => item.Project.Id))
        );
    }

    [Fact]
    public async Task TheOverdueViewPagesLikeTheOthersAndLeavesOutClosedProjects()
    {
        F fixture = new();
        fixture.Settings.OpenSectionLimit = 2;
        DateTimeOffset start = new BoatCalendar(
            TimeZoneInfo.FindSystemTimeZoneById(fixture.Settings.BoatTimeZone),
            F.Now
        ).StartOfToday;
        foreach (int dayIdx in Enumerable.Range(0, 3))
        {
            Project project = await AddAsync(
                fixture,
                ProjectStatus.Active,
                day: dayIdx
            );
            await fixture.Store.CreateTaskAsync(
                new ProjectTask(
                    $"t{dayIdx}",
                    Vessels.Nasha,
                    project.Id,
                    "x",
                    ProjectTaskStatus.ToDo,
                    start.AddDays(-1),
                    null,
                    null,
                    F.Stamp(F.OwnerId, Day(1))
                ),
                None
            );
        }

        Project closed = await AddAsync(
            fixture,
            ProjectStatus.Complete,
            completedDay: 1
        );
        await fixture.Store.CreateTaskAsync(
            new ProjectTask(
                "c",
                Vessels.Nasha,
                closed.Id,
                "x",
                ProjectTaskStatus.ToDo,
                start.AddDays(-9),
                null,
                null,
                F.Stamp(F.OwnerId, Day(1))
            ),
            None
        );

        ProjectPaneResponse first = await PaneAsync(fixture, "overdue");
        ProjectPaneResponse second = await PaneAsync(
            fixture,
            "overdue",
            first.NextCursor
        );

        Assert.Equal(
            (3, 2, 1),
            (first.Total, first.Items.Count, second.Items.Count)
        );
        Assert.Null(second.NextCursor);
        Assert.DoesNotContain(
            closed.Id,
            first.Items.Concat(second.Items).Select(item => item.Project.Id)
        );
    }

    [Fact]
    public async Task AnExplicitLimitIsHonouredAndCutToTheMaximum()
    {
        F fixture = await BusyBoatAsync();

        Assert.Equal(
            4,
            (await PaneAsync(fixture, "open", limit: "4")).Items.Count
        );
        Assert.Equal(
            42,
            (await PaneAsync(fixture, "open", limit: "1000")).Items.Count
        );
        fixture.Settings.MaxPageSize = 7;
        Assert.Equal(
            7,
            (await PaneAsync(fixture, "open", limit: "1000")).Items.Count
        );
    }

    [Theory]
    [InlineData("OPEN")]
    [InlineData("highPriority")]
    [InlineData("Overdue")]
    public async Task ViewNamesIgnoreCase(string view) =>
        Assert.True((await ViewAsync(new F(), F.Crew, view)).IsSuccess);

    public static TheoryData<
        string?,
        string?,
        string?,
        string?,
        string
    > BadQueries() =>
        new()
        {
            { "everything", null, null, null, "view" },
            { "7", null, null, null, "view" },
            { "open", "planned", null, null, "view" },
            { "open", null, "abc", null, "cursor" },
            { "open", null, "e30", null, "cursor" },
            { "open", null, null, "0", "limit" },
            { "open", null, null, "ten", "limit" },
            { "open", null, null, "99999999999", "limit" },
        };

    [Theory]
    [MemberData(nameof(BadQueries))]
    public async Task ABadQueryIsA400NamingTheField(
        string? view,
        string? section,
        string? cursor,
        string? limit,
        string field
    )
    {
        F fixture = new();
        Result<ProjectListResponse> result =
            await fixture.Api.ListProjectsAsync(
                F.Crew,
                new ListProjectsQuery(Vessels.Nasha)
                {
                    View = view,
                    Section = section,
                    Cursor = cursor,
                    Limit = limit,
                },
                None
            );

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
        Assert.Contains(field, result.Error!.FieldErrors!.Keys);
    }

    [Fact]
    public async Task AViewCursorIsOnlyGoodForItsViewAndVesselAndNeverForASectionOfTheSameName()
    {
        F fixture = await BusyBoatAsync();
        string open = (await PaneAsync(fixture, "open")).NextCursor!;
        string completed = (await PaneAsync(fixture, "completed")).NextCursor!;
        string section = (
            await fixture.Api.ListProjectsAsync(
                F.Crew,
                new ListProjectsQuery(Vessels.Nasha) { Section = "completed" },
                None
            )
        )
            .Value
            .Sections[0]
            .NextCursor!;

        Assert.True((await ViewAsync(fixture, F.Crew, "open", open)).IsSuccess);
        Assert.Equal(
            ErrorKind.Validation,
            (await ViewAsync(fixture, F.Crew, "all", open)).Error?.Kind
        );
        Assert.Equal(
            ErrorKind.Validation,
            (await ViewAsync(fixture, F.Crew, "open", completed)).Error?.Kind
        );
        Assert.Equal(
            ErrorKind.Validation,
            (await ViewAsync(fixture, F.Crew, "completed", section)).Error?.Kind
        );
        Assert.Equal(
            ErrorKind.Validation,
            (
                await fixture.Api.ListProjectsAsync(
                    F.Crew,
                    new ListProjectsQuery(Vessels.Nasha)
                    {
                        Section = "completed",
                        Cursor = completed,
                    },
                    None
                )
            )
                .Error
                ?.Kind
        );
        Assert.Equal(
            ErrorKind.Validation,
            (
                await ViewAsync(
                    fixture,
                    F.Crew,
                    "completed",
                    ProjectCursor.Encode(
                        Vessels.Sim,
                        ProjectView.Completed,
                        new ProjectPosition(0, Day(1), "p1")
                    )
                )
            )
                .Error
                ?.Kind
        );
    }

    [Fact]
    public async Task ARankPastTheLargestIsRefusedAndTheLargestIsAccepted()
    {
        F fixture = new();

        Assert.True(
            (
                await ViewAsync(
                    fixture,
                    F.Crew,
                    "open",
                    ProjectCursor.Encode(
                        Vessels.Nasha,
                        ProjectView.Open,
                        new ProjectPosition(
                            ProjectSections.MaxRank,
                            Day(1),
                            "p1"
                        )
                    )
                )
            ).IsSuccess
        );
        Assert.Equal(
            ErrorKind.Validation,
            (
                await ViewAsync(
                    fixture,
                    F.Crew,
                    "open",
                    ProjectCursor.Encode(
                        Vessels.Nasha,
                        ProjectView.Open,
                        new ProjectPosition(
                            ProjectSections.MaxRank + 1,
                            Day(1),
                            "p1"
                        )
                    )
                )
            )
                .Error
                ?.Kind
        );
    }

    [Fact]
    public async Task TheRoleAndVesselAreCheckedBeforeTheViewIsLookedAt()
    {
        F fixture = new();

        Assert.Equal(
            ErrorKind.Forbidden,
            (
                await ViewAsync(
                    fixture,
                    F.As(LogbookCaller.Anonymous),
                    "bogus",
                    "bogus",
                    "bogus"
                )
            )
                .Error
                ?.Kind
        );
        Assert.Equal(
            ErrorKind.Forbidden,
            (await ViewAsync(fixture, F.As(LogbookCaller.Guest), "bogus"))
                .Error
                ?.Kind
        );
        Assert.Equal(
            ErrorKind.NotFound,
            (await ViewAsync(fixture, F.Crew, "bogus", vessel: F.UnknownVessel))
                .Error
                ?.Kind
        );
        Assert.Equal(
            ErrorKind.Forbidden,
            (await ViewAsync(fixture, F.Crew, "open", vessel: Vessels.Sim))
                .Error
                ?.Kind
        );
    }

    [Theory]
    [InlineData(LogbookCaller.Crew, false)]
    [InlineData(LogbookCaller.Editor, true)]
    [InlineData(LogbookCaller.Owner, true)]
    public async Task MoneyIsLeftOutOfEveryViewAndEveryLoadMoreForThoseWhoMayNotSeeIt(
        LogbookCaller caller,
        bool seesMoney
    )
    {
        F fixture = new();
        ProjectMoney money = new(98765.43m);
        foreach (
            ProjectStatus status in new[]
            {
                ProjectStatus.Blocked,
                ProjectStatus.Active,
                ProjectStatus.Complete,
            }
        )
        {
            await AddAsync(
                fixture,
                status,
                money: money,
                completedDay: status == ProjectStatus.Complete ? 1 : null
            );
        }

        foreach (int dayIdx in Enumerable.Range(0, 4))
        {
            await AddAsync(
                fixture,
                ProjectStatus.Planned,
                ProjectPriority.Normal,
                dayIdx,
                money: money
            );
        }

        fixture.Settings.PlannedPageSize = 2;
        ProjectPaneResponse first = await PaneAsync(
            fixture,
            "open",
            who: F.As(caller)
        );
        ProjectPaneResponse more = await PaneAsync(
            fixture,
            "open",
            first.NextCursor,
            who: F.As(caller)
        );
        ProjectPaneResponse all = await PaneAsync(
            fixture,
            "all",
            limit: "100",
            who: F.As(caller)
        );

        Assert.NotNull(first.NextCursor);
        foreach (ProjectPaneResponse? response in new[] { first, more, all })
        {
            string json = JsonSerializer.Serialize(
                response,
                new JsonSerializerOptions(JsonSerializerDefaults.Web)
            );
            Assert.Equal(
                seesMoney,
                json.Contains("98765.43", StringComparison.Ordinal)
            );
            Assert.Equal(
                seesMoney,
                json.Contains("1234.5", StringComparison.Ordinal)
            );
            Assert.All(response.Items, item =>
                Assert.Equal(seesMoney, item.Project.Money is not null)
            );
        }
    }

    [Fact]
    public async Task EachViewItemCarriesItsTasksAndCountsWhateverPageItCameIn()
    {
        F fixture = new();
        fixture.Settings.PlannedPageSize = 1;
        LogbookSeed seed = await fixture.SeedAsync();
        Project newer = await AddAsync(
            fixture,
            ProjectStatus.Planned,
            day: 100
        );
        await fixture.Store.CreateTaskAsync(
            new ProjectTask(
                "t2",
                Vessels.Nasha,
                newer.Id,
                "Order the part",
                ProjectTaskStatus.ToDo,
                null,
                null,
                null,
                F.Stamp(F.OwnerId, Day(1))
            ),
            None
        );

        ProjectPaneResponse first = await PaneAsync(fixture, "planned");
        ProjectPaneResponse second = await PaneAsync(
            fixture,
            "planned",
            first.NextCursor
        );

        Assert.Equal(
            "Order the part",
            first.Items.Single().Tasks.Single().Name
        );
        ProjectListItemResponse item = second.Items.Single();
        Assert.Equal(seed.Project.Value.Id, item.Project.Id);
        Assert.Equal(1, item.NoteCount);
    }

    [Fact]
    public async Task TheSectionQueryAndItsResponseAreUnchanged()
    {
        F fixture = await BusyBoatAsync();

        ProjectListResponse list = (
            await fixture.Api.ListProjectsAsync(
                F.Crew,
                new ListProjectsQuery(Vessels.Nasha),
                None
            )
        ).Value;

        Assert.Null(list.Pane);
        Assert.Equal(5, list.Sections.Count);
        Assert.Empty((await ViewAsync(fixture, F.Crew, "open")).Value.Sections);
    }
}
