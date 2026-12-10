/*
 * Module Name
 *
 *      LogbookApiFacts.Money.cs
 *
 * Abstract
 *
 *      LogbookApi money facts: redaction everywhere it could leak, and refused money edits (decision #36; part of LogbookApiFacts).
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
    // ---- Money redaction (decision #36) ----

    [Theory]
    [InlineData(LogbookCaller.Crew, false)]
    [InlineData(LogbookCaller.Editor, true)]
    [InlineData(LogbookCaller.Owner, true)]
    public async Task MoneyIsOnlyInTheListForThoseWhoMaySeeIt(LogbookCaller caller, bool seesMoney)
    {
        var fixture = new F();
        await fixture.SeedAsync();

        var list = (await fixture.Api.ListProjectsAsync(F.As(caller), new ListProjectsQuery(Vessels.Nasha), None)).Value;

        var item = Assert.Single(list.AllItems());
        Assert.Equal(seesMoney ? F.SeededBudget : null, item.Project.Money?.Budget);

        // The seeded note has a receipt (money) and a photo: Crew count only the photo.
        Assert.Equal(1, item.PhotoCount);
        Assert.Equal(seesMoney ? 1 : 0, item.DocumentCount);
        AssertMoneyAbsentFromJson(list, seesMoney);
    }

    // One request draws the projects page: task summaries for the "Tasks for" filter, and the note count.
    [Fact]
    public async Task EachListItemCarriesItsTaskSummariesAndCounts()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        var empty = await CreateAsync(fixture, F.ProjectRequest());
        await fixture.Api.CreateNoteAsync(F.Editor, new CreateNoteCommand(seed.ProjectRef, F.NoteRequest()), None);

        var list = (await fixture.Api.ListProjectsAsync(F.Crew, new ListProjectsQuery(Vessels.Nasha), None)).Value;

        var seeded = list.AllItems().Single(item => item.Project.Id == seed.Project.Value.Id);
        var task = Assert.Single(seeded.Tasks);
        Assert.Equal(new ProjectTaskSummaryResponse(seed.Task.Value.Id, "Book the rigger", ProjectTaskStatus.ToDo, F.KeyOf(F.EditorId), "Shannon", null), task);
        Assert.Equal(1, seeded.TasksTotal);
        Assert.Equal(2, seeded.NoteCount);
        var fresh = list.AllItems().Single(item => item.Project.Id == empty.Id);
        Assert.Empty(fresh.Tasks);
        Assert.Equal((0, 0, 0, 0), (fresh.TasksTotal, fresh.NoteCount, fresh.PhotoCount, fresh.DocumentCount));
    }

    [Fact]
    public async Task TheListCarriesEveryTaskUpToTheLimit()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        for (var taskIdx = 1; taskIdx < LogbookLimits.MaxTasksPerProject; taskIdx++)
        {
            await fixture.Api.CreateTaskAsync(F.Editor, new CreateTaskCommand(seed.ProjectRef, F.TaskRequest() with { Name = $"Task {taskIdx}" }), None);
        }

        var item = Assert.Single((await fixture.Api.ListProjectsAsync(F.Crew, new ListProjectsQuery(Vessels.Nasha), None)).Value.AllItems());

        Assert.Equal(LogbookLimits.MaxTasksPerProject, item.TasksTotal);
        Assert.Equal(LogbookLimits.TasksOnProjectList, item.Tasks.Count);
    }

    [Fact]
    public async Task SettingsCarryTheBoatTimeZone()
    {
        var fixture = new F();
        fixture.Settings.BoatTimeZone = "Pacific/Auckland";

        var settings = (await fixture.Api.GetSettingsAsync(F.Crew, Vessels.Nasha, None)).Value;

        Assert.Equal("Pacific/Auckland", settings.BoatTimeZone);
        Assert.Equal("America/New_York", new LogbookOptions().BoatTimeZone);
    }

    [Theory]
    [InlineData(LogbookCaller.Crew, false)]
    [InlineData(LogbookCaller.Editor, true)]
    [InlineData(LogbookCaller.Owner, true)]
    public async Task MoneyIsOnlyInTheDetailForThoseWhoMaySeeIt(LogbookCaller caller, bool seesMoney)
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();

        var detail = (await fixture.Api.GetProjectAsync(F.As(caller), seed.ProjectRef, None)).Value;

        Assert.Equal(seesMoney ? F.SeededBudget : null, detail.Project.Money?.Budget);
        var note = Assert.Single(detail.LatestNotes);
        Assert.Equal(seesMoney ? [F.ReceiptId, F.PhotoId, F.PendingId] : [F.PhotoId, F.PendingId], note.Attachments.Select(attachment => attachment.Id));
        Assert.Equal(1, detail.NotesTotal);
        AssertMoneyAbsentFromJson(detail, seesMoney);
    }

    [Theory]
    [InlineData(LogbookCaller.Crew, false)]
    [InlineData(LogbookCaller.Editor, true)]
    public async Task MoneyIsOnlyOnTheDashboardForThoseWhoMaySeeIt(LogbookCaller caller, bool seesMoney)
    {
        var fixture = new F();
        await fixture.SeedAsync();

        var dashboard = (await fixture.Api.GetDashboardAsync(F.As(caller), Vessels.Nasha, None)).Value;

        var shown = dashboard.Panels.SelectMany(panel => panel.Projects).ToList();
        Assert.NotEmpty(shown);
        Assert.All(shown, project => Assert.Equal(seesMoney, project.Money is not null));
        AssertMoneyAbsentFromJson(dashboard, seesMoney);
    }

    [Theory]
    [InlineData(LogbookCaller.Crew, false)]
    [InlineData(LogbookCaller.Editor, true)]
    [InlineData(LogbookCaller.Owner, true)]
    public async Task MoneyAttachmentsAreOnlyInTheNotesForThoseWhoMaySeeThem(LogbookCaller caller, bool seesMoney)
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();

        var notes = (await fixture.Api.ListNotesAsync(F.As(caller), seed.ProjectRef, None)).Value;

        var note = Assert.Single(notes.Notes);
        Assert.Equal(seesMoney ? [F.ReceiptId, F.PhotoId, F.PendingId] : [F.PhotoId, F.PendingId], note.Attachments.Select(attachment => attachment.Id));
        Assert.Equal(seesMoney, JsonSerializer.Serialize(notes, _web).Contains("rigger-quote.pdf", StringComparison.Ordinal));
    }

    // Writes answer with the record too, so they must redact the same way; an update by the owner shows money.
    [Fact]
    public async Task WriteResponsesShowMoneyToThoseWhoMaySeeIt()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();

        var updated = await fixture.Api.UpdateProjectAsync(
            F.Owner, new UpdateProjectCommand(seed.ProjectRef, F.ProjectRequest(new ProjectMoney(900m)), seed.Project.ETag), None);

        Assert.Equal(900m, updated.Value.Money?.Budget);
    }

    private static void AssertMoneyAbsentFromJson(object response, bool seesMoney)
    {
        var json = JsonSerializer.Serialize(response, _web);
        Assert.Equal(seesMoney, json.Contains("4321.5", StringComparison.Ordinal));
        Assert.Equal(seesMoney, json.Contains("\"budget\"", StringComparison.Ordinal));
    }

    // Decision #36 across every response a non-Money reader can get: no money value, field or receipt anywhere.
    [Fact]
    public async Task NoResponseToCrewCarriesAnyMoney()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        await CreateAsync(fixture, F.ProjectRequest(new ProjectMoney(777.25m)));
        var api = fixture.Api;
        var crew = F.Crew;

        var settings = (await api.GetSettingsAsync(crew, Vessels.Nasha, None)).Value;
        var dashboard = (await api.GetDashboardAsync(crew, Vessels.Nasha, None)).Value;
        object[] responses =
        [
            settings,
            dashboard,
            (await api.ListProjectsAsync(crew, new ListProjectsQuery(Vessels.Nasha), None)).Value,
            (await api.GetProjectAsync(crew, seed.ProjectRef, None)).Value,
            (await api.ListNotesAsync(crew, seed.ProjectRef, None)).Value,
        ];

        Assert.False(settings.CanSeeMoney);
        Assert.Null(dashboard.Money);
        foreach (var response in responses)
        {
            var json = JsonSerializer.Serialize(response, response.GetType(), _web);
            foreach (var leak in new[] { "4321.5", "777.25", "333.5", "\"budget\"", "\"spent\"", "\"currency\"", "rigger-quote.pdf", "\"isMoney\":true" })
            {
                Assert.False(json.Contains(leak, StringComparison.Ordinal), $"{response.GetType().Name} leaks {leak}");
            }
        }
    }

    // ---- Refused money edits ----

    [Fact]
    public async Task CrewSendingMoneyIsRefusedAndNothingIsStored()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        var money = new ProjectMoney(1m);

        var created = await fixture.Api.CreateProjectAsync(F.Crew, new CreateProjectCommand(Vessels.Nasha, F.ProjectRequest(money)), None);
        var updated = await fixture.Api.UpdateProjectAsync(F.Crew, new UpdateProjectCommand(seed.ProjectRef, F.ProjectRequest(money), seed.Project.ETag), None);

        Assert.Equal(ErrorKind.Forbidden, created.Error?.Kind);
        Assert.Equal(ErrorKind.Forbidden, updated.Error?.Kind);
        var stored = (await fixture.Store.GetProjectAsync(Vessels.Nasha, seed.Project.Value.Id, None)).Value.Value;
        Assert.Equal(F.SeededBudget, stored.Money?.Budget);
        Assert.Empty(fixture.Audit.Entries);
    }

    [Fact]
    public async Task CrewAttachingAReceiptIsRefused()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        var request = new ProjectNoteRequest("Receipt", [new(NoteAttachmentKind.Document, "r.pdf", "application/pdf", 10, IsMoney: true)]);

        var result = await fixture.Api.CreateNoteAsync(F.Crew, new CreateNoteCommand(seed.ProjectRef, request), None);

        Assert.Equal(ErrorKind.Forbidden, result.Error?.Kind);
    }

    [Fact]
    public async Task EditorsSetAndClearMoney()
    {
        var fixture = new F();

        var created = (await fixture.Api.CreateProjectAsync(
            F.Editor, new CreateProjectCommand(Vessels.Nasha, F.ProjectRequest(new ProjectMoney(500m))), None)).Value;
        var cleared = await fixture.Api.UpdateProjectAsync(
            F.Editor, new UpdateProjectCommand(new ProjectRef(Vessels.Nasha, created.Id), F.ProjectRequest(), created.Etag), None);

        Assert.Equal(500m, created.Money?.Budget);
        Assert.Null(cleared.Value.Money);
        Assert.Contains("money", fixture.Audit.Entries[^1].ChangedFields);
    }
}
