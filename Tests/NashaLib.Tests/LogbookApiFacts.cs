/*
 * Module Name
 *
 *      LogbookApiFacts.cs
 *
 * Abstract
 *
 *      What LogbookApi does beyond the role matrix: money redaction everywhere it could leak (decision #36),
 *      ETags and 412, server-set ids and stamps, the audit entry on every write (X4) and a failed append as a 500,
 *      validation as 400, notes as a dated log (decision #40), the dashboard panels (P3) and concurrent edits.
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

public class LogbookApiFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static readonly JsonSerializerOptions _web = new(JsonSerializerDefaults.Web);

    // ---- Settings ----

    [Theory]
    [InlineData(LogbookCaller.Crew, false, false)]
    [InlineData(LogbookCaller.Editor, true, true)]
    [InlineData(LogbookCaller.Owner, true, true)]
    public async Task SettingsTellTheSiteWhatTheCallerMayDo(LogbookCaller caller, bool canEdit, bool canSeeMoney)
    {
        var fixture = new F();

        var settings = (await fixture.Api.GetSettingsAsync(F.As(caller), Vessels.Nasha, None)).Value;

        Assert.Equal(canEdit, settings.CanEdit);
        Assert.Equal(canSeeMoney, settings.CanSeeMoney);
        Assert.Equal(LogbookOptions.DefaultCategories, settings.Categories);
        Assert.Equal(Enum.GetValues<ProjectStatus>(), settings.ProjectStatuses);
        Assert.Equal(Enum.GetValues<ProjectPriority>(), settings.Priorities);
        Assert.Equal(Enum.GetValues<ProjectTaskStatus>(), settings.TaskStatuses);
    }

    // Decision #43: everyone holding an assignable role, by name, as person keys; object ids never sent.
    [Fact]
    public async Task SettingsListAssignablePeopleByKeyNeverObjectId()
    {
        var fixture = new F();

        var settings = (await fixture.Api.GetSettingsAsync(F.Owner, Vessels.Nasha, None)).Value;
        var json = JsonSerializer.Serialize(settings, _web);

        Assert.Equal(
            [("Alex Crew", F.KeyOf(F.CrewId)), ("Navin", F.KeyOf(F.OwnerId)), ("Shannon", F.KeyOf(F.EditorId))],
            settings.Assignees.Select(assignee => (assignee.Name, assignee.Key)));
        foreach (var objectId in new[] { F.OwnerId, F.EditorId, F.CrewId, F.ShoreId })
        {
            Assert.DoesNotContain(objectId.ToString("D"), json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(objectId.ToString("N"), json, StringComparison.OrdinalIgnoreCase);
        }
    }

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

    // ---- Projects: server-set fields, UTC and validation ----

    [Fact]
    public async Task TheServerSetsTheIdTheStampsAndTheETag()
    {
        var fixture = new F();

        var created = (await fixture.Api.CreateProjectAsync(F.Editor, new CreateProjectCommand(Vessels.Nasha, F.ProjectRequest()), None)).Value;

        Assert.True(Guid.TryParseExact(created.Id, "N", out var id));
        Assert.Equal(7, id.Version);
        Assert.Equal(F.Now, created.CreatedAt);
        Assert.Equal(F.Now, created.UpdatedAt);
        Assert.False(string.IsNullOrEmpty(created.Etag));
        var stored = (await fixture.Store.GetProjectAsync(Vessels.Nasha, created.Id, None)).Value;
        Assert.Equal(created.Etag, stored.ETag);
        Assert.Equal(F.EditorId.ToString("D"), stored.Value.Stamp.CreatedBy);
        Assert.Equal(F.EditorId.ToString("D"), stored.Value.Stamp.UpdatedBy);
    }

    // Q3: whatever offset the site sends, the instant is kept and stored in UTC.
    [Fact]
    public async Task DatesAreStoredInUtc()
    {
        var fixture = new F();
        var eastern = new DateTimeOffset(2026, 12, 1, 7, 30, 0, TimeSpan.FromHours(-5));
        var request = F.ProjectRequest() with { StartDate = eastern, DueDate = eastern.AddDays(3), CompletedDate = eastern.AddDays(1) };

        var created = (await fixture.Api.CreateProjectAsync(F.Editor, new CreateProjectCommand(Vessels.Nasha, request), None)).Value;
        var task = (await fixture.Api.CreateTaskAsync(
            F.Editor, new CreateTaskCommand(new ProjectRef(Vessels.Nasha, created.Id), F.TaskRequest() with { DueDate = eastern }), None)).Value;

        Assert.All(new[] { created.StartDate, created.DueDate, created.CompletedDate, task.DueDate }, date => Assert.Equal(TimeSpan.Zero, date!.Value.Offset));
        Assert.Equal(eastern, created.StartDate);
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 12, 30, 0, TimeSpan.Zero), created.StartDate!.Value);
    }

    // The site's +05:00 completion is before a UTC start only once both are compared as instants.
    [Fact]
    public async Task DateOrderIsCheckedAsInstants()
    {
        var fixture = new F();
        var start = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
        var request = F.ProjectRequest() with { StartDate = start, CompletedDate = new DateTimeOffset(2026, 12, 1, 16, 59, 0, TimeSpan.FromHours(5)) };

        var result = await fixture.Api.CreateProjectAsync(F.Editor, new CreateProjectCommand(Vessels.Nasha, request), None);

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
    }

    public static TheoryData<string, ProjectRequest> InvalidProjects() => new()
    {
        { "no title", F.ProjectRequest() with { Title = " " } },
        { "unknown category", F.ProjectRequest() with { Category = "Sails" } },
        { "blocked without a reason", F.ProjectRequest() with { Status = ProjectStatus.Blocked } },
        { "a reason when not blocked", F.ProjectRequest() with { BlockedReason = "Parts" } },
        { "due before start", F.ProjectRequest() with { DueDate = F.Now.AddDays(-4) } },
        { "negative budget", F.ProjectRequest(new ProjectMoney(-1m)) },
        { "title too long", F.ProjectRequest() with { Title = new string('t', LogbookLimits.MaxTitleLength + 1) } },
    };

    [Theory]
    [MemberData(nameof(InvalidProjects))]
    public async Task AnInvalidProjectIsA400AndChangesNothing(string why, ProjectRequest request)
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();

        var created = await fixture.Api.CreateProjectAsync(F.Editor, new CreateProjectCommand(Vessels.Nasha, request), None);
        var updated = await fixture.Api.UpdateProjectAsync(F.Editor, new UpdateProjectCommand(seed.ProjectRef, request, seed.Project.ETag), None);

        Assert.True(created.Error?.Kind == ErrorKind.Validation, why);
        Assert.True(updated.Error?.Kind == ErrorKind.Validation, why);
        Assert.Single(await fixture.Store.ListProjectsAsync(Vessels.Nasha, None));
        Assert.Equal(seed.Project, (await fixture.Store.GetProjectAsync(Vessels.Nasha, seed.Project.Value.Id, None)).Value);
        Assert.Empty(fixture.Audit.Entries);
    }

    [Fact]
    public async Task AMissingBodyIsA400()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();

        Assert.Equal(ErrorKind.Validation, (await fixture.Api.CreateProjectAsync(F.Editor, new CreateProjectCommand(Vessels.Nasha, null!), None)).Error?.Kind);
        Assert.Equal(ErrorKind.Validation, (await fixture.Api.CreateTaskAsync(F.Editor, new CreateTaskCommand(seed.ProjectRef, null!), None)).Error?.Kind);
        Assert.Equal(ErrorKind.Validation, (await fixture.Api.CreateNoteAsync(F.Editor, new CreateNoteCommand(seed.ProjectRef, null!), None)).Error?.Kind);
        Assert.Equal(ErrorKind.Validation, (await fixture.Api.UpdateNoteAsync(
            F.Editor, new UpdateNoteCommand(seed.NoteRef, null!, seed.Note.ETag), None)).Error?.Kind);
    }

    [Fact]
    public async Task UpdateKeepsWhenAndByWhomItWasCreated()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        fixture.Clock.Now = F.Now.AddHours(2);

        var updated = (await fixture.Api.UpdateProjectAsync(
            F.Editor, new UpdateProjectCommand(seed.ProjectRef, F.ProjectRequest(), seed.Project.ETag), None)).Value;

        var stored = (await fixture.Store.GetProjectAsync(Vessels.Nasha, seed.Project.Value.Id, None)).Value.Value;
        Assert.Equal(seed.Project.Value.Stamp.CreatedAt, updated.CreatedAt);
        Assert.Equal(F.Now.AddHours(2), updated.UpdatedAt);
        Assert.Equal(seed.Project.Value.Stamp.CreatedBy, stored.Stamp.CreatedBy);
        Assert.Equal(F.EditorId.ToString("D"), stored.Stamp.UpdatedBy);
        Assert.NotEqual(seed.Project.ETag, updated.Etag);
    }

    [Theory]
    [InlineData("not-a-project")]
    [InlineData("0193a0b0c0d07000800000000000000a")]
    public async Task AnUnknownProjectIsA404(string projectId)
    {
        var fixture = new F();
        var project = new ProjectRef(Vessels.Nasha, projectId);

        Assert.Equal(ErrorKind.NotFound, (await fixture.Api.GetProjectAsync(F.Crew, project, None)).Error?.Kind);
        Assert.Equal(ErrorKind.NotFound, (await fixture.Api.ListNotesAsync(F.Crew, project, None)).Error?.Kind);
        Assert.Equal(ErrorKind.NotFound, (await fixture.Api.UpdateProjectAsync(F.Editor, new UpdateProjectCommand(project, F.ProjectRequest(), "\"1\""), None)).Error?.Kind);
        Assert.Equal(ErrorKind.NotFound, (await fixture.Api.DeleteProjectAsync(F.Editor, new DeleteProjectCommand(project, "\"1\""), None)).Error?.Kind);
        Assert.Equal(ErrorKind.NotFound, (await fixture.Api.CreateTaskAsync(F.Editor, new CreateTaskCommand(project, F.TaskRequest()), None)).Error?.Kind);
        Assert.Equal(ErrorKind.NotFound, (await fixture.Api.CreateNoteAsync(F.Editor, new CreateNoteCommand(project, F.NoteRequest()), None)).Error?.Kind);
        Assert.Empty(fixture.Audit.Entries);
    }

    // X7: a project of the real boat isn't reachable through the simulator's vessel id.
    [Fact]
    public async Task VesselsAreKeptApart()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync(Vessels.Nasha);

        var result = await fixture.Api.GetProjectAsync(F.Owner, seed.ProjectRef with { VesselId = Vessels.Sim }, None);

        Assert.Equal(ErrorKind.NotFound, result.Error?.Kind);
    }

    // ---- ETags, If-Match and 412 ----

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("*")]
    [InlineData(null)]
    public async Task WritesWithoutAnETagAreA400(string? ifMatch)
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        var api = fixture.Api;

        var results = new List<Result>
        {
            await api.UpdateProjectAsync(F.Editor, new UpdateProjectCommand(seed.ProjectRef, F.ProjectRequest(), ifMatch!), None),
            await api.DeleteProjectAsync(F.Editor, new DeleteProjectCommand(seed.ProjectRef, ifMatch!), None),
            await api.UpdateTaskAsync(F.Editor, new UpdateTaskCommand(seed.TaskRef, F.TaskRequest(), ifMatch!), None),
            await api.DeleteTaskAsync(F.Editor, new DeleteTaskCommand(seed.TaskRef, ifMatch!), None),
            await api.UpdateNoteAsync(F.Editor, new UpdateNoteCommand(seed.NoteRef, new ProjectNoteUpdateRequest("x"), ifMatch!), None),
            await api.DeleteNoteAsync(F.Editor, new DeleteNoteCommand(seed.NoteRef, ifMatch!), None),
        };

        Assert.All(results, result => Assert.Equal(ErrorKind.Validation, result.Error?.Kind));
        Assert.Empty(fixture.Audit.Entries);
    }

    [Fact]
    public async Task AStaleETagIsA412AndChangesNothing()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        var api = fixture.Api;
        const string Stale = "\"999\"";

        var results = new List<Result>
        {
            await api.UpdateProjectAsync(F.Editor, new UpdateProjectCommand(seed.ProjectRef, F.ProjectRequest(), Stale), None),
            await api.DeleteProjectAsync(F.Editor, new DeleteProjectCommand(seed.ProjectRef, Stale), None),
            await api.UpdateTaskAsync(F.Editor, new UpdateTaskCommand(seed.TaskRef, F.TaskRequest(), Stale), None),
            await api.DeleteTaskAsync(F.Editor, new DeleteTaskCommand(seed.TaskRef, Stale), None),
            await api.UpdateNoteAsync(F.Editor, new UpdateNoteCommand(seed.NoteRef, new ProjectNoteUpdateRequest("x"), Stale), None),
            await api.DeleteNoteAsync(F.Editor, new DeleteNoteCommand(seed.NoteRef, Stale), None),
        };

        Assert.All(results, result => Assert.Equal(ErrorKind.Conflict, result.Error?.Kind));
        Assert.All(results, result => Assert.Equal(412, NashaApi.Helpers.ApiProblems.StatusCodeFor(result.Error!, signedIn: true)));
        Assert.Equal(seed.Project, (await fixture.Store.GetProjectAsync(Vessels.Nasha, seed.Project.Value.Id, None)).Value);
        Assert.Equal(seed.Task, (await fixture.Store.GetTaskAsync(Vessels.Nasha, seed.Project.Value.Id, seed.Task.Value.Id, None)).Value);
        Assert.Equal(seed.Note, (await fixture.Store.GetNoteAsync(Vessels.Nasha, seed.Project.Value.Id, seed.Note.Value.Id, None)).Value);
        Assert.Empty(fixture.Audit.Entries);
    }

    // A stale edit is a 412 even when its body is also invalid: reloading comes first.
    [Fact]
    public async Task AStaleETagWinsOverAnInvalidBody()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();

        var result = await fixture.Api.UpdateProjectAsync(
            F.Editor, new UpdateProjectCommand(seed.ProjectRef, F.ProjectRequest() with { Title = "" }, "\"999\""), None);

        Assert.Equal(ErrorKind.Conflict, result.Error?.Kind);
    }

    [Fact]
    public async Task TheETagFromOneWriteIsTheOneForTheNext()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();

        var first = (await fixture.Api.UpdateTaskAsync(F.Editor, new UpdateTaskCommand(seed.TaskRef, F.TaskRequest(), seed.Task.ETag), None)).Value;
        var second = await fixture.Api.UpdateTaskAsync(
            F.Editor, new UpdateTaskCommand(seed.TaskRef, F.TaskRequest() with { Status = ProjectTaskStatus.Done }, first.Etag), None);
        var replayed = await fixture.Api.UpdateTaskAsync(F.Editor, new UpdateTaskCommand(seed.TaskRef, F.TaskRequest(), first.Etag), None);

        Assert.True(second.IsSuccess);
        Assert.Equal(ErrorKind.Conflict, replayed.Error?.Kind);
    }

    // ---- Concurrency ----

    [Fact]
    public async Task OfTwoEditsFromTheSameReadOnlyOneWins()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        var command = new UpdateProjectCommand(seed.ProjectRef, F.ProjectRequest(), seed.Project.ETag);

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => fixture.Api.UpdateProjectAsync(F.Editor, command, None))));

        Assert.Single(results, result => result.IsSuccess);
        Assert.All(results.Where(result => result.IsFailure), result => Assert.Equal(ErrorKind.Conflict, result.Error?.Kind));
        Assert.Single(fixture.Audit.Entries);
    }

    [Fact]
    public async Task ConcurrentCreatesEachGetTheirOwnIdAndAuditEntry()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();

        var notes = await Task.WhenAll(Enumerable.Range(0, 25).Select(noteIdx =>
            Task.Run(() => fixture.Api.CreateNoteAsync(F.Editor, new CreateNoteCommand(seed.ProjectRef, F.NoteRequest($"Entry {noteIdx}")), None))));

        Assert.All(notes, note => Assert.True(note.IsSuccess));
        Assert.Equal(25, notes.Select(note => note.Value.Id).Distinct().Count());
        Assert.Equal(25, fixture.Audit.Entries.Count);
    }

    // ---- Audit (X4, decision #38) ----

    [Fact]
    public async Task EveryWriteIsAuditedWithItsActionActorAndTarget()
    {
        var fixture = new F();
        var api = fixture.Api;
        var editor = F.Editor;

        var project = (await api.CreateProjectAsync(editor, new CreateProjectCommand(Vessels.Nasha, F.ProjectRequest()), None)).Value;
        var projectRef = new ProjectRef(Vessels.Nasha, project.Id);
        var updatedProject = (await api.UpdateProjectAsync(
            editor, new UpdateProjectCommand(projectRef, F.ProjectRequest() with { Status = ProjectStatus.Blocked, BlockedReason = "Parts" }, project.Etag), None)).Value;
        var task = (await api.CreateTaskAsync(editor, new CreateTaskCommand(projectRef, F.TaskRequest()), None)).Value;
        var taskRef = new TaskRef(Vessels.Nasha, project.Id, task.Id);
        var updatedTask = (await api.UpdateTaskAsync(editor, new UpdateTaskCommand(taskRef, F.TaskRequest(F.KeyOf(F.EditorId)), task.Etag), None)).Value;
        await api.DeleteTaskAsync(editor, new DeleteTaskCommand(taskRef, updatedTask.Etag), None);
        var note = (await api.CreateNoteAsync(editor, new CreateNoteCommand(projectRef, F.NoteRequest()), None)).Value;
        var noteRef = new NoteRef(Vessels.Nasha, project.Id, note.Id);
        var updatedNote = (await api.UpdateNoteAsync(editor, new UpdateNoteCommand(noteRef, new ProjectNoteUpdateRequest("Changed."), note.Etag), None)).Value;
        await api.DeleteNoteAsync(editor, new DeleteNoteCommand(noteRef, updatedNote.Etag), None);
        await api.DeleteProjectAsync(editor, new DeleteProjectCommand(projectRef, updatedProject.Etag), None);

        var entries = fixture.Audit.Entries;
        Assert.Equal(
            [
                AuditActions.ProjectCreate, AuditActions.ProjectUpdate, AuditActions.TaskCreate, AuditActions.TaskUpdate, AuditActions.TaskDelete,
                AuditActions.NoteCreate, AuditActions.NoteUpdate, AuditActions.NoteDelete, AuditActions.ProjectDelete,
            ],
            entries.Select(entry => entry.Action));
        Assert.Equal(
            [project.Id, project.Id, task.Id, task.Id, task.Id, note.Id, note.Id, note.Id, project.Id],
            entries.Select(entry => entry.TargetId));
        Assert.Equal(
            ["project", "project", "task", "task", "task", "note", "note", "note", "project"],
            entries.Select(entry => entry.TargetType));
        Assert.All(entries, entry =>
        {
            Assert.Equal(F.EditorId.ToString("D"), entry.Actor);
            Assert.Equal(Vessels.Nasha, entry.VesselId);
            Assert.Equal(F.Now, entry.At);
        });
        Assert.Equal(["status", "blockedReason"], entries[1].ChangedFields);
        Assert.Equal(["assignedTo"], entries[3].ChangedFields);
        Assert.Equal(["text"], entries[6].ChangedFields);
        Assert.Empty(entries[8].ChangedFields);
    }

    [Fact]
    public async Task ACreateListsTheFieldsItSet()
    {
        var fixture = new F();

        await fixture.Api.CreateProjectAsync(F.Editor, new CreateProjectCommand(Vessels.Nasha, F.ProjectRequest(new ProjectMoney(1m))), None);

        Assert.Equal(
            ["title", "description", "category", "priority", "status", "startDate", "dueDate", "money"],
            Assert.Single(fixture.Audit.Entries).ChangedFields);
    }

    // X4: names of what changed, never the values: no titles, note text, money or object ids of others.
    [Fact]
    public async Task AuditEntriesCarryFieldNamesNeverValues()
    {
        var fixture = new F();
        var request = F.ProjectRequest(new ProjectMoney(98765.43m)) with { Title = "Secret refit", Description = "Private words" };

        var project = (await fixture.Api.CreateProjectAsync(F.Owner, new CreateProjectCommand(Vessels.Nasha, request), None)).Value;
        await fixture.Api.CreateNoteAsync(
            F.Owner, new CreateNoteCommand(new ProjectRef(Vessels.Nasha, project.Id), F.NoteRequest("Diary entry text")), None);

        var json = JsonSerializer.Serialize(fixture.Audit.Entries, _web);
        foreach (var value in new[] { "Secret refit", "Private words", "98765", "12.34", "Diary entry text", "Plumbing", "navin" })
        {
            Assert.DoesNotContain(value, json, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task ANoOpUpdateIsStillAuditedWithNothingChanged()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();

        await fixture.Api.UpdateNoteAsync(F.Editor, new UpdateNoteCommand(seed.NoteRef, new ProjectNoteUpdateRequest(seed.Note.Value.Text), seed.Note.ETag), None);

        Assert.Empty(Assert.Single(fixture.Audit.Entries).ChangedFields);
    }

    public static TheoryData<string> EveryWrite() =>
        ["CreateProject", "UpdateProject", "DeleteProject", "CreateTask", "UpdateTask", "DeleteTask", "CreateNote", "UpdateNote", "DeleteNote"];

    // Each write as an Editor on the seed, given the request token.
    private static Func<CancellationToken, Task<Result>> Write(F fixture, LogbookSeed seed, string write)
    {
        var api = fixture.Api;
        var editor = F.Editor;
        return write switch
        {
            "CreateProject" => async token => await api.CreateProjectAsync(editor, new CreateProjectCommand(Vessels.Nasha, F.ProjectRequest()), token),
            "UpdateProject" => async token => await api.UpdateProjectAsync(editor, new UpdateProjectCommand(seed.ProjectRef, F.ProjectRequest(), seed.Project.ETag), token),
            "DeleteProject" => async token => await api.DeleteProjectAsync(editor, new DeleteProjectCommand(seed.ProjectRef, seed.Project.ETag), token),
            "CreateTask" => async token => await api.CreateTaskAsync(editor, new CreateTaskCommand(seed.ProjectRef, F.TaskRequest()), token),
            "UpdateTask" => async token => await api.UpdateTaskAsync(editor, new UpdateTaskCommand(seed.TaskRef, F.TaskRequest(), seed.Task.ETag), token),
            "DeleteTask" => async token => await api.DeleteTaskAsync(editor, new DeleteTaskCommand(seed.TaskRef, seed.Task.ETag), token),
            "CreateNote" => async token => await api.CreateNoteAsync(editor, new CreateNoteCommand(seed.ProjectRef, F.NoteRequest("Secret note")), token),
            "UpdateNote" => async token => await api.UpdateNoteAsync(
                editor, new UpdateNoteCommand(seed.NoteRef, new ProjectNoteUpdateRequest("Secret note"), seed.Note.ETag), token),
            "DeleteNote" => async token => await api.DeleteNoteAsync(editor, new DeleteNoteCommand(seed.NoteRef, seed.Note.ETag), token),
            _ => throw new ArgumentOutOfRangeException(nameof(write)),
        };
    }

    // Fail loudly: the exception reaches the host, which answers 500; it is logged at Error, without values.
    [Theory]
    [MemberData(nameof(EveryWrite))]
    public async Task AFailedAuditAppendThrowsAndIsLoggedAtError(string write)
    {
        var fixture = new F(new ThrowingAuditLog());
        var seed = await fixture.SeedAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() => Write(fixture, seed, write)(None));

        var record = Assert.Single(fixture.Logger.Collector.GetSnapshot());
        Assert.Equal(LogLevel.Error, record.Level);
        Assert.NotNull(record.Exception);
        Assert.DoesNotContain("Secret", record.Message, StringComparison.Ordinal);
    }

    // X4: a caller who disconnects after the store write (their token cancelled) still leaves the write audited.
    [Theory]
    [MemberData(nameof(EveryWrite))]
    public async Task ACancelledRequestAfterTheWriteIsStillAudited(string write)
    {
        var audit = new CancellationRespectingAuditLog();
        var fixture = new F(audit);
        var seed = await fixture.SeedAsync();
        using var disconnected = new CancellationTokenSource();
        await disconnected.CancelAsync();

        var result = await Write(fixture, seed, write)(disconnected.Token);

        Assert.True(result.IsSuccess, result.ToString());
        Assert.Single(audit.Inner.Entries);
    }

    // ---- Cross-parent reach (X7) ----

    public static TheoryData<string, string> TaskAndNoteWritesThroughTheWrongParent()
    {
        var data = new TheoryData<string, string>();
        foreach (var write in new[] { "UpdateTask", "DeleteTask", "UpdateNote", "DeleteNote" })
        {
            data.Add(write, "project");
            data.Add(write, "vessel");
        }

        return data;
    }

    // The right id and ETag through another project or vessel is a 404, and nothing changes.
    [Theory]
    [MemberData(nameof(TaskAndNoteWritesThroughTheWrongParent))]
    public async Task TasksAndNotesCantBeReachedThroughTheWrongParent(string write, string wrong)
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        var other = await fixture.SeedAsync();
        await fixture.SeedAsync(Vessels.Sim);
        var api = fixture.Api;
        var owner = F.Owner;
        TaskRef ViaWrongParent(TaskRef task) => wrong == "project" ? task with { ProjectId = other.Project.Value.Id } : task with { VesselId = Vessels.Sim };
        NoteRef ViaWrongNoteParent(NoteRef note) => wrong == "project" ? note with { ProjectId = other.Project.Value.Id } : note with { VesselId = Vessels.Sim };

        Result result = write switch
        {
            "UpdateTask" => await api.UpdateTaskAsync(owner, new UpdateTaskCommand(ViaWrongParent(seed.TaskRef), F.TaskRequest(), seed.Task.ETag), None),
            "DeleteTask" => await api.DeleteTaskAsync(owner, new DeleteTaskCommand(ViaWrongParent(seed.TaskRef), seed.Task.ETag), None),
            "UpdateNote" => await api.UpdateNoteAsync(
                owner, new UpdateNoteCommand(ViaWrongNoteParent(seed.NoteRef), new ProjectNoteUpdateRequest("Moved?"), seed.Note.ETag), None),
            "DeleteNote" => await api.DeleteNoteAsync(owner, new DeleteNoteCommand(ViaWrongNoteParent(seed.NoteRef), seed.Note.ETag), None),
            _ => throw new ArgumentOutOfRangeException(nameof(write)),
        };

        Assert.Equal(ErrorKind.NotFound, result.Error?.Kind);
        Assert.Equal(seed.Task, (await fixture.Store.GetTaskAsync(Vessels.Nasha, seed.Project.Value.Id, seed.Task.Value.Id, None)).Value);
        Assert.Equal(seed.Note, (await fixture.Store.GetNoteAsync(Vessels.Nasha, seed.Project.Value.Id, seed.Note.Value.Id, None)).Value);
        Assert.Empty(fixture.Audit.Entries);
    }

    [Fact]
    public async Task TasksAndNotesAreOnlyReadThroughTheirOwnProjectAndVessel()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        var other = await fixture.SeedAsync();
        var sim = await fixture.SeedAsync(Vessels.Sim);

        var otherDetail = (await fixture.Api.GetProjectAsync(F.Owner, other.ProjectRef, None)).Value;
        var otherNotes = (await fixture.Api.ListNotesAsync(F.Owner, other.ProjectRef, None)).Value;
        var simDetail = (await fixture.Api.GetProjectAsync(F.Owner, sim.ProjectRef, None)).Value;
        var crossVesselNotes = await fixture.Api.ListNotesAsync(F.Owner, seed.ProjectRef with { VesselId = Vessels.Sim }, None);

        Assert.Equal([other.Task.Value.Id], otherDetail.Tasks.Select(task => task.Id));
        Assert.Equal([other.Note.Value.Id], otherNotes.Notes.Select(note => note.Id));
        Assert.Equal([sim.Task.Value.Id], simDetail.Tasks.Select(task => task.Id));
        Assert.Equal([sim.Note.Value.Id], simDetail.LatestNotes.Select(note => note.Id));
        Assert.Equal(ErrorKind.NotFound, crossVesselNotes.Error?.Kind);
    }

    // ---- Per-field 400s (RFC 9457 "errors", ASP.NET Core's HttpValidationProblemDetails) ----

    [Fact]
    public async Task AnInvalidRequestNamesEveryBadField()
    {
        var fixture = new F();
        var request = F.ProjectRequest(new ProjectMoney(-5m)) with { Title = "", Category = "Sails" };

        var result = await fixture.Api.CreateProjectAsync(F.Editor, new CreateProjectCommand(Vessels.Nasha, request), None);

        var problem = Assert.IsType<Microsoft.AspNetCore.Http.HttpValidationProblemDetails>(
            NashaApi.Helpers.ApiProblems.ToProblemDetails(result.Error!, signedIn: true));
        Assert.Equal(400, problem.Status);
        Assert.Equal(["title", "category", "money.budget"], problem.Errors.Keys);
        Assert.Equal(problem.Errors["title"][0], problem.Detail);
    }

    [Fact]
    public void EveryValidationProblemHasAnErrorsMapAndOthersDont()
    {
        var plain = NashaApi.Helpers.ApiProblems.ToProblemDetails(Error.Validation("The request needs a body."), signedIn: true);
        var ifMatch = NashaApi.Helpers.ApiProblems.ToProblemDetails(Error.Validation("If-Match", "Send the etag."), signedIn: true);
        var notFound = NashaApi.Helpers.ApiProblems.ToProblemDetails(Error.NotFound("Gone."), signedIn: true);

        Assert.Empty(Assert.IsType<Microsoft.AspNetCore.Http.HttpValidationProblemDetails>(plain).Errors);
        Assert.Equal(["Send the etag."], Assert.IsType<Microsoft.AspNetCore.Http.HttpValidationProblemDetails>(ifMatch).Errors["If-Match"]);
        Assert.IsNotType<Microsoft.AspNetCore.Http.HttpValidationProblemDetails>(notFound);
    }

    // ---- Tasks ----

    [Fact]
    public async Task ATaskBelongsToItsProjectAndIsShownInTheDetail()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();

        var task = (await fixture.Api.CreateTaskAsync(F.Editor, new CreateTaskCommand(seed.ProjectRef, F.TaskRequest()), None)).Value;
        var detail = (await fixture.Api.GetProjectAsync(F.Crew, seed.ProjectRef, None)).Value;

        Assert.Equal(seed.Project.Value.Id, task.ProjectId);
        Assert.Equal(F.Now, task.UpdatedAt);
        // Guid v7 orders by millisecond only, so two tasks made in the same millisecond may list either way.
        Assert.Equal(new[] { seed.Task.Value.Id, task.Id }.Order(StringComparer.Ordinal), detail.Tasks.Select(item => item.Id).Order(StringComparer.Ordinal));
    }

    // ---- People (decision #43): person keys, the directory, former members ----

    // An unknown key, a name, an email, the object id itself, or someone who can't be assigned (ShoreContact): all 400.
    public static TheoryData<string> UnassignableKeys() =>
    [
        "Navin",
        "navin@example.com",
        "AAAAAAAAAAAAAAAA",
        LogbookApiFixture.OwnerId.ToString("D"),
        LogbookApiFixture.KeyOf(LogbookApiFixture.ShoreId),
        LogbookApiFixture.KeyOf(LogbookApiFixture.UnlistedEditorId),
    ];

    [Theory]
    [MemberData(nameof(UnassignableKeys))]
    public async Task AnUnassignableKeyIsA400OnAssignedTo(string assignedTo)
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();

        var created = await fixture.Api.CreateTaskAsync(F.Editor, new CreateTaskCommand(seed.ProjectRef, F.TaskRequest(assignedTo)), None);
        var updated = await fixture.Api.UpdateTaskAsync(F.Editor, new UpdateTaskCommand(seed.TaskRef, F.TaskRequest(assignedTo), seed.Task.ETag), None);

        Assert.Equal(["assignedTo"], created.Error?.FieldErrors?.Keys);
        Assert.Equal(["assignedTo"], updated.Error?.FieldErrors?.Keys);
        Assert.Empty(fixture.Audit.Entries);
    }

    // Every bad field at once: the assignee alongside the rest.
    [Fact]
    public async Task AnUnknownKeyIsReportedWithTheOtherFieldErrors()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();

        var result = await fixture.Api.CreateTaskAsync(F.Editor, new CreateTaskCommand(seed.ProjectRef, F.TaskRequest("nobody") with { Name = "" }), None);

        Assert.Equal(["assignedTo", "name"], result.Error?.FieldErrors?.Keys.Order(StringComparer.Ordinal));
    }

    // The key goes in, the object id is stored, and the same key and the person's name come back out.
    [Fact]
    public async Task APersonKeyRoundTripsThroughTheStoredObjectId()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        var key = F.KeyOf(F.CrewId);

        var task = (await fixture.Api.CreateTaskAsync(F.Editor, new CreateTaskCommand(seed.ProjectRef, F.TaskRequest(key)), None)).Value;

        var stored = (await fixture.Store.GetTaskAsync(Vessels.Nasha, seed.Project.Value.Id, task.Id, None)).Value.Value;
        Assert.Equal(F.CrewId.ToString("D"), stored.AssignedTo);
        Assert.Equal((key, "Alex Crew"), (task.AssignedTo, task.AssignedToName));
        var detail = (await fixture.Api.GetProjectAsync(F.Crew, seed.ProjectRef, None)).Value;
        Assert.Equal((key, "Alex Crew"), detail.Tasks.Where(item => item.Id == task.Id).Select(item => (item.AssignedTo, item.AssignedToName)).Single());
        Assert.DoesNotContain(F.CrewId.ToString("D"), JsonSerializer.Serialize(detail, _web), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PersonKeysAreStableOpaqueAndDistinct()
    {
        var owner = F.KeyOf(F.OwnerId);

        Assert.Equal(owner, PersonKeys.For(IdentityKey.ForObjectId(F.OwnerId)));
        Assert.Equal(16, owner.Length);
        Assert.Matches("^[A-Za-z0-9_-]{16}$", owner);
        Assert.DoesNotContain(F.OwnerId.ToString("N")[..8], owner, StringComparison.OrdinalIgnoreCase);
        Assert.NotEqual(owner, F.KeyOf(F.EditorId));

        // Pinned (computed independently: base64url of the first 12 bytes of SHA-256), so changing the derivation is deliberate.
        Assert.Equal("45LuSPl_uYhgfDoA", owner);
    }

    // Someone who leaves the portal stays on their tasks as "Former member", and editing the task doesn't need reassigning.
    [Fact]
    public async Task AFormerMemberIsNamedSoAndTheirTasksStayEditable()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        fixture.Directory.People.RemoveAll(person => person.DisplayName == "Shannon");
        var shannonsKey = F.KeyOf(F.EditorId);

        var detail = (await fixture.Api.GetProjectAsync(F.Crew, seed.ProjectRef, None)).Value;
        var list = (await fixture.Api.ListProjectsAsync(F.Crew, new ListProjectsQuery(Vessels.Nasha), None)).Value;
        var renamed = await fixture.Api.UpdateTaskAsync(
            F.Owner, new UpdateTaskCommand(seed.TaskRef, F.TaskRequest(shannonsKey) with { Name = "Book the rigger again" }, seed.Task.ETag), None);
        var settings = (await fixture.Api.GetSettingsAsync(F.Owner, Vessels.Nasha, None)).Value;

        Assert.Equal((shannonsKey, LogbookPeople.FormerMember), (detail.Tasks[0].AssignedTo, detail.Tasks[0].AssignedToName));
        Assert.Equal(LogbookPeople.FormerMember, list.AllItems()[0].Tasks[0].AssignedToName);
        Assert.True(renamed.IsSuccess);
        Assert.Equal(F.EditorId.ToString("D"), (await fixture.Store.GetTaskAsync(Vessels.Nasha, seed.Project.Value.Id, seed.Task.Value.Id, None)).Value.Value.AssignedTo);
        Assert.DoesNotContain(shannonsKey, settings.Assignees.Select(assignee => assignee.Key));

        // Assigning a former member to another task is refused.
        var elsewhere = await fixture.Api.CreateTaskAsync(F.Owner, new CreateTaskCommand(seed.ProjectRef, F.TaskRequest(shannonsKey)), None);
        Assert.Equal(["assignedTo"], elsewhere.Error?.FieldErrors?.Keys);
    }

    // Lost the assignable role but still in the directory (now ShoreContact only): named, not offered for new tasks.
    [Fact]
    public async Task SomeoneWhoLostTheirRoleIsStillNamed()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        var shannon = fixture.Directory.People.Single(person => person.DisplayName == "Shannon");
        fixture.Directory.People[fixture.Directory.People.IndexOf(shannon)] = shannon with { Roles = ["shorecontact"] };

        var detail = (await fixture.Api.GetProjectAsync(F.Crew, seed.ProjectRef, None)).Value;
        var settings = (await fixture.Api.GetSettingsAsync(F.Crew, Vessels.Nasha, None)).Value;

        Assert.Equal("Shannon", detail.Tasks[0].AssignedToName);
        Assert.DoesNotContain("Shannon", settings.Assignees.Select(assignee => assignee.Name));
    }

    [Fact]
    public async Task TheAssignableRolesComeFromSettings()
    {
        var fixture = new F();
        fixture.Settings.AssignableRoles = ["owner", "shorecontact"];

        var settings = (await fixture.Api.GetSettingsAsync(F.Owner, Vessels.Nasha, None)).Value;

        Assert.Equal(["Navin", "Sam Shore"], settings.Assignees.Select(assignee => assignee.Name));
    }

    // A directory failure is the host's 5xx, never an empty or made-up list (decision #43).
    public static TheoryData<string> CallsThatNeedPeople() =>
        ["GetSettings", "ListProjects", "GetProject", "ListNotes", "CreateTask", "UpdateTask", "CreateNote", "UpdateNote"];

    [Theory]
    [MemberData(nameof(CallsThatNeedPeople))]
    public async Task ADirectoryFailureFailsTheCall(string call)
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        fixture.Directory.Fails = true;
        var api = fixture.Api;
        Func<Task> run = call switch
        {
            "GetSettings" => () => api.GetSettingsAsync(F.Crew, Vessels.Nasha, None),
            "ListProjects" => () => api.ListProjectsAsync(F.Crew, new ListProjectsQuery(Vessels.Nasha), None),
            "GetProject" => () => api.GetProjectAsync(F.Crew, seed.ProjectRef, None),
            "ListNotes" => () => api.ListNotesAsync(F.Crew, seed.ProjectRef, None),
            "CreateTask" => () => api.CreateTaskAsync(F.Editor, new CreateTaskCommand(seed.ProjectRef, F.TaskRequest()), None),
            "UpdateTask" => () => api.UpdateTaskAsync(F.Editor, new UpdateTaskCommand(seed.TaskRef, F.TaskRequest(), seed.Task.ETag), None),
            "CreateNote" => () => api.CreateNoteAsync(F.Editor, new CreateNoteCommand(seed.ProjectRef, F.NoteRequest()), None),
            "UpdateNote" => () => api.UpdateNoteAsync(F.Editor, new UpdateNoteCommand(seed.NoteRef, new ProjectNoteUpdateRequest("x"), seed.Note.ETag), None),
            _ => throw new ArgumentOutOfRangeException(nameof(call)),
        };

        await Assert.ThrowsAsync<HttpRequestException>(run);
    }

    // Task writes resolve people before storing, so a failure there stores and audits nothing.
    [Fact]
    public async Task ADirectoryFailureBeforeATaskWriteChangesNothing()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        fixture.Directory.Fails = true;

        await Assert.ThrowsAsync<HttpRequestException>(() => fixture.Api.CreateTaskAsync(F.Editor, new CreateTaskCommand(seed.ProjectRef, F.TaskRequest()), None));

        Assert.Single((await fixture.Store.ListTasksAsync(Vessels.Nasha, seed.Project.Value.Id, None)).Value);
        Assert.Empty(fixture.Audit.Entries);
    }

    // The dashboard and deletes name nobody, so they don't depend on the directory; refused callers never reach it.
    [Fact]
    public async Task OnlyCallsThatNamePeopleReadTheDirectory()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        fixture.Directory.Fails = true;

        Assert.True((await fixture.Api.GetDashboardAsync(F.Crew, Vessels.Nasha, None)).IsSuccess);
        Assert.True((await fixture.Api.DeleteTaskAsync(F.Editor, new DeleteTaskCommand(seed.TaskRef, seed.Task.ETag), None)).IsSuccess);
        Assert.Equal(ErrorKind.Forbidden, (await fixture.Api.GetSettingsAsync(F.As(LogbookCaller.ShoreContact), Vessels.Nasha, None)).Error?.Kind);
        Assert.Equal(0, fixture.Directory.Calls);
    }

    [Fact]
    public async Task OneDirectoryReadPerCall()
    {
        var fixture = new F();
        await fixture.SeedAsync();
        await fixture.SeedAsync();

        await fixture.Api.ListProjectsAsync(F.Crew, new ListProjectsQuery(Vessels.Nasha), None);

        Assert.Equal(1, fixture.Directory.Calls);
    }

    [Fact]
    public async Task AnEmptyAssigneeMeansNoOne()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();

        var task = (await fixture.Api.CreateTaskAsync(F.Editor, new CreateTaskCommand(seed.ProjectRef, F.TaskRequest(string.Empty)), None)).Value;

        Assert.Null(task.AssignedTo);
    }

    [Fact]
    public async Task ATaskOnAnotherProjectIsNotFound()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        var other = await fixture.SeedAsync();

        var result = await fixture.Api.UpdateTaskAsync(
            F.Editor, new UpdateTaskCommand(seed.TaskRef with { ProjectId = other.Project.Value.Id }, F.TaskRequest(), seed.Task.ETag), None);

        Assert.Equal(ErrorKind.NotFound, result.Error?.Kind);
    }

    // ---- Project delete cascades ----

    [Fact]
    public async Task DeletingAProjectTakesItsTasksAndNotes()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        var kept = await fixture.SeedAsync();

        var deleted = await fixture.Api.DeleteProjectAsync(F.Owner, new DeleteProjectCommand(seed.ProjectRef, seed.Project.ETag), None);

        Assert.True(deleted.IsSuccess);
        Assert.Equal(ErrorKind.NotFound, (await fixture.Api.GetProjectAsync(F.Owner, seed.ProjectRef, None)).Error?.Kind);
        Assert.Equal(ErrorKind.NotFound, (await fixture.Store.GetTaskAsync(Vessels.Nasha, seed.Project.Value.Id, seed.Task.Value.Id, None)).Error?.Kind);
        Assert.Equal(ErrorKind.NotFound, (await fixture.Store.GetNoteAsync(Vessels.Nasha, seed.Project.Value.Id, seed.Note.Value.Id, None)).Error?.Kind);
        Assert.True((await fixture.Api.GetProjectAsync(F.Owner, kept.ProjectRef, None)).IsSuccess);
    }

    // ---- Notes (decision #40) ----

    [Fact]
    public async Task TheServerRecordsWhenAndWhoWroteANote()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();

        var byOwner = (await fixture.Api.CreateNoteAsync(F.Owner, new CreateNoteCommand(seed.ProjectRef, F.NoteRequest()), None)).Value;
        var byEditor = (await fixture.Api.CreateNoteAsync(F.Editor, new CreateNoteCommand(seed.ProjectRef, F.NoteRequest()), None)).Value;
        var byUnlisted = (await fixture.Api.CreateNoteAsync(
            ApiHarness.SignedIn(F.UnlistedEditorId, Role.Editor), new CreateNoteCommand(seed.ProjectRef, F.NoteRequest()), None)).Value;
        var byUnlistedOwner = (await fixture.Api.CreateNoteAsync(
            ApiHarness.SignedIn(F.UnlistedEditorId, Role.Owner, Role.Editor), new CreateNoteCommand(seed.ProjectRef, F.NoteRequest()), None)).Value;

        Assert.Equal(F.Now, byOwner.RecordedAt);
        Assert.Equal(TimeSpan.Zero, byOwner.RecordedAt.Offset);
        Assert.Equal("Navin", byOwner.AuthorName);
        Assert.Equal("Shannon", byEditor.AuthorName);
        Assert.Equal("Editor", byUnlisted.AuthorName);
        Assert.Equal("Owner", byUnlistedOwner.AuthorName);
        var stored = (await fixture.Store.GetNoteAsync(Vessels.Nasha, seed.Project.Value.Id, byOwner.Id, None)).Value.Value;
        Assert.Equal(Role.Owner, stored.AuthorRole);
        Assert.Equal(F.OwnerId.ToString("D"), stored.Stamp.CreatedBy);
        Assert.DoesNotContain(F.OwnerId.ToString("D"), JsonSerializer.Serialize(byOwner, _web), StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FileAttachmentsAreRefusedUntilTheUploadJob(bool isMoney)
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        var request = new ProjectNoteRequest("Photo of the chainplate", [new(NoteAttachmentKind.Photo, "c.jpg", "image/jpeg", 100, isMoney)]);

        var result = await fixture.Api.CreateNoteAsync(F.Owner, new CreateNoteCommand(seed.ProjectRef, request), None);

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
        Assert.Single((await fixture.Store.ListNotesAsync(Vessels.Nasha, seed.Project.Value.Id, None)).Value);
    }

    [Fact]
    public async Task AnEmptyAttachmentListIsNoAttachments()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();

        var result = await fixture.Api.CreateNoteAsync(F.Editor, new CreateNoteCommand(seed.ProjectRef, new ProjectNoteRequest("Text", [])), None);

        Assert.Empty(result.Value.Attachments);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task ABlankNoteIsA400(string text)
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();

        var created = await fixture.Api.CreateNoteAsync(F.Editor, new CreateNoteCommand(seed.ProjectRef, F.NoteRequest(text)), None);
        var updated = await fixture.Api.UpdateNoteAsync(F.Editor, new UpdateNoteCommand(seed.NoteRef, new ProjectNoteUpdateRequest(text), seed.Note.ETag), None);

        Assert.Equal(ErrorKind.Validation, created.Error?.Kind);
        Assert.Equal(ErrorKind.Validation, updated.Error?.Kind);
        Assert.Empty(fixture.Audit.Entries);
    }

    [Fact]
    public async Task UpdatingANoteChangesOnlyItsText()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        fixture.Clock.Now = F.Now.AddDays(1);

        var updated = (await fixture.Api.UpdateNoteAsync(
            F.Editor, new UpdateNoteCommand(seed.NoteRef, new ProjectNoteUpdateRequest("Rigger booked for 6 January."), seed.Note.ETag), None)).Value;

        var stored = (await fixture.Store.GetNoteAsync(Vessels.Nasha, seed.Project.Value.Id, seed.Note.Value.Id, None)).Value.Value;
        Assert.Equal(seed.Note.Value with { Text = "Rigger booked for 6 January.", Stamp = stored.Stamp }, stored);
        Assert.Equal(seed.Note.Value.Stamp with { UpdatedBy = F.EditorId.ToString("D"), UpdatedAt = F.Now.AddDays(1) }, stored.Stamp);
        Assert.Equal(seed.Note.Value.RecordedAt, updated.RecordedAt);
        Assert.Equal(F.Now.AddDays(1), updated.UpdatedAt);
        Assert.Equal("Navin", updated.AuthorName);
    }

    [Fact]
    public async Task NotesAreNewestFirstAndTheDetailHasTheLatestFiveAndTheTotal()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        var created = new List<string>();
        for (var noteIdx = 0; noteIdx < 7; noteIdx++)
        {
            fixture.Clock.Now = F.Now.AddMinutes(noteIdx);
            created.Add((await fixture.Api.CreateNoteAsync(F.Editor, new CreateNoteCommand(seed.ProjectRef, F.NoteRequest($"Entry {noteIdx}")), None)).Value.Id);
        }

        var notes = (await fixture.Api.ListNotesAsync(F.Crew, seed.ProjectRef, None)).Value;
        var detail = (await fixture.Api.GetProjectAsync(F.Crew, seed.ProjectRef, None)).Value;

        var newestFirst = created.AsEnumerable().Reverse().Append(seed.Note.Value.Id).ToList();
        Assert.Equal(newestFirst, notes.Notes.Select(note => note.Id));
        Assert.Equal(newestFirst.Take(LogbookLimits.NotesOnProjectDetail), detail.LatestNotes.Select(note => note.Id));
        Assert.Equal(8, detail.NotesTotal);
    }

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
