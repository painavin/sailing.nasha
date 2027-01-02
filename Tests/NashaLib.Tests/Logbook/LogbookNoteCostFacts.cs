/*
 * Module Name
 *
 *      LogbookNoteCostFacts.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 5
 *      docs/architecture/common/security.md section 1
 *
 * Abstract
 *
 *      A note's cost and the project's computed spent total: validation,
 *      Money-area redaction in every response, the sum over all notes on every
 *      read path, edits, the audit trail, and old documents that carry no cost
 *      or a legacy actualCost.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Logbook;
using Xunit;
using F = NashaLib.Tests.LogbookApiFixture;

namespace NashaLib.Tests;

public class LogbookNoteCostFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static readonly JsonSerializerOptions _web = new(
        JsonSerializerDefaults.Web
    );

    private static ProjectNote NoteWith(decimal? cost) =>
        new(
            "n1",
            Vessels.Nasha,
            "p1",
            "Fitted the tee.",
            F.Now,
            [],
            Role.Editor,
            F.Stamp(F.EditorId, F.Now)
        )
        {
            Cost = cost,
        };

    private static async Task<ProjectNoteResponse> AddAsync(
        F fixture,
        LogbookSeed seed,
        decimal? cost,
        NashaPrincipal? caller = null
    ) =>
        (
            await fixture.Api.CreateNoteAsync(
                caller ?? F.Editor,
                new CreateNoteCommand(
                    seed.ProjectRef,
                    F.NoteRequest() with
                    {
                        Cost = cost,
                    }
                ),
                None
            )
        ).Value;

    private static async Task<ProjectMoneyResponse?> SpentOfAsync(
        F fixture,
        LogbookSeed seed,
        NashaPrincipal? caller = null
    ) =>
        (
            await fixture.Api.GetProjectAsync(
                caller ?? F.Owner,
                seed.ProjectRef,
                None
            )
        )
            .Value
            .Project
            .Money;

    // ---- rules ----

    [Theory]
    [InlineData("0", true)]
    [InlineData("0.01", true)]
    [InlineData("1000000", true)]
    [InlineData("-0.01", false)]
    [InlineData("1000000.01", false)]
    [InlineData("1.005", false)]
    [InlineData("50000000000000000000000000000", false)]
    [InlineData(null, true)]
    public void ACostIsWithinTheLimitWithTwoDecimalsAtMost(
        string? cost,
        bool valid
    )
    {
        Result result = LogbookRules.ValidateNote(
            NoteWith(
                cost is null
                    ? null
                    : decimal.Parse(cost, CultureInfo.InvariantCulture)
            )
        );

        Assert.Equal(valid, result.IsSuccess);
        if (!valid)
        {
            Assert.Equal(["cost"], result.Error?.FieldErrors?.Keys);
            Assert.Equal(
                "The cost must be from 0 to 1000000, with two decimals at most.",
                result.Error?.FieldErrors?["cost"][0]
            );
        }
    }

    // ---- the spent-on day ----

    [Theory]
    [InlineData("2026-03-10T12:00:00Z", 5, true)]
    [InlineData("2026-12-09T12:00:00Z", 5, true)]
    [InlineData("2026-12-09T12:00:01Z", 5, false)]
    [InlineData("1900-01-01T00:00:00Z", 5, true)]
    [InlineData("1899-12-31T23:59:59Z", 5, false)]
    [InlineData("2026-03-10T12:00:00Z", null, false)]
    public void ASpentOnNeedsACostAndIsFrom1900ToADayPastNow(
        string spentOn,
        int? cost,
        bool valid
    )
    {
        ProjectNote note = NoteWith(cost) with
        {
            SpentOn = DateTimeOffset.Parse(
                spentOn,
                CultureInfo.InvariantCulture
            ),
        };

        Result result = LogbookRules.ValidateNote(note, false, F.Now);

        Assert.Equal(valid, result.IsSuccess);
        if (!valid)
        {
            Assert.Equal(["spentOn"], result.Error?.FieldErrors?.Keys);
        }
    }

    [Fact]
    public void ASpentOnWithAnOffsetIsRefusedAndNoSpentOnIsFine()
    {
        ProjectNote offset = NoteWith(5) with
        {
            SpentOn = new DateTimeOffset(
                2026,
                3,
                10,
                12,
                0,
                0,
                TimeSpan.FromHours(2)
            ),
        };

        Assert.Equal(
            ["spentOn"],
            LogbookRules
                .ValidateNote(offset, false, F.Now)
                .Error?.FieldErrors?.Keys
        );
        Assert.True(
            LogbookRules.ValidateNote(NoteWith(5), false, F.Now).IsSuccess
        );
    }

    [Fact]
    public void ASpentOnIsAMoneyEditSoCrewAreRefused()
    {
        HashSet<Role> crew = new() { Role.Crew };

        Assert.Equal(
            ["money"],
            LogbookRules
                .CheckMoneyEdit(carriesMoney: true, crew)
                .Error?.FieldErrors?.Keys
        );
    }

    [Fact]
    public async Task ASpentOnIsStoredReturnedToMoneyReadersAndAuditedWhenChanged()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        DateTimeOffset march = new(2026, 3, 10, 12, 0, 0, TimeSpan.Zero);

        ProjectNoteResponse created = (
            await fixture.Api.CreateNoteAsync(
                F.Editor,
                new CreateNoteCommand(
                    seed.ProjectRef,
                    F.NoteRequest() with
                    {
                        Cost = 60m,
                        SpentOn = march,
                    }
                ),
                None
            )
        ).Value;

        Assert.Equal(march, created.SpentOn);
        Assert.Equal(
            ["text", "cost", "spentOn"],
            fixture.Audit.Entries[^1].ChangedFields
        );
        NoteRef noteRef = new(Vessels.Nasha, seed.Project.Value.Id, created.Id);
        ProjectNoteResponse moved = (
            await fixture.Api.UpdateNoteAsync(
                F.Editor,
                new UpdateNoteCommand(
                    noteRef,
                    new ProjectNoteUpdateRequest(created.Text)
                    {
                        Cost = 60m,
                        SpentOn = march.AddDays(1),
                    },
                    created.Etag
                ),
                None
            )
        ).Value;
        Assert.Equal(march.AddDays(1), moved.SpentOn);
        Assert.Equal(["spentOn"], fixture.Audit.Entries[^1].ChangedFields);

        ProjectNoteListResponse crewList = (
            await fixture.Api.ListNotesAsync(F.Crew, seed.ProjectRef, None)
        ).Value;
        Assert.All(crewList.Notes, note => Assert.Null(note.SpentOn));
        string json = JsonSerializer.Serialize(crewList, _web);
        Assert.DoesNotContain("2026-03-1", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASpentOnWithoutACostOrOutOfRangeIsA400OnSpentOn()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        DateTimeOffset march = new(2026, 3, 10, 12, 0, 0, TimeSpan.Zero);

        foreach (
            ProjectNoteRequest request in new[]
            {
                F.NoteRequest() with
                {
                    SpentOn = march,
                },
                F.NoteRequest() with
                {
                    Cost = 5m,
                    SpentOn = F.Now.AddDays(2),
                },
                F.NoteRequest() with
                {
                    Cost = 5m,
                    SpentOn = new DateTimeOffset(
                        1899,
                        12,
                        31,
                        0,
                        0,
                        0,
                        TimeSpan.Zero
                    ),
                },
            }
        )
        {
            Result<ProjectNoteResponse> created =
                await fixture.Api.CreateNoteAsync(
                    F.Owner,
                    new CreateNoteCommand(seed.ProjectRef, request),
                    None
                );

            Assert.Equal(["spentOn"], created.Error?.FieldErrors?.Keys);
        }
    }

    [Fact]
    public async Task ClearingTheCostClearsTheSpentOnAndANullSpentOnCountsOnRecordedAt()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        DateTimeOffset march = new(2026, 3, 10, 12, 0, 0, TimeSpan.Zero);
        ProjectNoteResponse created = (
            await fixture.Api.CreateNoteAsync(
                F.Owner,
                new CreateNoteCommand(
                    seed.ProjectRef,
                    F.NoteRequest() with
                    {
                        Cost = 60m,
                        SpentOn = march,
                    }
                ),
                None
            )
        ).Value;
        NoteRef noteRef = new(Vessels.Nasha, seed.Project.Value.Id, created.Id);

        ProjectNoteResponse nullDay = (
            await fixture.Api.UpdateNoteAsync(
                F.Owner,
                new UpdateNoteCommand(
                    noteRef,
                    new ProjectNoteUpdateRequest(created.Text) { Cost = 60m },
                    created.Etag
                ),
                None
            )
        ).Value;
        Assert.Null(nullDay.SpentOn);
        Assert.Equal(60m, nullDay.Cost);

        Result<ProjectNoteResponse> staleDay =
            await fixture.Api.UpdateNoteAsync(
                F.Owner,
                new UpdateNoteCommand(
                    noteRef,
                    new ProjectNoteUpdateRequest(created.Text)
                    {
                        SpentOn = march,
                    },
                    nullDay.Etag
                ),
                None
            );
        Assert.Equal(["spentOn"], staleDay.Error?.FieldErrors?.Keys);

        ProjectNoteResponse noCost = (
            await fixture.Api.UpdateNoteAsync(
                F.Owner,
                new UpdateNoteCommand(
                    noteRef,
                    new ProjectNoteUpdateRequest(created.Text),
                    nullDay.Etag
                ),
                None
            )
        ).Value;
        Assert.Null(noCost.Cost);
        Assert.Null(noCost.SpentOn);
    }

    // ---- the API ----

    [Fact]
    public async Task ANoteWithACostChangesTheProjectsSpentTotal()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        Assert.Null((await SpentOfAsync(fixture, seed))?.Spent);

        ProjectNoteResponse note = await AddAsync(fixture, seed, 120.5m);
        await AddAsync(fixture, seed, 30m);
        await AddAsync(fixture, seed, null);

        Assert.Equal(120.5m, note.Cost);
        Assert.Equal(150.5m, (await SpentOfAsync(fixture, seed))?.Spent);
        Assert.Equal(
            F.SeededBudget,
            (await SpentOfAsync(fixture, seed))?.Budget
        );
        Assert.Contains("cost", fixture.Audit.Entries[^3].ChangedFields);
    }

    [Fact]
    public async Task TheTotalSumsEveryNoteNotJustTheOnesShownOnTheDetail()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        int count = LogbookLimits.NotesOnProjectDetail + 3;
        for (int noteIdx = 0; noteIdx < count; noteIdx++)
        {
            await AddAsync(fixture, seed, 10m);
        }

        ProjectDetailResponse detail = (
            await fixture.Api.GetProjectAsync(F.Owner, seed.ProjectRef, None)
        ).Value;
        ProjectListItemResponse listed = (
            await fixture.Api.ListProjectsAsync(
                F.Owner,
                new ListProjectsQuery(Vessels.Nasha),
                None
            )
        )
            .Value.Sections.SelectMany(section => section.Items)
            .Single(item => item.Project.Id == seed.Project.Value.Id);
        DashboardResponse dashboard = (
            await fixture.Api.GetDashboardAsync(F.Owner, Vessels.Nasha, None)
        ).Value;

        Assert.Equal(
            LogbookLimits.NotesOnProjectDetail,
            detail.LatestNotes.Count
        );
        Assert.Equal(count * 10m, detail.Project.Money?.Spent);
        Assert.Equal(count * 10m, listed.Project.Money?.Spent);
        Assert.Equal(
            count * 10m,
            dashboard
                .Panels.SelectMany(panel => panel.Projects)
                .First(project => project.Id == seed.Project.Value.Id)
                .Money?.Spent
        );
    }

    [Fact]
    public async Task AProjectWithNoBudgetStillShowsWhatWasSpent()
    {
        F fixture = new();
        ProjectResponse created = (
            await fixture.Api.CreateProjectAsync(
                F.Owner,
                new CreateProjectCommand(
                    Vessels.Nasha,
                    F.ProjectRequest() with
                    {
                        Money = null,
                    }
                ),
                None
            )
        ).Value;
        ProjectRef projectRef = new(Vessels.Nasha, created.Id);
        await fixture.Api.CreateNoteAsync(
            F.Owner,
            new CreateNoteCommand(
                projectRef,
                F.NoteRequest() with
                {
                    Cost = 42m,
                }
            ),
            None
        );

        ProjectMoneyResponse? money = (
            await fixture.Api.GetProjectAsync(F.Owner, projectRef, None)
        )
            .Value
            .Project
            .Money;

        Assert.Equal((null, 42m), (money?.Budget, money?.Spent));
        Assert.Null(created.Money);
    }

    [Fact]
    public async Task ANegativeCostIsA400OnCostAndNothingIsStored()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();

        Result<ProjectNoteResponse> created = await fixture.Api.CreateNoteAsync(
            F.Owner,
            new CreateNoteCommand(
                seed.ProjectRef,
                F.NoteRequest() with
                {
                    Cost = -1m,
                }
            ),
            None
        );
        Result<ProjectNoteResponse> updated = await fixture.Api.UpdateNoteAsync(
            F.Owner,
            new UpdateNoteCommand(
                seed.NoteRef,
                new ProjectNoteUpdateRequest("x") { Cost = -5m },
                seed.Note.ETag
            ),
            None
        );

        Assert.Equal(["cost"], created.Error?.FieldErrors?.Keys);
        Assert.Equal(["cost"], updated.Error?.FieldErrors?.Keys);
        Assert.Null((await SpentOfAsync(fixture, seed))?.Spent);
    }

    [Fact]
    public async Task EditingChangesTheTextAndTheCostAndNothingElse()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        ProjectNoteResponse note = await AddAsync(fixture, seed, 100m, F.Owner);
        NoteRef noteRef = new(Vessels.Nasha, seed.Project.Value.Id, note.Id);

        ProjectNoteResponse edited = (
            await fixture.Api.UpdateNoteAsync(
                F.Editor,
                new UpdateNoteCommand(
                    noteRef,
                    new ProjectNoteUpdateRequest("Tee fitted.") { Cost = 75m },
                    note.Etag
                ),
                None
            )
        ).Value;

        Assert.Equal((75m, "Tee fitted."), (edited.Cost, edited.Text));
        Assert.Equal(
            (note.RecordedAt, note.AuthorName),
            (edited.RecordedAt, edited.AuthorName)
        );
        Assert.Equal(75m, (await SpentOfAsync(fixture, seed))?.Spent);
        Assert.Equal(["text", "cost"], fixture.Audit.Entries[^1].ChangedFields);

        ProjectNoteResponse costOnly = (
            await fixture.Api.UpdateNoteAsync(
                F.Editor,
                new UpdateNoteCommand(
                    noteRef,
                    new ProjectNoteUpdateRequest("Tee fitted.") { Cost = 80m },
                    edited.Etag
                ),
                None
            )
        ).Value;
        Assert.Equal(["cost"], fixture.Audit.Entries[^1].ChangedFields);

        ProjectNoteResponse cleared = (
            await fixture.Api.UpdateNoteAsync(
                F.Editor,
                new UpdateNoteCommand(
                    noteRef,
                    new ProjectNoteUpdateRequest("Tee fitted."),
                    costOnly.Etag
                ),
                None
            )
        ).Value;
        Assert.Null(cleared.Cost);
        Assert.Null((await SpentOfAsync(fixture, seed))?.Spent);
    }

    [Fact]
    public async Task DeletingANoteTakesItsCostOffTheTotal()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        await AddAsync(fixture, seed, 10m);
        ProjectNoteResponse gone = await AddAsync(fixture, seed, 5m);

        Result deleted = await fixture.Api.DeleteNoteAsync(
            F.Owner,
            new DeleteNoteCommand(
                new NoteRef(Vessels.Nasha, seed.Project.Value.Id, gone.Id),
                gone.Etag
            ),
            None
        );

        Assert.True(deleted.IsSuccess);
        Assert.Equal(10m, (await SpentOfAsync(fixture, seed))?.Spent);
    }

    // Clients can't set the total: an actualCost or spent in a request body is
    // ignored, and the stored project never carries one.
    [Fact]
    public async Task ATotalSentInAProjectRequestIsIgnored()
    {
        F fixture = new();
        ProjectRequest request = JsonSerializer.Deserialize<ProjectRequest>(
            """
            {"title":"Rig","category":"Rigging","priority":"Normal","status":"Planned",
             "money":{"budget":100,"actualCost":9999,"spent":9999}}
            """,
            _web
        )!;

        ProjectResponse created = (
            await fixture.Api.CreateProjectAsync(
                F.Owner,
                new CreateProjectCommand(Vessels.Nasha, request),
                None
            )
        ).Value;

        Assert.Equal(100m, created.Money?.Budget);
        Assert.Null(created.Money?.Spent);
        Project stored = (
            await fixture.Store.GetProjectAsync(Vessels.Nasha, created.Id, None)
        )
            .Value
            .Value;
        Assert.DoesNotContain(
            "9999",
            CosmosDocumentMapping.ToDocument(stored).ToJsonString(),
            StringComparison.Ordinal
        );
    }

    // Crew read notes but are sent no cost, no budget and no total in any
    // response.
    [Fact]
    public async Task NoResponseToCrewCarriesACostABudgetOrATotal()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        await AddAsync(fixture, seed, 777.77m);
        NashaPrincipal crew = F.Crew;

        ProjectNoteListResponse notes = (
            await fixture.Api.ListNotesAsync(crew, seed.ProjectRef, None)
        ).Value;
        ProjectDetailResponse detail = (
            await fixture.Api.GetProjectAsync(crew, seed.ProjectRef, None)
        ).Value;
        ProjectListResponse list = (
            await fixture.Api.ListProjectsAsync(
                crew,
                new ListProjectsQuery(Vessels.Nasha),
                None
            )
        ).Value;
        DashboardResponse dashboard = (
            await fixture.Api.GetDashboardAsync(crew, Vessels.Nasha, None)
        ).Value;
        LogbookSettingsResponse settings = (
            await fixture.Api.GetSettingsAsync(crew, Vessels.Nasha, None)
        ).Value;

        Assert.All(notes.Notes, note => Assert.Null(note.Cost));
        Assert.All(detail.LatestNotes, note => Assert.Null(note.Cost));
        Assert.Null(detail.Project.Money);
        Assert.All(list.Sections.SelectMany(section => section.Items), item =>
            Assert.Null(item.Project.Money)
        );
        Assert.All(
            dashboard.Panels.SelectMany(panel => panel.Projects),
            project => Assert.Null(project.Money)
        );
        foreach (
            object response in new object[]
            {
                notes,
                detail,
                list,
                dashboard,
                settings,
            }
        )
        {
            string json = JsonSerializer.Serialize(
                response,
                response.GetType(),
                _web
            );
            Assert.DoesNotContain("777.77", json, StringComparison.Ordinal);
            Assert.DoesNotContain("\"spent\"", json, StringComparison.Ordinal);
            Assert.DoesNotContain("\"budget\"", json, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ACostIsAMoneyEditSoCrewAreRefused()
    {
        HashSet<Role> crew = new() { Role.Crew };

        Assert.Equal(
            ["money"],
            LogbookRules
                .CheckMoneyEdit(carriesMoney: true, crew)
                .Error?.FieldErrors?.Keys
        );
        Assert.True(
            LogbookRules
                .CheckMoneyEdit(
                    carriesMoney: true,
                    new HashSet<Role> { Role.Editor }
                )
                .IsSuccess
        );
        Assert.True(
            LogbookRules
                .CheckMoneyEdit(
                    carriesMoney: true,
                    new HashSet<Role> { Role.Owner }
                )
                .IsSuccess
        );
    }

    // ---- documents ----

    [Fact]
    public void ANoteStoredBeforeCostsExistedReadsAsNoCostAndACostRoundTrips()
    {
        JsonObject older = CosmosDocumentMapping.ToDocument(NoteWith(null));
        older.Remove("cost");
        JsonObject priced = CosmosDocumentMapping.ToDocument(NoteWith(12.34m));

        Assert.Null(CosmosDocumentMapping.ToNote(older).Cost);
        Assert.Equal(12.34m, CosmosDocumentMapping.ToNote(priced).Cost);
    }

    [Fact]
    public void AProjectStoredWithALegacyActualCostReadsAndIsWrittenWithoutIt()
    {
        Project project = new(
            "p1",
            Vessels.Nasha,
            "Rig",
            null,
            "Rigging",
            ProjectPriority.Normal,
            ProjectStatus.Planned,
            null,
            null,
            null,
            null,
            new ProjectMoney(500m),
            F.Stamp(F.OwnerId, F.Now)
        );
        JsonObject document = CosmosDocumentMapping.ToDocument(project);
        document["money"]!["actualCost"] = 321.5m;

        Project read = CosmosDocumentMapping.ToProject(document);

        Assert.Equal(project, read);
        Assert.False(
            (
                (JsonObject)CosmosDocumentMapping.ToDocument(read)["money"]!
            ).ContainsKey("actualCost")
        );
    }

    [Fact]
    public void AProjectStoredWithALegacyCurrencyReadsAndIsWrittenWithoutIt()
    {
        Project project = new(
            "p1",
            Vessels.Nasha,
            "Rig",
            null,
            "Rigging",
            ProjectPriority.Normal,
            ProjectStatus.Planned,
            null,
            null,
            null,
            null,
            new ProjectMoney(500m),
            F.Stamp(F.OwnerId, F.Now)
        );
        JsonObject document = CosmosDocumentMapping.ToDocument(project);
        document["money"]!["currency"] = "EUR";

        Project read = CosmosDocumentMapping.ToProject(document);

        Assert.Equal(project, read);
        Assert.False(
            (
                (JsonObject)CosmosDocumentMapping.ToDocument(read)["money"]!
            ).ContainsKey("currency")
        );
    }
}
