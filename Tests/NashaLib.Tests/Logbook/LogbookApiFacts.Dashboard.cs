/*
 * Module Name
 *
 *      LogbookApiFacts.Dashboard.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 8
 *      docs/architecture/common/time-and-dates.md section 1
 *      docs/architecture/common/security.md section 1
 *      docs/architecture/logbook/logbook.md section 5
 *
 * Abstract
 *
 *      LogbookApi dashboard facts: the panels, the boat's calendar and money
 *      totals (part of LogbookApiFacts).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using NashaApi.Apis;
using NashaLib.Common;
using NashaLib.Logbook;
using Xunit;
using F = NashaLib.Tests.LogbookApiFixture;

namespace NashaLib.Tests;

public partial class LogbookApiFacts
{
    // ---- Dashboard ----

    private static async Task<ProjectResponse> CreateAsync(
        F fixture,
        ProjectRequest request
    ) =>
        (
            await fixture.Api.CreateProjectAsync(
                F.Owner,
                new CreateProjectCommand(Vessels.Nasha, request),
                None
            )
        ).Value;

    [Fact]
    public async Task TheDashboardHasEveryPanelInOrderEvenWhenEmpty()
    {
        F fixture = new();

        DashboardResponse dashboard = (
            await fixture.Api.GetDashboardAsync(F.Crew, Vessels.Nasha, None)
        ).Value;

        Assert.Equal(
            Enum.GetValues<DashboardPanel>(),
            dashboard.Panels.Select(panel => panel.Panel)
        );
        Assert.All(dashboard.Panels, panel => Assert.Equal(0, panel.Total));
    }

    [Fact]
    public async Task APanelShowsAtMostItsSizeButCountsThemAll()
    {
        F fixture = new();
        for (
            int projectIdx = 0;
            projectIdx < LogbookLimits.DashboardPanelSize + 2;
            projectIdx++
        )
        {
            await CreateAsync(
                fixture,
                F.ProjectRequest() with
                {
                    Title = $"Project {projectIdx}",
                }
            );
        }

        DashboardResponse dashboard = (
            await fixture.Api.GetDashboardAsync(F.Crew, Vessels.Nasha, None)
        ).Value;

        DashboardPanelResponse active = dashboard.Panels.Single(panel =>
            panel.Panel == DashboardPanel.Active
        );
        Assert.Equal(LogbookLimits.DashboardPanelSize + 2, active.Total);
        Assert.Equal(LogbookLimits.DashboardPanelSize, active.Projects.Count);
    }

    [Fact]
    public async Task PanelsAreOrderedByPriorityThenTheLatestUpdate()
    {
        F fixture = new();
        fixture.Clock.Now = F.Now.AddMinutes(1);
        ProjectResponse normalOld = await CreateAsync(
            fixture,
            F.ProjectRequest() with
            {
                Priority = ProjectPriority.Normal,
            }
        );
        fixture.Clock.Now = F.Now.AddMinutes(2);
        ProjectResponse high = await CreateAsync(
            fixture,
            F.ProjectRequest() with
            {
                Priority = ProjectPriority.High,
            }
        );
        fixture.Clock.Now = F.Now.AddMinutes(3);
        ProjectResponse normalNew = await CreateAsync(
            fixture,
            F.ProjectRequest() with
            {
                Priority = ProjectPriority.Normal,
            }
        );
        fixture.Clock.Now = F.Now.AddMinutes(4);
        ProjectResponse low = await CreateAsync(
            fixture,
            F.ProjectRequest() with
            {
                Priority = ProjectPriority.Low,
            }
        );

        DashboardResponse dashboard = (
            await fixture.Api.GetDashboardAsync(F.Crew, Vessels.Nasha, None)
        ).Value;

        Dictionary<DashboardPanel, DashboardPanelResponse> panels =
            dashboard.Panels.ToDictionary(panel => panel.Panel);
        Assert.Equal(
            [high.Id, normalNew.Id, normalOld.Id, low.Id],
            panels[DashboardPanel.Active].Projects.Select(project => project.Id)
        );
        Assert.Equal(
            [low.Id, normalNew.Id, high.Id, normalOld.Id],
            panels[DashboardPanel.RecentlyUpdated]
                .Projects.Select(project => project.Id)
        );
        Assert.Equal(
            [high.Id],
            panels[DashboardPanel.HighPriority]
                .Projects.Select(project => project.Id)
        );
    }

    [Fact]
    public async Task CompletedIsNewestCompletionFirst()
    {
        F fixture = new();
        ProjectRequest complete = F.ProjectRequest() with
        {
            Status = ProjectStatus.Complete,
            StartDate = F.Now.AddDays(-60),
            DueDate = null,
        };
        ProjectResponse older = await CreateAsync(
            fixture,
            complete with
            {
                CompletedDate = F.Now.AddDays(-20),
            }
        );
        ProjectResponse newer = await CreateAsync(
            fixture,
            complete with
            {
                CompletedDate = F.Now.AddDays(-2),
            }
        );
        ProjectResponse oldest = await CreateAsync(
            fixture,
            complete with
            {
                CompletedDate = F.Now.AddDays(-45),
            }
        );

        DashboardResponse dashboard = (
            await fixture.Api.GetDashboardAsync(F.Crew, Vessels.Nasha, None)
        ).Value;

        DashboardPanelResponse completed = dashboard.Panels.Single(panel =>
            panel.Panel == DashboardPanel.Completed
        );
        Assert.Equal(
            [newer.Id, older.Id, oldest.Id],
            completed.Projects.Select(project => project.Id)
        );
        Assert.Equal(3, completed.Total);
    }

    // Prototype D's "Overdue tasks" tile: the task count, and the panel holds
    // their projects. Days are the boat's.
    [Fact]
    public async Task OverdueTasksAreCountedOnTheBoatsCalendar()
    {
        F fixture = new();
        ProjectResponse active = await CreateAsync(
            fixture,
            F.ProjectRequest() with
            {
                StartDate = null,
                DueDate = null,
            }
        );
        ProjectResponse done = await CreateAsync(
            fixture,
            F.ProjectRequest() with
            {
                StartDate = null,
                DueDate = null,
                Status = ProjectStatus.Complete,
            }
        );
        ProjectRef activeRef = new(Vessels.Nasha, active.Id);
        ProjectRef doneRef = new(Vessels.Nasha, done.Id);

        // F.Now is 07:00 on 8 December on the boat (America/New_York).
        DateTimeOffset yesterdayOnBoat = new(
            2026,
            12,
            7,
            12,
            0,
            0,
            TimeSpan.Zero
        );
        DateTimeOffset earlyTodayOnBoat = new(
            2026,
            12,
            8,
            5,
            0,
            0,
            TimeSpan.Zero
        );
        await fixture.Api.CreateTaskAsync(
            F.Editor,
            new CreateTaskCommand(
                activeRef,
                F.TaskRequest() with
                {
                    DueDate = yesterdayOnBoat,
                }
            ),
            None
        );
        await fixture.Api.CreateTaskAsync(
            F.Editor,
            new CreateTaskCommand(
                activeRef,
                F.TaskRequest() with
                {
                    DueDate = yesterdayOnBoat.AddDays(-3),
                }
            ),
            None
        );
        await fixture.Api.CreateTaskAsync(
            F.Editor,
            new CreateTaskCommand(
                activeRef,
                F.TaskRequest() with
                {
                    DueDate = earlyTodayOnBoat,
                }
            ),
            None
        );
        await fixture.Api.CreateTaskAsync(
            F.Editor,
            new CreateTaskCommand(
                activeRef,
                F.TaskRequest() with
                {
                    DueDate = yesterdayOnBoat,
                    Status = ProjectTaskStatus.Done,
                }
            ),
            None
        );
        await fixture.Api.CreateTaskAsync(
            F.Editor,
            new CreateTaskCommand(
                doneRef,
                F.TaskRequest() with
                {
                    DueDate = yesterdayOnBoat,
                }
            ),
            None
        );

        DashboardResponse dashboard = (
            await fixture.Api.GetDashboardAsync(F.Crew, Vessels.Nasha, None)
        ).Value;

        Assert.Equal(2, dashboard.OverdueTaskCount);
        DashboardPanelResponse overdue = dashboard.Panels.Single(panel =>
            panel.Panel == DashboardPanel.OverdueTasks
        );
        Assert.Equal(1, overdue.Total);
        Assert.Equal(
            [active.Id],
            overdue.Projects.Select(project => project.Id)
        );
    }

    [Fact]
    public async Task TheBoatTimeZoneDecidesWhenADayEnds()
    {
        F fixture = new();
        fixture.Settings.BoatTimeZone = "Pacific/Auckland";
        ProjectResponse active = await CreateAsync(
            fixture,
            F.ProjectRequest() with
            {
                StartDate = null,
                DueDate = null,
            }
        );

        // 05:00Z on 8 December: midnight that day in New York (due today, not
        // overdue), but 18:00 in Auckland, where F.Now is already 01:00 on 9
        // December.
        await fixture.Api.CreateTaskAsync(
            F.Editor,
            new CreateTaskCommand(
                new ProjectRef(Vessels.Nasha, active.Id),
                F.TaskRequest() with
                {
                    DueDate = new DateTimeOffset(
                        2026,
                        12,
                        8,
                        5,
                        0,
                        0,
                        TimeSpan.Zero
                    ),
                }
            ),
            None
        );

        DashboardResponse inAuckland = (
            await fixture.Api.GetDashboardAsync(F.Crew, Vessels.Nasha, None)
        ).Value;
        fixture.Settings.BoatTimeZone = LogbookOptions.DefaultBoatTimeZone;
        DashboardResponse inNewYork = (
            await fixture.Api.GetDashboardAsync(F.Crew, Vessels.Nasha, None)
        ).Value;

        Assert.Equal(1, inAuckland.OverdueTaskCount);
        Assert.Equal(0, inNewYork.OverdueTaskCount);
    }

    // The money card is for Money readers only: open and Complete projects,
    // per currency; Cancelled projects are in neither.
    [Theory]
    [InlineData(LogbookCaller.Crew, false)]
    [InlineData(LogbookCaller.Editor, true)]
    [InlineData(LogbookCaller.Owner, true)]
    public async Task TheMoneyTotalsAreOnlyForMoneyReaders(
        LogbookCaller caller,
        bool seesMoney
    )
    {
        F fixture = new();
        ProjectResponse first = await CreateAsync(
            fixture,
            F.ProjectRequest(new ProjectMoney(1000m))
        );
        await CreateAsync(fixture, F.ProjectRequest(new ProjectMoney(500m)));
        ProjectResponse euro = await CreateAsync(
            fixture,
            F.ProjectRequest(new ProjectMoney(80m, "EUR"))
        );
        ProjectResponse done = await CreateAsync(
            fixture,
            F.ProjectRequest(new ProjectMoney(9999m)) with
            {
                Status = ProjectStatus.Complete,
            }
        );
        ProjectResponse doneNoBudget = await CreateAsync(
            fixture,
            F.ProjectRequest() with
            {
                Status = ProjectStatus.Complete,
            }
        );
        ProjectResponse doneEuro = await CreateAsync(
            fixture,
            F.ProjectRequest(new ProjectMoney(300m, "EUR")) with
            {
                Status = ProjectStatus.Complete,
            }
        );
        ProjectResponse cancelled = await CreateAsync(
            fixture,
            F.ProjectRequest(new ProjectMoney(700m)) with
            {
                Status = ProjectStatus.Cancelled,
            }
        );
        await CreateAsync(fixture, F.ProjectRequest());
        ProjectResponse job = await CreateAsync(
            fixture,
            F.ProjectRequest(new ProjectMoney(40m)) with
            {
                Kind = ProjectKind.Maintenance,
                Maintenance = new MaintenanceRequest { RepeatDays = 30 },
            }
        );

        // What was spent is the sum of the notes' costs.
        foreach (
            (ProjectResponse? project, decimal cost) in new[]
            {
                (first, 250m),
                (euro, 20m),
                (done, 9000m),
                (doneNoBudget, 75m),
                (doneEuro, 100m),
                (cancelled, 600m),
                (job, 30m),
            }
        )
        {
            await fixture.Api.CreateNoteAsync(
                F.Owner,
                new CreateNoteCommand(
                    new ProjectRef(Vessels.Nasha, project.Id),
                    F.NoteRequest() with
                    {
                        Cost = cost,
                    }
                ),
                None
            );
        }

        DashboardResponse dashboard = (
            await fixture.Api.GetDashboardAsync(
                F.As(caller),
                Vessels.Nasha,
                None
            )
        ).Value;

        if (!seesMoney)
        {
            Assert.Null(dashboard.Money);
            Assert.DoesNotContain(
                "9999",
                JsonSerializer.Serialize(dashboard, _web),
                StringComparison.Ordinal
            );
            return;
        }

        Assert.Equal(
            [
                new DashboardMoneyResponse("EUR", 80m, 20m, 1, 0m)
                {
                    CompletedBudget = 300m,
                    CompletedSpent = 100m,
                    CompletedProjectCount = 1,
                },
                new DashboardMoneyResponse("USD", 1500m, 250m, 2, 0m)
                {
                    CompletedBudget = 9999m,
                    CompletedSpent = 9000m,
                    CompletedProjectCount = 1,
                    CompletedSpentWithoutBudget = 75m,
                },
            ],
            dashboard.Money!
        );
    }

    // Completing a project moves its spending from the open figures to the
    // completed ones; a currency with only completed projects still shows.
    [Fact]
    public async Task CompletingAProjectMovesItToTheCompletedMoney()
    {
        F fixture = new();
        ProjectResponse project = await CreateAsync(
            fixture,
            F.ProjectRequest(new ProjectMoney(400m, "GBP")) with
            {
                Status = ProjectStatus.Active,
            }
        );
        await fixture.Api.CreateNoteAsync(
            F.Owner,
            new CreateNoteCommand(
                new ProjectRef(Vessels.Nasha, project.Id),
                F.NoteRequest() with
                {
                    Cost = 150m,
                }
            ),
            None
        );

        DashboardMoneyResponse before = Assert.Single(
            (await fixture.Api.GetDashboardAsync(F.Owner, Vessels.Nasha, None))
                .Value
                .Money!
        );
        Assert.Equal(
            new DashboardMoneyResponse("GBP", 400m, 150m, 1, 0m),
            before
        );

        await fixture.Api.UpdateProjectAsync(
            F.Owner,
            new UpdateProjectCommand(
                new ProjectRef(Vessels.Nasha, project.Id),
                F.ProjectRequest(new ProjectMoney(400m, "GBP")) with
                {
                    Status = ProjectStatus.Complete,
                },
                project.Etag
            ),
            None
        );

        DashboardMoneyResponse after = Assert.Single(
            (await fixture.Api.GetDashboardAsync(F.Owner, Vessels.Nasha, None))
                .Value
                .Money!
        );
        Assert.Equal(
            new DashboardMoneyResponse("GBP", 0m, 0m, 0, 0m)
            {
                CompletedBudget = 400m,
                CompletedSpent = 150m,
                CompletedProjectCount = 1,
            },
            after
        );
    }

    // Lookout can't read the logbook, so no caller below Crew gets money.
    [Theory]
    [InlineData(LogbookCaller.Lookout)]
    [InlineData(LogbookCaller.Guest)]
    [InlineData(LogbookCaller.Anonymous)]
    public async Task CallersWithoutTheLogbookGetNoMoney(LogbookCaller caller)
    {
        F fixture = new();
        await CreateAsync(fixture, F.ProjectRequest(new ProjectMoney(1m)));

        Result<DashboardResponse> result = await fixture.Api.GetDashboardAsync(
            F.As(caller),
            Vessels.Nasha,
            None
        );

        Assert.True(result.IsFailure || result.Value.Money is null);
    }
}
