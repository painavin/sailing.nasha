/*
 * Module Name
 *
 *      CarryOverCostsFacts.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 5
 *
 * Abstract
 *
 *      "logbook carry-over-costs": a dry run writes nothing, the old actualCost
 *      becomes one note's cost, a rerun adds nothing, and the legacy property
 *      is gone afterwards; run against the fake documents and a real SQLite
 *      file.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Logbook;
using Xunit;

namespace NashaLib.Tests;

public abstract class CarryOverCostsContract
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

    private CarryOverCostsCommand Command() =>
        new(Store, _audit, _console, new FixedTimeProvider(_run), Documents);

    // A project as an old deployment stored it: the typed write, then the
    // legacy property put back into the raw document.
    private async Task<string> SeedLegacyAsync(
        JsonNode? actualCost,
        string currency = "USD",
        bool legacyProperty = true
    )
    {
        string id = LogbookIds.NewId();
        AuditStamp stamp = new("actor", _then, "actor", _then);
        Project project = new(
            id,
            Vessels.Nasha,
            "Watermaker install",
            null,
            "Plumbing",
            ProjectPriority.Normal,
            ProjectStatus.Active,
            null,
            null,
            null,
            null,
            new ProjectMoney(5000m, currency),
            stamp
        );
        Assert.True((await Store.CreateProjectAsync(project, _none)).IsSuccess);
        if (legacyProperty)
        {
            StoredDocument raw = (
                await Documents.ReadAsync(
                    Vessels.Nasha,
                    CosmosDocumentMapping.ProjectDocumentId(id),
                    _none
                )
            )!;
            raw.Body["money"]!["actualCost"] = actualCost;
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

    private async Task<bool> HasLegacyAsync(string id) =>
        (
            await Documents.ReadAsync(
                Vessels.Nasha,
                CosmosDocumentMapping.ProjectDocumentId(id),
                _none
            )
        )!.Body["money"]
            is JsonObject money
        && money.ContainsKey("actualCost");

    private async Task<Result> RunAsync(bool apply) =>
        await Command()
            .RunAsync(new CarryOverCostsOptions { Apply = apply }, _none);

    [Fact]
    public async Task ADryRunReportsAndWritesNothing()
    {
        string id = await SeedLegacyAsync(JsonValue.Create(1234.5m));

        Result result = await RunAsync(apply: false);

        Assert.True(result.IsSuccess);
        Assert.Contains(
            "USD: 1234.50 over 1 project(s)",
            _console.OutWriter.ToString(),
            StringComparison.Ordinal
        );
        Assert.Contains(
            "Dry run: nothing was written",
            _console.OutWriter.ToString(),
            StringComparison.Ordinal
        );
        Assert.True(await HasLegacyAsync(id));
        Assert.Empty(
            (await Store.ListNotesAsync(Vessels.Nasha, id, _none)).Value
        );
        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task ApplyAddsOneNoteWithTheCostAndDropsTheLegacyField()
    {
        string id = await SeedLegacyAsync(JsonValue.Create(1234.5m));
        Versioned<Project> before = (
            await Store.GetProjectAsync(Vessels.Nasha, id, _none)
        ).Value;

        Result result = await RunAsync(apply: true);

        Assert.True(result.IsSuccess);
        ProjectNote note = Assert
            .Single(
                (await Store.ListNotesAsync(Vessels.Nasha, id, _none)).Value
            )
            .Value;
        Assert.Equal(1234.5m, note.Cost);
        Assert.Equal(CarryOverCostsCommand.NoteText, note.Text);
        Assert.Equal(_run, note.RecordedAt);
        Assert.Equal(ImportActor.Id, note.Stamp.CreatedBy);
        Assert.Equal(
            CarryOverCostsCommand.NoteIdFor(Vessels.Nasha, id),
            note.Id
        );
        Assert.False(await HasLegacyAsync(id));

        // The total is the old value, and the stamp is as it was, so "Recently
        // updated" keeps its order.
        Assert.Equal(
            1234.5m,
            (await Store.TallyNotesAsync(Vessels.Nasha, [id], _none))[id].Cost
        );
        Assert.Equal(
            before.Value.Stamp,
            (await Store.GetProjectAsync(Vessels.Nasha, id, _none))
                .Value
                .Value
                .Stamp
        );
        Assert.Equal(
            5000m,
            (await Store.GetProjectAsync(Vessels.Nasha, id, _none))
                .Value
                .Value
                .Money
                ?.Budget
        );
        AuditEntry entry = Assert.Single(_audit.Entries);
        Assert.Equal(
            (ImportActor.Id, AuditActions.ProjectUpdate, id),
            (entry.Actor, entry.Action, entry.TargetId)
        );
        Assert.Contains("cost", entry.ChangedFields);
    }

    [Fact]
    public async Task ARerunAddsNothing()
    {
        string id = await SeedLegacyAsync(JsonValue.Create(80m));
        await RunAsync(apply: true);
        int audited = _audit.Entries.Count;

        Result again = await RunAsync(apply: true);

        Assert.True(again.IsSuccess);
        Assert.Single(
            (await Store.ListNotesAsync(Vessels.Nasha, id, _none)).Value
        );
        Assert.Equal(audited, _audit.Entries.Count);
    }

    [Fact]
    public async Task ARunThatStoppedAfterTheNoteStillCleansWithoutAddingASecondNote()
    {
        string id = await SeedLegacyAsync(JsonValue.Create(80m));
        ProjectNote note = new(
            CarryOverCostsCommand.NoteIdFor(Vessels.Nasha, id),
            Vessels.Nasha,
            id,
            CarryOverCostsCommand.NoteText,
            _run,
            [],
            Role.Editor,
            new AuditStamp(ImportActor.Id, _run, ImportActor.Id, _run)
        )
        {
            Cost = 80m,
        };
        Assert.True((await Store.CreateNoteAsync(note, _none)).IsSuccess);

        await RunAsync(apply: true);

        Assert.Single(
            (await Store.ListNotesAsync(Vessels.Nasha, id, _none)).Value
        );
        Assert.False(await HasLegacyAsync(id));
        Assert.Contains(
            "Already carried over (note exists): 1",
            _console.OutWriter.ToString(),
            StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData(0)]
    [InlineData(null)]
    public async Task AZeroOrNullCostIsOnlyCleaned(int? stored)
    {
        string id = await SeedLegacyAsync(
            stored is null ? null : JsonValue.Create(stored.Value)
        );

        await RunAsync(apply: true);

        Assert.Empty(
            (await Store.ListNotesAsync(Vessels.Nasha, id, _none)).Value
        );
        Assert.False(await HasLegacyAsync(id));
        Assert.Contains(
            "Only cleaned (zero or no cost, legacy field present): 1",
            _console.OutWriter.ToString(),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AProjectWithoutTheLegacyFieldIsLeftAlone()
    {
        string id = await SeedLegacyAsync(null, legacyProperty: false);

        await RunAsync(apply: true);

        Assert.Empty(
            (await Store.ListNotesAsync(Vessels.Nasha, id, _none)).Value
        );
        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task ANonDefaultCurrencyIsWarnedAbout()
    {
        await SeedLegacyAsync(JsonValue.Create(10m), "EUR");

        await RunAsync(apply: false);

        Assert.Contains(
            "Warning: EUR is not USD",
            _console.OutWriter.ToString(),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task WithoutStoredDocumentsItRefuses()
    {
        CarryOverCostsCommand command = new(
            Store,
            _audit,
            _console,
            TimeProvider.System
        );

        Result result = await command.RunAsync(
            new CarryOverCostsOptions { Apply = true },
            _none
        );

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
    }
}

public sealed class CarryOverCostsFakeFacts : CarryOverCostsContract
{
    internal override ILogbookDocuments CreateDocuments() =>
        new FakeLogbookDocuments();
}

public sealed class CarryOverCostsSqliteFacts
    : CarryOverCostsContract,
        IDisposable
{
    private readonly TempSqliteFile _file = new();

    internal override ILogbookDocuments CreateDocuments() =>
        new SqliteLogbookDocuments(_file.NewDatabase(), TimeProvider.System);

    public void Dispose() => _file.Dispose();
}
