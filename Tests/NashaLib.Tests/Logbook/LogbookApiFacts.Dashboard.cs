/*
 * Module Name
 *
 *      LogbookApiFacts.Dashboard.cs
 *
 * Abstract
 *
 *      LogbookApi dashboard facts: the panels, the boat's calendar and money totals (P3; part of LogbookApiFacts).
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

using NashaLib.Domain;
using NashaLib.Domain.Logbook;
using NashaLib.Storage;

using Xunit;

using F = NashaLib.Tests.LogbookApiFixture;

namespace NashaLib.Tests;

public partial class LogbookApiFacts
{
    // ---- Dashboard (P3) ----

    private static async Task<ProjectResponse> CreateAsync(F fixture, ProjectRequest request) =>
        (await fixture.Api.CreateProjectAsync(F.Owner, new CreateProjectCommand(Vessels.Nasha, request), None)).Value;

    [Fact]
    public async Task TheDashboardHasEveryPanelInOrderEvenWhenEmpty()
    {
        var fixture = new F();

        var dashboard = (await fixture.Api.GetDashboardAsync(F.Crew, Vessels.Nasha, None)).Value;

        Assert.Equal(Enum.GetValues<DashboardPanel>(), dashboard.Panels.Select(panel => panel.Panel));
        Assert.All(dashboard.Panels, panel => Assert.Equal(0, panel.Total));
    }

    [Fact]
    public async Task APanelShowsAtMostItsSizeButCountsThemAll()
    {
        var fixture = new F();
        for (var projectIdx = 0; projectIdx < LogbookLimits.DashboardPanelSize + 2; projectIdx++)
        {
            await CreateAsync(fixture, F.ProjectRequest() with { Title = $"Project {projectIdx}" });
        }

        var dashboard = (await fixture.Api.GetDashboardAsync(F.Crew, Vessels.Nasha, None)).Value;

        var active = dashboard.Panels.Single(panel => panel.Panel == DashboardPanel.Active);
        Assert.Equal(LogbookLimits.DashboardPanelSize + 2, active.Total);
        Assert.Equal(LogbookLimits.DashboardPanelSize, active.Projects.Count);
    }

    [Fact]
    public async Task PanelsAreOrderedByPriorityThenTheLatestUpdate()
    {
        var fixture = new F();
        fixture.Clock.Now = F.Now.AddMinutes(1);
        var normalOld = await CreateAsync(fixture, F.ProjectRequest() with { Priority = ProjectPriority.Normal });
        fixture.Clock.Now = F.Now.AddMinutes(2);
        var high = await CreateAsync(fixture, F.ProjectRequest() with { Priority = ProjectPriority.High });
        fixture.Clock.Now = F.Now.AddMinutes(3);
        var normalNew = await CreateAsync(fixture, F.ProjectRequest() with { Priority = ProjectPriority.Normal });
        fixture.Clock.Now = F.Now.AddMinutes(4);
        var low = await CreateAsync(fixture, F.ProjectRequest() with { Priority = ProjectPriority.Low });

        var dashboard = (await fixture.Api.GetDashboardAsync(F.Crew, Vessels.Nasha, None)).Value;

        var panels = dashboard.Panels.ToDictionary(panel => panel.Panel);
        Assert.Equal([high.Id, normalNew.Id, normalOld.Id, low.Id], panels[DashboardPanel.Active].Projects.Select(project => project.Id));
        Assert.Equal([low.Id, normalNew.Id, high.Id, normalOld.Id], panels[DashboardPanel.RecentlyUpdated].Projects.Select(project => project.Id));
        Assert.Equal([high.Id], panels[DashboardPanel.HighPriority].Projects.Select(project => project.Id));
    }

    [Fact]
    public async Task CompletedIsNewestCompletionFirst()
    {
        var fixture = new F();
        var complete = F.ProjectRequest() with { Status = ProjectStatus.Complete, StartDate = F.Now.AddDays(-60), DueDate = null };
        var older = await CreateAsync(fixture, complete with { CompletedDate = F.Now.AddDays(-20) });
        var newer = await CreateAsync(fixture, complete with { CompletedDate = F.Now.AddDays(-2) });
        var oldest = await CreateAsync(fixture, complete with { CompletedDate = F.Now.AddDays(-45) });

        var dashboard = (await fixture.Api.GetDashboardAsync(F.Crew, Vessels.Nasha, None)).Value;

        var completed = dashboard.Panels.Single(panel => panel.Panel == DashboardPanel.Completed);
        Assert.Equal([newer.Id, older.Id, oldest.Id], completed.Projects.Select(project => project.Id));
        Assert.Equal(3, completed.Total);
    }

    // Prototype D's "Overdue tasks" tile: the task count, and the panel holds their projects. Days are the boat's (Q3).
    [Fact]
    public async Task OverdueTasksAreCountedOnTheBoatsCalendar()
    {
        var fixture = new F();
        var active = await CreateAsync(fixture, F.ProjectRequest() with { StartDate = null, DueDate = null });
        var done = await CreateAsync(fixture, F.ProjectRequest() with { StartDate = null, DueDate = null, Status = ProjectStatus.Complete });
        var activeRef = new ProjectRef(Vessels.Nasha, active.Id);
        var doneRef = new ProjectRef(Vessels.Nasha, done.Id);

        // F.Now is 07:00 on 8 December on the boat (America/New_York).
        var yesterdayOnBoat = new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);
        var earlyTodayOnBoat = new DateTimeOffset(2026, 12, 8, 5, 0, 0, TimeSpan.Zero);
        await fixture.Api.CreateTaskAsync(F.Editor, new CreateTaskCommand(activeRef, F.TaskRequest() with { DueDate = yesterdayOnBoat }), None);
        await fixture.Api.CreateTaskAsync(F.Editor, new CreateTaskCommand(activeRef, F.TaskRequest() with { DueDate = yesterdayOnBoat.AddDays(-3) }), None);
        await fixture.Api.CreateTaskAsync(F.Editor, new CreateTaskCommand(activeRef, F.TaskRequest() with { DueDate = earlyTodayOnBoat }), None);
        await fixture.Api.CreateTaskAsync(
            F.Editor, new CreateTaskCommand(activeRef, F.TaskRequest() with { DueDate = yesterdayOnBoat, Status = ProjectTaskStatus.Done }), None);
        await fixture.Api.CreateTaskAsync(F.Editor, new CreateTaskCommand(doneRef, F.TaskRequest() with { DueDate = yesterdayOnBoat }), None);

        var dashboard = (await fixture.Api.GetDashboardAsync(F.Crew, Vessels.Nasha, None)).Value;

        Assert.Equal(2, dashboard.OverdueTaskCount);
        var overdue = dashboard.Panels.Single(panel => panel.Panel == DashboardPanel.OverdueTasks);
        Assert.Equal(1, overdue.Total);
        Assert.Equal([active.Id], overdue.Projects.Select(project => project.Id));
    }

    [Fact]
    public async Task TheBoatTimeZoneDecidesWhenADayEnds()
    {
        var fixture = new F();
        fixture.Settings.BoatTimeZone = "Pacific/Auckland";
        var active = await CreateAsync(fixture, F.ProjectRequest() with { StartDate = null, DueDate = null });

        // 05:00Z on 8 December: midnight that day in New York (due today, not overdue), but 18:00 in Auckland,
        // where F.Now is already 01:00 on 9 December.
        await fixture.Api.CreateTaskAsync(
            F.Editor,
            new CreateTaskCommand(new ProjectRef(Vessels.Nasha, active.Id), F.TaskRequest() with { DueDate = new DateTimeOffset(2026, 12, 8, 5, 0, 0, TimeSpan.Zero) }),
            None);

        var inAuckland = (await fixture.Api.GetDashboardAsync(F.Crew, Vessels.Nasha, None)).Value;
        fixture.Settings.BoatTimeZone = LogbookOptions.DefaultBoatTimeZone;
        var inNewYork = (await fixture.Api.GetDashboardAsync(F.Crew, Vessels.Nasha, None)).Value;

        Assert.Equal(1, inAuckland.OverdueTaskCount);
        Assert.Equal(0, inNewYork.OverdueTaskCount);
    }

    // Decision #36: the money tile is for Money readers only; open projects, per currency.
    [Theory]
    [InlineData(LogbookCaller.Crew, false)]
    [InlineData(LogbookCaller.Editor, true)]
    [InlineData(LogbookCaller.Owner, true)]
    public async Task TheMoneyTotalsAreOnlyForMoneyReaders(LogbookCaller caller, bool seesMoney)
    {
        var fixture = new F();
        var first = await CreateAsync(fixture, F.ProjectRequest(new ProjectMoney(1000m)));
        await CreateAsync(fixture, F.ProjectRequest(new ProjectMoney(500m)));
        var euro = await CreateAsync(fixture, F.ProjectRequest(new ProjectMoney(80m, "EUR")));
        await CreateAsync(fixture, F.ProjectRequest(new ProjectMoney(9999m)) with { Status = ProjectStatus.Complete });
        await CreateAsync(fixture, F.ProjectRequest());

        // Decision #52: what was spent is the sum of the notes' costs.
        foreach (var (project, cost) in new[] { (first, 250m), (euro, 20m) })
        {
            await fixture.Api.CreateNoteAsync(
                F.Owner, new CreateNoteCommand(new ProjectRef(Vessels.Nasha, project.Id), F.NoteRequest() with { Cost = cost }), None);
        }

        var dashboard = (await fixture.Api.GetDashboardAsync(F.As(caller), Vessels.Nasha, None)).Value;

        if (!seesMoney)
        {
            Assert.Null(dashboard.Money);
            Assert.DoesNotContain("1500", JsonSerializer.Serialize(dashboard, _web), StringComparison.Ordinal);
            return;
        }

        Assert.Equal(
            [new DashboardMoneyResponse("EUR", 80m, 20m, 1), new DashboardMoneyResponse("USD", 1500m, 250m, 2)],
            dashboard.Money!);
    }
}
