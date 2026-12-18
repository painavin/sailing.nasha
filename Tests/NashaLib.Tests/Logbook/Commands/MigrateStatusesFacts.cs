/*
 * Module Name
 *
 *      MigrateStatusesFacts.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 6
 *
 * Abstract
 *
 *      "logbook migrate-statuses" on every document store: it rewrites stored
 *      InProgress and Testing as Active on the raw documents, and the typed
 *      reads no longer accept those names.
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
using NashaLib.Common;
using NashaLib.Logbook;
using Xunit;

namespace NashaLib.Tests;

public abstract class MigrateStatusesContract
{
    private static readonly CancellationToken _none = CancellationToken.None;

    private static readonly DateTimeOffset _then = new(
        2026,
        11,
        1,
        9,
        0,
        0,
        TimeSpan.Zero
    );

    private static readonly DateTimeOffset _run = new(
        2026,
        12,
        9,
        15,
        0,
        0,
        TimeSpan.Zero
    );

    private readonly InMemoryAuditLog _audit = new();

    private readonly FakeConsole _console = new(isInputInteractive: false);

    private ILogbookDocuments? _documents;

    private CosmosLogbookStore? _store;

    internal abstract ILogbookDocuments CreateDocuments();

    private ILogbookDocuments Documents => _documents ??= CreateDocuments();

    private CosmosLogbookStore Store =>
        _store ??= new CosmosLogbookStore(Documents, TimeProvider.System);

    private MigrateStatusesCommand Command() =>
        new(_audit, _console, new FixedTimeProvider(_run), Documents);

    // The typed write, then the status put back as an old deployment stored it.
    private async Task<string> SeedAsync(
        ProjectStatus status,
        string? storedAs = null,
        ProjectPriority priority = ProjectPriority.Normal,
        int day = 0
    )
    {
        string id = LogbookIds.NewId();
        AuditStamp stamp = new(
            "actor",
            _then.AddDays(day),
            "actor",
            _then.AddDays(day)
        );
        Project project = new(
            id,
            Vessels.Nasha,
            $"Project {id}",
            null,
            "Rigging",
            priority,
            status,
            status == ProjectStatus.Blocked ? "Parts" : null,
            null,
            null,
            null,
            null,
            stamp
        );
        Assert.True((await Store.CreateProjectAsync(project, _none)).IsSuccess);
        if (storedAs is not null)
        {
            StoredDocument raw = (
                await Documents.ReadAsync(
                    Vessels.Nasha,
                    CosmosDocumentMapping.ProjectDocumentId(id),
                    _none
                )
            )!;
            raw.Body["status"] = storedAs;
            Assert.Equal(
                DocumentStatus.Ok,
                (
                    await Documents.ReplaceAsync(
                        Vessels.Nasha,
                        raw.Body,
                        raw.ETag,
                        _none
                    )
                ).Status
            );
        }

        return id;
    }

    private async Task<string?> StoredStatusAsync(string id) =>
        (string?)
            (
                await Documents.ReadAsync(
                    Vessels.Nasha,
                    CosmosDocumentMapping.ProjectDocumentId(id),
                    _none
                )
            )!.Body["status"];

    private async Task<string> StoredStampAsync(string id)
    {
        JsonObject body = (
            await Documents.ReadAsync(
                Vessels.Nasha,
                CosmosDocumentMapping.ProjectDocumentId(id),
                _none
            )
        )!.Body;
        return body["stamp"]?.ToJsonString()
            ?? throw new InvalidOperationException("The project has no stamp.");
    }

    private async Task<Dictionary<string, string>> SeedMixAsync()
    {
        Dictionary<string, string> ids = new()
        {
            ["inprogress"] = await SeedAsync(
                ProjectStatus.Active,
                "InProgress",
                day: 3
            ),
            ["testing"] = await SeedAsync(
                ProjectStatus.Active,
                "Testing",
                ProjectPriority.High,
                day: 2
            ),
            ["active"] = await SeedAsync(ProjectStatus.Active, day: 1),
            ["planned"] = await SeedAsync(ProjectStatus.Planned),
            ["blocked"] = await SeedAsync(ProjectStatus.Blocked),
            ["cancelled"] = await SeedAsync(ProjectStatus.Cancelled),
            ["complete"] = await SeedAsync(ProjectStatus.Complete),
        };
        return ids;
    }

    [Fact]
    public async Task ARetiredStoredNameIsNotSilentlyAcceptedByTheTypedReads()
    {
        Dictionary<string, string> ids = await SeedMixAsync();

        await Assert.ThrowsAnyAsync<Exception>(() =>
            Store.GetProjectAsync(Vessels.Nasha, ids["inprogress"], _none)
        );
        await Assert.ThrowsAnyAsync<Exception>(() =>
            Store.CountProjectsAsync(
                Vessels.Nasha,
                new ProjectFilter([ProjectStatus.Active]),
                _none
            )
        );
    }

    [Fact]
    public async Task AnUnknownStoredNameIsLeftAloneByTheMigration()
    {
        string id = await SeedAsync(ProjectStatus.Active, "Bogus");

        Result result = await Command()
            .RunAsync(new MigrateStatusesOptions { Apply = true }, _none);

        Assert.True(result.IsSuccess);
        Assert.Equal("Bogus", await StoredStatusAsync(id));
        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task ADryRunReportsCountsAndWritesNothing()
    {
        Dictionary<string, string> ids = await SeedMixAsync();

        Result result = await Command()
            .RunAsync(new MigrateStatusesOptions(), _none);

        Assert.True(result.IsSuccess);
        string output = _console.OutWriter.ToString();
        Assert.Contains("InProgress: 1", output, StringComparison.Ordinal);
        Assert.Contains("Testing: 1", output, StringComparison.Ordinal);
        Assert.Contains("Already Active: 1", output, StringComparison.Ordinal);
        Assert.Contains(
            "Dry run: nothing was written",
            output,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain("Project ", output, StringComparison.Ordinal);
        Assert.Equal("InProgress", await StoredStatusAsync(ids["inprogress"]));
        Assert.Equal("Testing", await StoredStatusAsync(ids["testing"]));
        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task ApplyRewritesOnlyTheLegacyProjectsLeavingTheStampAndEverythingElseAlone()
    {
        Dictionary<string, string> ids = await SeedMixAsync();
        string stampBefore = await StoredStampAsync(ids["inprogress"]);
        string? untouched = await StoredStatusAsync(ids["planned"]);

        Result result = await Command()
            .RunAsync(new MigrateStatusesOptions { Apply = true }, _none);

        Assert.True(result.IsSuccess);
        Assert.Equal("Active", await StoredStatusAsync(ids["inprogress"]));
        Assert.Equal("Active", await StoredStatusAsync(ids["testing"]));
        Assert.Equal(untouched, await StoredStatusAsync(ids["planned"]));
        Assert.Equal(stampBefore, await StoredStampAsync(ids["inprogress"]));
        Assert.Equal(
            ProjectStatus.Active,
            (
                await Store.GetProjectAsync(
                    Vessels.Nasha,
                    ids["inprogress"],
                    _none
                )
            )
                .Value
                .Value
                .Status
        );
        Assert.Empty(
            (
                await Store.ListNotesAsync(
                    Vessels.Nasha,
                    ids["inprogress"],
                    _none
                )
            ).Value
        );
        Assert.Empty(
            (
                await Store.ListTasksAsync(
                    Vessels.Nasha,
                    ids["inprogress"],
                    _none
                )
            ).Value
        );
        Assert.Equal(2, _audit.Entries.Count);
        Assert.All(_audit.Entries, entry =>
        {
            Assert.Equal(
                (ImportActor.Id, AuditActions.ProjectUpdate),
                (entry.Actor, entry.Action)
            );
            Assert.Contains("status", entry.ChangedFields);
        });
        Assert.Equal(
            new[] { ids["inprogress"], ids["testing"] }.Order(
                StringComparer.Ordinal
            ),
            _audit
                .Entries.Select(entry => entry.TargetId)
                .Order(StringComparer.Ordinal)
        );
    }

    [Fact]
    public async Task ARerunFindsNothingToChange()
    {
        await SeedMixAsync();
        await Command()
            .RunAsync(new MigrateStatusesOptions { Apply = true }, _none);
        int audited = _audit.Entries.Count;

        Result again = await Command()
            .RunAsync(new MigrateStatusesOptions { Apply = true }, _none);
        Result dry = await Command()
            .RunAsync(new MigrateStatusesOptions(), _none);

        Assert.True(again.IsSuccess && dry.IsSuccess);
        Assert.Equal(audited, _audit.Entries.Count);
        string output = _console.OutWriter.ToString();
        Assert.Contains(
            "Applied: 0 projects",
            output,
            StringComparison.Ordinal
        );
        Assert.Contains("  InProgress: 0", output, StringComparison.Ordinal);
        Assert.Contains("Already Active: 3", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnUnknownVesselIsNotFoundAndWithoutStoredDocumentsItRefuses()
    {
        Result unknown = await Command()
            .RunAsync(new MigrateStatusesOptions { VesselId = "nope" }, _none);
        Result without = await new MigrateStatusesCommand(
            _audit,
            _console,
            TimeProvider.System
        ).RunAsync(new MigrateStatusesOptions(), _none);

        Assert.Equal(ErrorKind.NotFound, unknown.Error?.Kind);
        Assert.Equal(ErrorKind.Validation, without.Error?.Kind);
    }
}

public sealed class MigrateStatusesFakeFacts : MigrateStatusesContract
{
    internal override ILogbookDocuments CreateDocuments() =>
        new FakeLogbookDocuments();
}

public sealed class MigrateStatusesSqliteFacts
    : MigrateStatusesContract,
        IDisposable
{
    private readonly TempSqliteFile _file = new();

    internal override ILogbookDocuments CreateDocuments() =>
        new SqliteLogbookDocuments(_file.NewDatabase(), TimeProvider.System);

    public void Dispose() => _file.Dispose();
}
