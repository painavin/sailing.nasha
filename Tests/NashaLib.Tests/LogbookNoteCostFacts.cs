/*
 * Module Name
 *
 *      LogbookNoteCostFacts.cs
 *
 * Abstract
 *
 *      A note's cost and the project's computed spent total (decision #52): validation, Money-area redaction in every response,
 *      the sum over all notes on every read path, edits, the audit trail, and old documents that carry no cost or a legacy actualCost.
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
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

using NashaApi.Apis;
using NashaApi.Helpers;

using NashaLib.Domain;
using NashaLib.Domain.Logbook;
using NashaLib.Storage;
using NashaLib.Storage.Cosmos;

using Xunit;

using F = NashaLib.Tests.LogbookApiFixture;

namespace NashaLib.Tests;

public class LogbookNoteCostFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static readonly JsonSerializerOptions _web = new(JsonSerializerDefaults.Web);

    private static ProjectNote NoteWith(decimal? cost) =>
        new("n1", Vessels.Nasha, "p1", "Fitted the tee.", F.Now, [], Role.Editor, F.Stamp(F.EditorId, F.Now)) { Cost = cost };

    private static async Task<ProjectNoteResponse> AddAsync(F fixture, LogbookSeed seed, decimal? cost, NashaPrincipal? caller = null) =>
        (await fixture.Api.CreateNoteAsync(
            caller ?? F.Editor, new CreateNoteCommand(seed.ProjectRef, F.NoteRequest() with { Cost = cost }), None)).Value;

    private static async Task<ProjectMoneyResponse?> SpentOfAsync(F fixture, LogbookSeed seed, NashaPrincipal? caller = null) =>
        (await fixture.Api.GetProjectAsync(caller ?? F.Owner, seed.ProjectRef, None)).Value.Project.Money;

    // ---- rules ----

    [Theory]
    [InlineData(0.0, true)]
    [InlineData(0.01, true)]
    [InlineData(-0.01, false)]
    [InlineData(null, true)]
    public void ACostIsNotNegativeAndZeroIsFine(double? cost, bool valid)
    {
        var result = LogbookRules.ValidateNote(NoteWith((decimal?)cost));

        Assert.Equal(valid, result.IsSuccess);
        if (!valid)
        {
            Assert.Equal(["cost"], result.Error?.FieldErrors?.Keys);
            Assert.Equal("The cost can't be negative.", result.Error?.FieldErrors?["cost"][0]);
        }
    }

    // ---- the API ----

    [Fact]
    public async Task ANoteWithACostChangesTheProjectsSpentTotal()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        Assert.Null((await SpentOfAsync(fixture, seed))?.Spent);

        var note = await AddAsync(fixture, seed, 120.5m);
        await AddAsync(fixture, seed, 30m);
        await AddAsync(fixture, seed, null);

        Assert.Equal(120.5m, note.Cost);
        Assert.Equal(150.5m, (await SpentOfAsync(fixture, seed))?.Spent);
        Assert.Equal(F.SeededBudget, (await SpentOfAsync(fixture, seed))?.Budget);
        Assert.Contains("cost", fixture.Audit.Entries[^3].ChangedFields);
    }

    [Fact]
    public async Task TheTotalSumsEveryNoteNotJustTheOnesShownOnTheDetail()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        var count = LogbookLimits.NotesOnProjectDetail + 3;
        for (var noteIdx = 0; noteIdx < count; noteIdx++)
        {
            await AddAsync(fixture, seed, 10m);
        }

        var detail = (await fixture.Api.GetProjectAsync(F.Owner, seed.ProjectRef, None)).Value;
        var listed = (await fixture.Api.ListProjectsAsync(F.Owner, new ListProjectsQuery(Vessels.Nasha), None)).Value
            .Sections.SelectMany(section => section.Items).Single(item => item.Project.Id == seed.Project.Value.Id);
        var dashboard = (await fixture.Api.GetDashboardAsync(F.Owner, Vessels.Nasha, None)).Value;

        Assert.Equal(LogbookLimits.NotesOnProjectDetail, detail.LatestNotes.Count);
        Assert.Equal(count * 10m, detail.Project.Money?.Spent);
        Assert.Equal(count * 10m, listed.Project.Money?.Spent);
        Assert.Equal(count * 10m, Assert.Single(dashboard.Money!).Spent);
        Assert.Equal(count * 10m, dashboard.Panels.SelectMany(panel => panel.Projects)
            .First(project => project.Id == seed.Project.Value.Id).Money?.Spent);
    }

    [Fact]
    public async Task AProjectWithNoBudgetStillShowsWhatWasSpent()
    {
        var fixture = new F();
        var created = (await fixture.Api.CreateProjectAsync(
            F.Owner, new CreateProjectCommand(Vessels.Nasha, F.ProjectRequest() with { Money = null }), None)).Value;
        var projectRef = new ProjectRef(Vessels.Nasha, created.Id);
        await fixture.Api.CreateNoteAsync(F.Owner, new CreateNoteCommand(projectRef, F.NoteRequest() with { Cost = 42m }), None);

        var money = (await fixture.Api.GetProjectAsync(F.Owner, projectRef, None)).Value.Project.Money;

        Assert.Equal((null, 42m, "USD"), (money?.Budget, money?.Spent, money?.Currency));
        Assert.Null(created.Money);
    }

    [Fact]
    public async Task ANegativeCostIsA400OnCostAndNothingIsStored()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();

        var created = await fixture.Api.CreateNoteAsync(F.Owner, new CreateNoteCommand(seed.ProjectRef, F.NoteRequest() with { Cost = -1m }), None);
        var updated = await fixture.Api.UpdateNoteAsync(
            F.Owner, new UpdateNoteCommand(seed.NoteRef, new ProjectNoteUpdateRequest("x") { Cost = -5m }, seed.Note.ETag), None);

        Assert.Equal(["cost"], created.Error?.FieldErrors?.Keys);
        Assert.Equal(["cost"], updated.Error?.FieldErrors?.Keys);
        Assert.Null((await SpentOfAsync(fixture, seed))?.Spent);
    }

    [Fact]
    public async Task EditingChangesTheTextAndTheCostAndNothingElse()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        var note = await AddAsync(fixture, seed, 100m, F.Owner);
        var noteRef = new NoteRef(Vessels.Nasha, seed.Project.Value.Id, note.Id);

        var edited = (await fixture.Api.UpdateNoteAsync(
            F.Editor, new UpdateNoteCommand(noteRef, new ProjectNoteUpdateRequest("Tee fitted.") { Cost = 75m }, note.Etag), None)).Value;

        Assert.Equal((75m, "Tee fitted."), (edited.Cost, edited.Text));
        Assert.Equal((note.RecordedAt, note.AuthorName), (edited.RecordedAt, edited.AuthorName));
        Assert.Equal(75m, (await SpentOfAsync(fixture, seed))?.Spent);
        Assert.Equal(["text", "cost"], fixture.Audit.Entries[^1].ChangedFields);

        var costOnly = (await fixture.Api.UpdateNoteAsync(
            F.Editor, new UpdateNoteCommand(noteRef, new ProjectNoteUpdateRequest("Tee fitted.") { Cost = 80m }, edited.Etag), None)).Value;
        Assert.Equal(["cost"], fixture.Audit.Entries[^1].ChangedFields);

        var cleared = (await fixture.Api.UpdateNoteAsync(
            F.Editor, new UpdateNoteCommand(noteRef, new ProjectNoteUpdateRequest("Tee fitted."), costOnly.Etag), None)).Value;
        Assert.Null(cleared.Cost);
        Assert.Null((await SpentOfAsync(fixture, seed))?.Spent);
    }

    [Fact]
    public async Task DeletingANoteTakesItsCostOffTheTotal()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        await AddAsync(fixture, seed, 10m);
        var gone = await AddAsync(fixture, seed, 5m);

        var deleted = await fixture.Api.DeleteNoteAsync(
            F.Owner, new DeleteNoteCommand(new NoteRef(Vessels.Nasha, seed.Project.Value.Id, gone.Id), gone.Etag), None);

        Assert.True(deleted.IsSuccess);
        Assert.Equal(10m, (await SpentOfAsync(fixture, seed))?.Spent);
    }

    // Clients can't set the total: an actualCost or spent in a request body is ignored, and the stored project never carries one.
    [Fact]
    public async Task ATotalSentInAProjectRequestIsIgnored()
    {
        var fixture = new F();
        var request = JsonSerializer.Deserialize<ProjectRequest>(
            """
            {"title":"Rig","category":"Rigging","priority":"Normal","status":"Planned",
             "money":{"budget":100,"actualCost":9999,"spent":9999,"currency":"USD"}}
            """,
            _web)!;

        var created = (await fixture.Api.CreateProjectAsync(F.Owner, new CreateProjectCommand(Vessels.Nasha, request), None)).Value;

        Assert.Equal(100m, created.Money?.Budget);
        Assert.Null(created.Money?.Spent);
        var stored = (await fixture.Store.GetProjectAsync(Vessels.Nasha, created.Id, None)).Value.Value;
        Assert.DoesNotContain("9999", CosmosDocumentMapping.ToDocument(stored).ToJsonString(), StringComparison.Ordinal);
    }

    // Decision #36: Crew read notes but are sent no cost, no budget and no total in any response.
    [Fact]
    public async Task NoResponseToCrewCarriesACostABudgetOrATotal()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        await AddAsync(fixture, seed, 777.77m);
        var crew = F.Crew;

        var notes = (await fixture.Api.ListNotesAsync(crew, seed.ProjectRef, None)).Value;
        var detail = (await fixture.Api.GetProjectAsync(crew, seed.ProjectRef, None)).Value;
        var list = (await fixture.Api.ListProjectsAsync(crew, new ListProjectsQuery(Vessels.Nasha), None)).Value;
        var dashboard = (await fixture.Api.GetDashboardAsync(crew, Vessels.Nasha, None)).Value;
        var settings = (await fixture.Api.GetSettingsAsync(crew, Vessels.Nasha, None)).Value;

        Assert.All(notes.Notes, note => Assert.Null(note.Cost));
        Assert.All(detail.LatestNotes, note => Assert.Null(note.Cost));
        Assert.Null(detail.Project.Money);
        Assert.Null(dashboard.Money);
        Assert.All(list.Sections.SelectMany(section => section.Items), item => Assert.Null(item.Project.Money));
        Assert.All(dashboard.Panels.SelectMany(panel => panel.Projects), project => Assert.Null(project.Money));
        foreach (var response in new object[] { notes, detail, list, dashboard, settings })
        {
            var json = JsonSerializer.Serialize(response, response.GetType(), _web);
            Assert.DoesNotContain("777.77", json, StringComparison.Ordinal);
            Assert.DoesNotContain("\"spent\"", json, StringComparison.Ordinal);
            Assert.DoesNotContain("\"budget\"", json, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ACostIsAMoneyEditSoCrewAreRefused()
    {
        var crew = new HashSet<Role> { Role.Crew };

        Assert.Equal(["money"], LogbookRules.CheckMoneyEdit(carriesMoney: true, crew).Error?.FieldErrors?.Keys);
        Assert.True(LogbookRules.CheckMoneyEdit(carriesMoney: true, new HashSet<Role> { Role.Editor }).IsSuccess);
        Assert.True(LogbookRules.CheckMoneyEdit(carriesMoney: true, new HashSet<Role> { Role.Owner }).IsSuccess);
    }

    // ---- documents ----

    [Fact]
    public void ANoteStoredBeforeCostsExistedReadsAsNoCostAndACostRoundTrips()
    {
        var older = CosmosDocumentMapping.ToDocument(NoteWith(null));
        older.Remove("cost");
        var priced = CosmosDocumentMapping.ToDocument(NoteWith(12.34m));

        Assert.Null(CosmosDocumentMapping.ToNote(older).Cost);
        Assert.Equal(12.34m, CosmosDocumentMapping.ToNote(priced).Cost);
    }

    [Fact]
    public void AProjectStoredWithALegacyActualCostReadsAndIsWrittenWithoutIt()
    {
        var project = new Project(
            "p1", Vessels.Nasha, "Rig", null, "Rigging", ProjectPriority.Normal, ProjectStatus.Planned, null, null, null, null,
            new ProjectMoney(500m), F.Stamp(F.OwnerId, F.Now));
        var document = CosmosDocumentMapping.ToDocument(project);
        document["money"]!["actualCost"] = 321.5m;

        var read = CosmosDocumentMapping.ToProject(document);

        Assert.Equal(project, read);
        Assert.False(((JsonObject)CosmosDocumentMapping.ToDocument(read)["money"]!).ContainsKey("actualCost"));
    }
}
