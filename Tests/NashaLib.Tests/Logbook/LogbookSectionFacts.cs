/*
 * Module Name
 *
 *      LogbookSectionFacts.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 6
 *      docs/architecture/logbook/logbook.md section 5
 *
 * Abstract
 *
 *      The projects page's sections, cursors and "load more" through
 *      LogbookApi, and the dashboard's counts: sizes, order, accurate totals,
 *      bad queries, forged cursors and the Crew money filter.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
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

public class LogbookSectionFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static DateTimeOffset Day(int day) => F.Now.AddDays(day - 100);

    private static async Task<Project> AddAsync(
        F fixture,
        ProjectStatus status,
        ProjectPriority priority = ProjectPriority.Normal,
        int day = 0,
        int? completedDay = null,
        string vesselId = Vessels.Nasha,
        ProjectMoney? money = null,
        decimal? cost = null
    )
    {
        Project project = new(
            LogbookIds.NewId(),
            vesselId,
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

    private static Task<Result<ProjectListResponse>> ListAsync(
        F fixture,
        NashaPrincipal principal,
        string? section = null,
        string? cursor = null,
        string? limit = null,
        string vessel = Vessels.Nasha
    ) =>
        fixture.Api.ListProjectsAsync(
            principal,
            new ListProjectsQuery(vessel)
            {
                Section = section,
                Cursor = cursor,
                Limit = limit,
            },
            None
        );

    private static async Task<F> BusyBoatAsync()
    {
        F fixture = new();
        foreach (int dayIdx in Enumerable.Range(0, 12))
        {
            await AddAsync(fixture, ProjectStatus.Active, day: dayIdx);
        }

        foreach (int dayIdx in Enumerable.Range(0, 3))
        {
            await AddAsync(fixture, ProjectStatus.Blocked, day: dayIdx);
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
    public async Task EverySectionComesBackInOrderWithAnAccurateTotalAndTheFirstPageSizes()
    {
        F fixture = await BusyBoatAsync();

        ProjectListResponse list = (await ListAsync(fixture, F.Crew)).Value;

        Assert.Equal(
            [
                ProjectSection.Blocked,
                ProjectSection.Active,
                ProjectSection.HighPriority,
                ProjectSection.Planned,
                ProjectSection.Completed,
            ],
            list.Sections.Select(section => section.Section)
        );
        Assert.Equal(
            [3, 12, 2, 25, 30],
            list.Sections.Select(section => section.Total)
        );

        // Blocked, Active and High priority come whole; Planned and Completed
        // show only their first page.
        Assert.Equal(
            [3, 12, 2, 10, 10],
            list.Sections.Select(section => section.Items.Count)
        );
        Assert.Equal(
            [false, false, false, true, true],
            list.Sections.Select(section => section.NextCursor is not null)
        );
        Assert.Equal(72, list.Sections.Sum(section => section.Total));
        Assert.Equal(
            list.AllItems().Count,
            list.AllItems().Select(item => item.Project.Id).Distinct().Count()
        );
    }

    [Fact]
    public async Task EachSectionIsInItsOwnOrder()
    {
        F fixture = await BusyBoatAsync();

        ProjectListResponse list = (await ListAsync(fixture, F.Crew)).Value;

        // Active: latest update first. Planned: High is its own section, so
        // Normal comes before Low, each latest update first.
        Assert.Equal(
            list.Sections[1]
                .Items.OrderByDescending(item => item.Project.UpdatedAt)
                .Select(item => item.Project.Id),
            list.Sections[1].Items.Select(item => item.Project.Id)
        );
        Assert.Equal(
            list.Sections[3]
                .Items.OrderByDescending(item => item.Project.Priority)
                .ThenByDescending(item => item.Project.UpdatedAt)
                .Select(item => item.Project.Id),
            list.Sections[3].Items.Select(item => item.Project.Id)
        );
        Assert.All(list.Sections[3].Items, item =>
            Assert.NotEqual(ProjectPriority.High, item.Project.Priority)
        );

        // Completed: newest completion first, Cancelled alongside.
        Assert.Equal(
            list.Sections[4]
                .Items.OrderByDescending(item => item.Project.CompletedDate)
                .Select(item => item.Project.Id),
            list.Sections[4].Items.Select(item => item.Project.Id)
        );
        Assert.Contains(list.Sections[4].Items, item =>
            item.Project.Status
                is ProjectStatus.Complete
                    or ProjectStatus.Cancelled
        );
    }

    [Fact]
    public async Task LoadMoreFollowsTheCursorToTheEndWithoutRepeatsAndOnlyThatSection()
    {
        F fixture = await BusyBoatAsync();
        List<string> ids = new();
        string? cursor = null;
        int pages = 0;
        do
        {
            ProjectListResponse page = (
                await ListAsync(fixture, F.Crew, "completed", cursor)
            ).Value;

            ProjectSectionResponse section = Assert.Single(page.Sections);
            Assert.Equal(ProjectSection.Completed, section.Section);
            Assert.Equal(30, section.Total);
            ids.AddRange(section.Items.Select(item => item.Project.Id));
            cursor = section.NextCursor;
            pages++;
        } while (cursor is not null);

        Assert.Equal((30, 3), (ids.Distinct().Count(), pages));
        ProjectSectionResponse all = (
            await ListAsync(fixture, F.Crew, "completed", limit: "100")
        )
            .Value
            .Sections[0];
        Assert.Equal(ids, all.Items.Select(item => item.Project.Id));
        Assert.Null(all.NextCursor);
    }

    [Fact]
    public async Task ALimitSetsThePageSizeAndIsCutToTheConfiguredMaximum()
    {
        F fixture = await BusyBoatAsync();
        fixture.Settings.MaxPageSize = 7;

        Assert.Equal(
            4,
            (await ListAsync(fixture, F.Crew, "planned", limit: "4"))
                .Value
                .Sections[0]
                .Items
                .Count
        );
        Assert.Equal(
            7,
            (await ListAsync(fixture, F.Crew, "planned", limit: "1000"))
                .Value
                .Sections[0]
                .Items
                .Count
        );
        Assert.Equal(
            7,
            (await ListAsync(fixture, F.Crew, "planned", limit: "7"))
                .Value
                .Sections[0]
                .Items
                .Count
        );
        Assert.Equal(
            25,
            (await ListAsync(fixture, F.Crew, "planned", limit: "1000"))
                .Value
                .Sections[0]
                .Total
        );
    }

    [Fact]
    public async Task AnOpenSectionPastTheSizeLimitGetsACursorAndTheRestLoadsOnRequest()
    {
        F fixture = await BusyBoatAsync();
        fixture.Settings.OpenSectionLimit = 5;

        ProjectSectionResponse first = (await ListAsync(fixture, F.Crew))
            .Value
            .Sections[1];
        ProjectSectionResponse rest = (
            await ListAsync(fixture, F.Crew, "active", first.NextCursor)
        )
            .Value
            .Sections[0];

        Assert.Equal((12, 5), (first.Total, first.Items.Count));
        Assert.NotNull(first.NextCursor);
        Assert.Equal(5, rest.Items.Count);
        Assert.Empty(
            first
                .Items.Select(item => item.Project.Id)
                .Intersect(rest.Items.Select(item => item.Project.Id))
        );
    }

    [Theory]
    [InlineData("Completed")]
    [InlineData("completed")]
    [InlineData("COMPLETED")]
    [InlineData("highPriority")]
    public async Task SectionNamesIgnoreCase(string section) =>
        Assert.True((await ListAsync(new F(), F.Crew, section)).IsSuccess);

    public static TheoryData<string?, string?, string?, string> BadQueries() =>
        new()
        {
            { "everything", null, null, "section" },
            { "7", null, null, "section" },
            { "", "x", null, "cursor" },
            { null, "abc", null, "cursor" },
            { null, null, "10", "limit" },
            { "planned", null, "0", "limit" },
            { "planned", null, "-5", "limit" },
            { "planned", null, "ten", "limit" },
            { "planned", null, "1.5", "limit" },
            { "planned", null, "99999999999", "limit" },
            { "planned", "###", null, "cursor" },
            { "planned", "e30", null, "cursor" },
        };

    [Theory]
    [MemberData(nameof(BadQueries))]
    public async Task ABadQueryIsA400NamingTheField(
        string? section,
        string? cursor,
        string? limit,
        string field
    )
    {
        Result<ProjectListResponse> result = await ListAsync(
            new F(),
            F.Crew,
            section,
            cursor,
            limit
        );

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
        Assert.Contains(field, result.Error!.FieldErrors!.Keys);
    }

    private static string CursorFor(
        string section,
        string vessel = Vessels.Nasha
    )
    {
        ProjectSection parsed = Enum.Parse<ProjectSection>(
            section,
            ignoreCase: true
        );
        return ProjectCursor.Encode(
            vessel,
            parsed,
            new ProjectPosition(0, Day(10), "p1")
        );
    }

    private static string Raw(string json) =>
        Convert
            .ToBase64String(Encoding.UTF8.GetBytes(json))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');

    public static TheoryData<string> ForgedCursors() =>
        new()
        {
            { CursorFor("planned").Remove(CursorFor("planned").Length - 3) },
            { CursorFor("planned") + "A" },
            { CursorFor("planned").Replace('e', 'f') },
            { new string('A', ProjectCursor.MaxLength + 1) },
            { Raw("[]") },
            { Raw("null") },
            {
                Raw(
                    """{"Vessel":"nasha","Scope":"section:Planned","Rank":9,"Ticks":1,"Id":"p1"}"""
                )
            },
            {
                Raw(
                    """{"Vessel":"nasha","Scope":"section:Planned","Rank":0,"Ticks":-1,"Id":"p1"}"""
                )
            },
            {
                Raw(
                    """{"Vessel":"nasha","Scope":"section:Planned","Rank":0,"Ticks":9223372036854775807,"Id":"p1"}"""
                )
            },
            {
                Raw(
                    """{"Vessel":"nasha","Scope":"section:Planned","Rank":0,"Ticks":1,"Id":""}"""
                )
            },
            {
                Raw(
                    """{"Vessel":"nasha","Scope":"section:Planned","Rank":0,"Ticks":1}"""
                )
            },
            {
                Raw(
                    """{"v":1,"vessel":"nasha","section":"nonsense","Rank":0,"Ticks":1,"Id":"p1"}"""
                )
            },
            {
                Raw(
                    """{"Vessel":"nasha","Scope":"section:Planned","Rank":"0","Ticks":1,"Id":"p1"}"""
                )
            },
            {
                Raw(
                    """{"Vessel":"nasha","Scope":"section:Planned","Rank":0,"Ticks":1,"Id":"p1"""
                )
            },
        };

    [Fact]
    public async Task ACursorWithoutAVersionStillOpensTheListItWasIssuedFor()
    {
        string cursor = Raw(
            """{"Vessel":"nasha","Scope":"section:Planned","Rank":0,"Ticks":1,"Id":"p1"}"""
        );

        Assert.True(
            (await ListAsync(new F(), F.Crew, "planned", cursor)).IsSuccess
        );
    }

    [Theory]
    [MemberData(nameof(ForgedCursors))]
    public async Task AForgedOrDamagedCursorIsA400NeverACrash(string cursor)
    {
        Result<ProjectListResponse> result = await ListAsync(
            new F(),
            F.Crew,
            "planned",
            cursor
        );

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
    }

    [Fact]
    public async Task ACursorIsOnlyGoodForTheVesselAndSectionItWasIssuedFor()
    {
        F fixture = await BusyBoatAsync();
        await AddAsync(fixture, ProjectStatus.Complete, vesselId: Vessels.Sim);
        string planned = (await ListAsync(fixture, F.Crew, "planned"))
            .Value
            .Sections[0]
            .NextCursor!;

        Assert.True(
            (await ListAsync(fixture, F.Crew, "planned", planned)).IsSuccess
        );
        Assert.Equal(
            ErrorKind.Validation,
            (await ListAsync(fixture, F.Crew, "completed", planned)).Error?.Kind
        );

        // Another vessel's cursor on this vessel, and this vessel's on another
        // (the simulated one, which needs an Editor).
        string foreign = CursorFor("planned", Vessels.Sim);
        Assert.Equal(
            ErrorKind.Validation,
            (await ListAsync(fixture, F.Crew, "planned", foreign)).Error?.Kind
        );
        Assert.Equal(
            ErrorKind.Validation,
            (
                await ListAsync(
                    fixture,
                    F.Editor,
                    "planned",
                    planned,
                    vessel: Vessels.Sim
                )
            )
                .Error
                ?.Kind
        );
    }

    [Fact]
    public async Task TheRoleAndVesselAreCheckedBeforeTheQueryIsLookedAt()
    {
        F fixture = new();

        Assert.Equal(
            ErrorKind.Forbidden,
            (
                await ListAsync(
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
            ErrorKind.NotFound,
            (
                await ListAsync(
                    fixture,
                    F.As(LogbookCaller.Guest),
                    "bogus",
                    "bogus",
                    "bogus"
                )
            )
                .Error
                ?.Kind
        );
        Assert.Equal(
            ErrorKind.NotFound,
            (
                await ListAsync(
                    fixture,
                    F.Crew,
                    "bogus",
                    "bogus",
                    "bogus",
                    vessel: F.UnknownVessel
                )
            )
                .Error
                ?.Kind
        );
        Assert.Equal(
            ErrorKind.NotFound,
            (await ListAsync(fixture, F.Crew, "planned", vessel: Vessels.Sim))
                .Error
                ?.Kind
        );
    }

    [Theory]
    [InlineData(LogbookCaller.Crew, false)]
    [InlineData(LogbookCaller.Editor, true)]
    [InlineData(LogbookCaller.Owner, true)]
    public async Task MoneyIsLeftOutOfEverySectionAndEveryLoadMoreForThoseWhoMayNotSeeIt(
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
            await AddAsync(fixture, status, money: money);
        }

        foreach (int dayIdx in Enumerable.Range(0, 3))
        {
            await AddAsync(
                fixture,
                ProjectStatus.Planned,
                ProjectPriority.High,
                dayIdx,
                money: money
            );
            await AddAsync(
                fixture,
                ProjectStatus.Planned,
                ProjectPriority.Normal,
                dayIdx,
                money: money
            );
        }

        fixture.Settings.PlannedPageSize = 2;
        ProjectListResponse first = (
            await ListAsync(fixture, F.As(caller))
        ).Value;
        ProjectListResponse more = (
            await ListAsync(
                fixture,
                F.As(caller),
                "planned",
                first.Sections[3].NextCursor
            )
        ).Value;

        Assert.NotNull(first.Sections[3].NextCursor);
        foreach (ProjectListResponse? response in new[] { first, more })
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
            Assert.All(response.AllItems(), item =>
                Assert.Equal(seesMoney, item.Project.Money is not null)
            );
        }
    }

    [Fact]
    public async Task EachItemCarriesItsTasksAndCountsWhetherItCameInTheFirstPageOrALaterOne()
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

        ProjectSectionResponse first = (
            await ListAsync(fixture, F.Crew, "planned")
        )
            .Value
            .Sections[0];
        ProjectSectionResponse second = (
            await ListAsync(fixture, F.Crew, "planned", first.NextCursor)
        )
            .Value
            .Sections[0];
        ProjectListItemResponse editor = (
            await ListAsync(fixture, F.Editor, "planned", first.NextCursor)
        )
            .Value.Sections[0]
            .Items.Single();

        Assert.Equal(newer.Id, first.Items.Single().Project.Id);
        Assert.Equal(
            "Order the part",
            first.Items.Single().Tasks.Single().Name
        );
        ProjectListItemResponse item = second.Items.Single();
        Assert.Equal(seed.Project.Value.Id, item.Project.Id);
        Assert.Equal(
            (1, 1, 1, 0),
            (
                item.TasksTotal,
                item.NoteCount,
                item.PhotoCount,
                item.DocumentCount
            )
        );
        Assert.Equal((1, 1), (editor.PhotoCount, editor.DocumentCount));
    }

    // ---- Dashboard counts ----

    [Fact]
    public async Task DashboardTotalsAreAccurateBeyondThePanelSizeAndMatchTheSections()
    {
        F fixture = await BusyBoatAsync();
        await AddAsync(fixture, ProjectStatus.Complete, completedDay: 1);

        DashboardResponse dashboard = (
            await fixture.Api.GetDashboardAsync(F.Crew, Vessels.Nasha, None)
        ).Value;
        ProjectListResponse list = (await ListAsync(fixture, F.Crew)).Value;

        Dictionary<DashboardPanel, int> totals = dashboard.Panels.ToDictionary(
            panel => panel.Panel,
            panel => panel.Total
        );
        Assert.Equal(12, totals[DashboardPanel.Active]);
        Assert.Equal(27, totals[DashboardPanel.Planned]);
        Assert.Equal(3, totals[DashboardPanel.Blocked]);
        Assert.Equal(73, totals[DashboardPanel.RecentlyUpdated]);

        // The dashboard's Completed counts Complete only; the page's Completed
        // section adds Cancelled.
        Assert.Equal(25, totals[DashboardPanel.Completed]);
        Assert.Equal(2, totals[DashboardPanel.HighPriority]);
        Assert.Equal(31, list.Sections[4].Total);
        Assert.Equal(
            LogbookLimits.DashboardPanelSize,
            dashboard
                .Panels.Single(panel => panel.Panel == DashboardPanel.Planned)
                .Projects.Count
        );
    }

    [Fact]
    public async Task OverdueTasksAreCountedPerTaskForOpenProjectsOnly()
    {
        F fixture = new();
        DateTimeOffset start = new BoatCalendar(
            TimeZoneInfo.FindSystemTimeZoneById(fixture.Settings.BoatTimeZone),
            F.Now
        ).StartOfToday;
        Project open = await AddAsync(fixture, ProjectStatus.Active);
        Project closed = await AddAsync(
            fixture,
            ProjectStatus.Complete,
            completedDay: 1
        );
        Project clean = await AddAsync(fixture, ProjectStatus.Planned);
        async Task Task_(
            Project owner,
            string id,
            ProjectTaskStatus status,
            DateTimeOffset? due
        ) =>
            await fixture.Store.CreateTaskAsync(
                new ProjectTask(
                    id,
                    Vessels.Nasha,
                    owner.Id,
                    id,
                    status,
                    due,
                    null,
                    null,
                    F.Stamp(F.OwnerId, Day(1))
                ),
                None
            );
        await Task_(open, "late-a", ProjectTaskStatus.ToDo, start.AddTicks(-1));
        await Task_(
            open,
            "late-b",
            ProjectTaskStatus.Blocked,
            start.AddDays(-30)
        );
        await Task_(open, "due-today", ProjectTaskStatus.ToDo, start);
        await Task_(open, "done", ProjectTaskStatus.Done, start.AddDays(-2));
        await Task_(
            closed,
            "late-closed",
            ProjectTaskStatus.ToDo,
            start.AddDays(-5)
        );
        await Task_(clean, "future", ProjectTaskStatus.ToDo, start.AddDays(3));

        DashboardResponse dashboard = (
            await fixture.Api.GetDashboardAsync(F.Crew, Vessels.Nasha, None)
        ).Value;

        Assert.Equal(2, dashboard.OverdueTaskCount);
        DashboardPanelResponse overdue = dashboard.Panels.Single(panel =>
            panel.Panel == DashboardPanel.OverdueTasks
        );
        Assert.Equal(1, overdue.Total);
        Assert.Equal([open.Id], overdue.Projects.Select(project => project.Id));
    }

    [Fact]
    public async Task DashboardMoneyCoversOpenAndCompletedProjectsAndIsHiddenFromCrew()
    {
        F fixture = new();
        await AddAsync(
            fixture,
            ProjectStatus.Planned,
            money: new ProjectMoney(100m),
            cost: 10m
        );
        await AddAsync(
            fixture,
            ProjectStatus.Blocked,
            money: new ProjectMoney(50m),
            cost: 5m
        );
        await AddAsync(
            fixture,
            ProjectStatus.Complete,
            completedDay: 1,
            money: new ProjectMoney(1000m),
            cost: 900m
        );

        DashboardResponse editor = (
            await fixture.Api.GetDashboardAsync(F.Editor, Vessels.Nasha, None)
        ).Value;
        DashboardResponse crew = (
            await fixture.Api.GetDashboardAsync(F.Crew, Vessels.Nasha, None)
        ).Value;

        Assert.Equal(
            new DashboardMoneyResponse("USD", 150m, 15m, 2, 0m)
            {
                CompletedBudget = 1000m,
                CompletedSpent = 900m,
                CompletedProjectCount = 1,
            },
            Assert.Single(editor.Money!)
        );
        Assert.Null(crew.Money);
    }

    [Fact]
    public async Task DashboardMoneyKeepsUnbudgetedSpendingOutOfLeft()
    {
        F fixture = new();
        await AddAsync(
            fixture,
            ProjectStatus.Active,
            money: new ProjectMoney(2500m),
            cost: 850m
        );
        await AddAsync(fixture, ProjectStatus.Active, cost: 4000m);
        await AddAsync(
            fixture,
            ProjectStatus.Planned,
            money: new ProjectMoney(0m),
            cost: 135m
        );
        await AddAsync(
            fixture,
            ProjectStatus.Complete,
            completedDay: 1,
            cost: 700m
        );

        DashboardResponse editor = (
            await fixture.Api.GetDashboardAsync(F.Editor, Vessels.Nasha, None)
        ).Value;
        DashboardResponse crew = (
            await fixture.Api.GetDashboardAsync(F.Crew, Vessels.Nasha, None)
        ).Value;

        Assert.Equal(
            new DashboardMoneyResponse("USD", 2500m, 850m, 1, 4135m)
            {
                CompletedSpentWithoutBudget = 700m,
            },
            Assert.Single(editor.Money!)
        );
        Assert.Null(crew.Money);
        Assert.DoesNotContain(
            "4135",
            JsonSerializer.Serialize(crew),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task DashboardMoneyWithNoBudgetAtAllIsAllUnbudgeted()
    {
        F fixture = new();
        await AddAsync(fixture, ProjectStatus.Active, cost: 40m);

        DashboardResponse editor = (
            await fixture.Api.GetDashboardAsync(F.Editor, Vessels.Nasha, None)
        ).Value;

        Assert.Equal(
            new DashboardMoneyResponse("USD", 0m, 0m, 0, 40m),
            Assert.Single(editor.Money!)
        );
    }

    [Fact]
    public async Task DashboardMoneySplitsUnbudgetedSpendingPerCurrency()
    {
        F fixture = new();
        await AddAsync(
            fixture,
            ProjectStatus.Active,
            money: new ProjectMoney(100m, "EUR"),
            cost: 30m
        );
        await AddAsync(
            fixture,
            ProjectStatus.Active,
            money: new ProjectMoney(null, "EUR"),
            cost: 7m
        );
        await AddAsync(fixture, ProjectStatus.Active, cost: 5m);

        DashboardResponse editor = (
            await fixture.Api.GetDashboardAsync(F.Editor, Vessels.Nasha, None)
        ).Value;

        Assert.Equal(
            [
                new DashboardMoneyResponse("EUR", 100m, 30m, 1, 7m),
                new DashboardMoneyResponse("USD", 0m, 0m, 0, 5m),
            ],
            editor.Money!
        );
    }
}
