/*
 * Module Name
 *
 *      LegacyStatusFacts.cs
 *
 * Abstract
 *
 *      Decision #54's compatibility window on every document store: projects stored as InProgress or Testing read, list and count
 *      as Active, and "logbook migrate-statuses" rewrites them (dry run, apply, rerun, audit, stamp, guard, SQLite end to end).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

using NashaLib.Commands;
using NashaLib.Domain;
using NashaLib.Domain.Logbook;
using NashaLib.Storage;
using NashaLib.Storage.Cosmos;
using NashaLib.Storage.InMemory;
using NashaLib.Storage.Sqlite;

using Xunit;

namespace NashaLib.Tests;

public abstract class LegacyStatusContract
{
    private static readonly CancellationToken _none = CancellationToken.None;

    private static readonly DateTimeOffset _then = new(2026, 11, 1, 9, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset _run = new(2026, 12, 9, 15, 0, 0, TimeSpan.Zero);

    private readonly InMemoryAuditLog _audit = new();

    private readonly FakeConsole _console = new(isInputInteractive: false);

    private ILogbookDocuments? _documents;

    private CosmosLogbookStore? _store;

    internal abstract ILogbookDocuments CreateDocuments();

    private ILogbookDocuments Documents => _documents ??= CreateDocuments();

    private CosmosLogbookStore Store => _store ??= new CosmosLogbookStore(Documents, TimeProvider.System);

    private MigrateStatusesCommand Command() => new(Store, _audit, _console, new FixedTimeProvider(_run), Documents);

    // The typed write, then the status put back as an old deployment stored it.
    private async Task<string> SeedAsync(ProjectStatus status, string? storedAs = null, ProjectPriority priority = ProjectPriority.Normal, int day = 0)
    {
        var id = LogbookIds.NewId();
        var stamp = new AuditStamp("actor", _then.AddDays(day), "actor", _then.AddDays(day));
        var project = new Project(
            id, Vessels.Nasha, $"Project {id}", null, "Rigging", priority, status, status == ProjectStatus.Blocked ? "Parts" : null, null, null, null, null, stamp);
        Assert.True((await Store.CreateProjectAsync(project, _none)).IsSuccess);
        if (storedAs is not null)
        {
            var raw = (await Documents.ReadAsync(Vessels.Nasha, CosmosDocumentMapping.ProjectDocumentId(id), _none))!;
            raw.Body["status"] = storedAs;
            Assert.Equal(DocumentStatus.Ok, (await Documents.ReplaceAsync(Vessels.Nasha, raw.Body, raw.ETag, _none)).Status);
        }

        return id;
    }

    private async Task<string?> StoredStatusAsync(string id) =>
        (string?)(await Documents.ReadAsync(Vessels.Nasha, CosmosDocumentMapping.ProjectDocumentId(id), _none))!.Body["status"];

    private async Task<Dictionary<string, string>> SeedMixAsync()
    {
        var ids = new Dictionary<string, string>
        {
            ["inprogress"] = await SeedAsync(ProjectStatus.Active, "InProgress", day: 3),
            ["testing"] = await SeedAsync(ProjectStatus.Active, "Testing", ProjectPriority.High, day: 2),
            ["active"] = await SeedAsync(ProjectStatus.Active, day: 1),
            ["planned"] = await SeedAsync(ProjectStatus.Planned),
            ["blocked"] = await SeedAsync(ProjectStatus.Blocked),
            ["cancelled"] = await SeedAsync(ProjectStatus.Cancelled),
            ["complete"] = await SeedAsync(ProjectStatus.Complete),
        };
        return ids;
    }

    [Fact]
    public async Task ALegacyStoredStatusReadsAsActive()
    {
        var ids = await SeedMixAsync();

        Assert.Equal(ProjectStatus.Active, (await Store.GetProjectAsync(Vessels.Nasha, ids["inprogress"], _none)).Value.Value.Status);
        Assert.Equal(ProjectStatus.Active, (await Store.GetProjectAsync(Vessels.Nasha, ids["testing"], _none)).Value.Value.Status);
        Assert.Equal("InProgress", await StoredStatusAsync(ids["inprogress"]));
    }

    [Fact]
    public async Task LegacyProjectsAreInEveryActiveListSectionViewAndCount()
    {
        var ids = await SeedMixAsync();
        var active = new[] { ids["inprogress"], ids["testing"], ids["active"] }.Order(StringComparer.Ordinal).ToArray();

        foreach (var filter in new[]
        {
            ProjectSections.FilterOf(ProjectSection.Active),
            ProjectSections.FilterOf(DashboardPanel.Active),
            ProjectViews.FilterOf(ProjectView.Active),
            new ProjectFilter([ProjectStatus.Active]),
        })
        {
            var listed = (await Store.ListProjectsAsync(Vessels.Nasha, filter, _none)).Select(project => project.Value.Id).Order(StringComparer.Ordinal);
            Assert.Equal(active, listed);
            Assert.Equal(3, await Store.CountProjectsAsync(Vessels.Nasha, filter, _none));
            var page = await Store.QueryProjectsAsync(Vessels.Nasha, new ProjectPageRequest(filter, ProjectOrder.PriorityThenUpdatedDesc, 10), _none);
            Assert.Equal(3, page.Total);
            Assert.Equal(active, page.Items.Select(project => project.Value.Id).Order(StringComparer.Ordinal));
        }

        // The open set and its High priority tile include them too; Planned, Blocked, Cancelled and Complete are unchanged.
        Assert.Equal(5, await Store.CountProjectsAsync(Vessels.Nasha, ProjectFilter.Open, _none));
        Assert.Equal(1, await Store.CountProjectsAsync(Vessels.Nasha, ProjectViews.FilterOf(ProjectView.HighPriority), _none));
        Assert.Equal(1, await Store.CountProjectsAsync(Vessels.Nasha, ProjectViews.FilterOf(ProjectView.Planned), _none));
        Assert.Equal(1, await Store.CountProjectsAsync(Vessels.Nasha, ProjectViews.FilterOf(ProjectView.Blocked), _none));
        Assert.Equal(1, await Store.CountProjectsAsync(Vessels.Nasha, ProjectViews.FilterOf(ProjectView.Cancelled), _none));
        Assert.Equal(1, await Store.CountProjectsAsync(Vessels.Nasha, ProjectViews.FilterOf(ProjectView.Completed), _none));
        Assert.Equal(7, await Store.CountProjectsAsync(Vessels.Nasha, ProjectFilter.Any, _none));
    }

    [Fact]
    public async Task LegacyProjectsSortInTheActiveGroupOfTheOpenFirstList()
    {
        var ids = await SeedMixAsync();

        var page = await Store.QueryProjectsAsync(Vessels.Nasha, new ProjectPageRequest(ProjectFilter.Any, ProjectOrder.OpenFirst, 20), _none);

        // Blocked, then Active newest update first, then Planned, then closed work.
        Assert.Equal(
            [ids["blocked"], ids["inprogress"], ids["testing"], ids["active"], ids["planned"]],
            page.Items.Select(project => project.Value.Id).Take(5));
    }

    [Fact]
    public async Task TheNextWriteStoresActive()
    {
        var ids = await SeedMixAsync();
        var found = (await Store.GetProjectAsync(Vessels.Nasha, ids["testing"], _none)).Value;

        Assert.True((await Store.ReplaceProjectAsync(found.Value with { Title = "Edited" }, found.ETag, _none)).IsSuccess);

        Assert.Equal("Active", await StoredStatusAsync(ids["testing"]));
    }

    [Fact]
    public async Task ADryRunReportsCountsAndWritesNothing()
    {
        var ids = await SeedMixAsync();

        var result = await Command().RunAsync(new MigrateStatusesOptions(), _none);

        Assert.True(result.IsSuccess);
        var output = _console.OutWriter.ToString();
        Assert.Contains("InProgress: 1", output, StringComparison.Ordinal);
        Assert.Contains("Testing: 1", output, StringComparison.Ordinal);
        Assert.Contains("Already Active: 1", output, StringComparison.Ordinal);
        Assert.Contains("Dry run: nothing was written", output, StringComparison.Ordinal);
        Assert.DoesNotContain("Project ", output, StringComparison.Ordinal);
        Assert.Equal("InProgress", await StoredStatusAsync(ids["inprogress"]));
        Assert.Equal("Testing", await StoredStatusAsync(ids["testing"]));
        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task ApplyRewritesOnlyTheLegacyProjectsLeavingTheStampAndEverythingElseAlone()
    {
        var ids = await SeedMixAsync();
        var before = (await Store.GetProjectAsync(Vessels.Nasha, ids["inprogress"], _none)).Value.Value;
        var untouched = await StoredStatusAsync(ids["planned"]);

        var result = await Command().RunAsync(new MigrateStatusesOptions { Apply = true }, _none);

        Assert.True(result.IsSuccess);
        Assert.Equal("Active", await StoredStatusAsync(ids["inprogress"]));
        Assert.Equal("Active", await StoredStatusAsync(ids["testing"]));
        Assert.Equal(untouched, await StoredStatusAsync(ids["planned"]));
        Assert.Equal(before, (await Store.GetProjectAsync(Vessels.Nasha, ids["inprogress"], _none)).Value.Value);
        Assert.Equal(before.Stamp, (await Store.GetProjectAsync(Vessels.Nasha, ids["inprogress"], _none)).Value.Value.Stamp);
        Assert.Empty((await Store.ListNotesAsync(Vessels.Nasha, ids["inprogress"], _none)).Value);
        Assert.Empty((await Store.ListTasksAsync(Vessels.Nasha, ids["inprogress"], _none)).Value);
        Assert.Equal(2, _audit.Entries.Count);
        Assert.All(_audit.Entries, entry =>
        {
            Assert.Equal((ImportActor.Id, AuditActions.ProjectUpdate), (entry.Actor, entry.Action));
            Assert.Contains("status", entry.ChangedFields);
        });
        Assert.Equal(new[] { ids["inprogress"], ids["testing"] }.Order(StringComparer.Ordinal), _audit.Entries.Select(entry => entry.TargetId).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task ARerunFindsNothingToChange()
    {
        await SeedMixAsync();
        await Command().RunAsync(new MigrateStatusesOptions { Apply = true }, _none);
        var audited = _audit.Entries.Count;

        var again = await Command().RunAsync(new MigrateStatusesOptions { Apply = true }, _none);
        var dry = await Command().RunAsync(new MigrateStatusesOptions(), _none);

        Assert.True(again.IsSuccess && dry.IsSuccess);
        Assert.Equal(audited, _audit.Entries.Count);
        var output = _console.OutWriter.ToString();
        Assert.Contains("Applied: 0 projects", output, StringComparison.Ordinal);
        Assert.Contains("  InProgress: 0", output, StringComparison.Ordinal);
        Assert.Contains("Already Active: 3", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnUnknownVesselIsNotFoundAndWithoutStoredDocumentsItRefuses()
    {
        var unknown = await Command().RunAsync(new MigrateStatusesOptions { VesselId = "nope" }, _none);
        var without = await new MigrateStatusesCommand(Store, _audit, _console, TimeProvider.System).RunAsync(new MigrateStatusesOptions(), _none);

        Assert.Equal(ErrorKind.NotFound, unknown.Error?.Kind);
        Assert.Equal(ErrorKind.Validation, without.Error?.Kind);
    }

    [Fact]
    public void ActiveIsStoredUnderItsOwnNameAndTheLegacyOnes()
    {
        Assert.Equal(["Active", "InProgress", "Testing"], ProjectStatusStorage.StoredNames(ProjectStatus.Active));
        Assert.Equal(["Blocked"], ProjectStatusStorage.StoredNames(ProjectStatus.Blocked));
        Assert.Equal(ProjectStatus.Active, ProjectStatusStorage.Parse("Testing"));
        Assert.Throws<ArgumentException>(() => ProjectStatusStorage.Parse("Bogus"));
    }
}

public sealed class LegacyStatusFakeFacts : LegacyStatusContract
{
    internal override ILogbookDocuments CreateDocuments() => new FakeLogbookDocuments();
}

public sealed class LegacyStatusSqliteFacts : LegacyStatusContract, IDisposable
{
    private readonly TempSqliteFile _file = new();

    internal override ILogbookDocuments CreateDocuments() => new SqliteLogbookDocuments(_file.NewDatabase(), TimeProvider.System);

    public void Dispose() => _file.Dispose();
}
