/*
 * Module Name
 *
 *      LogbookDocumentsContract.cs
 *
 * Abstract
 *
 *      What CosmosLogbookStore needs from any ILogbookDocuments, run against the in-memory fake and the SQLite
 *      implementation so they can't drift apart: ETags, 404, 409, 412, all-or-nothing batches, vessels kept apart
 *      and every query kind's filter, projection and order.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

using NashaLib.Domain.Logbook;
using NashaLib.Storage;
using NashaLib.Storage.Cosmos;
using NashaLib.Storage.Sqlite;

using Xunit;

namespace NashaLib.Tests;

public abstract class LogbookDocumentsContract : IDisposable
{
    private const string Vessel = "nasha";

    private static readonly CancellationToken _none = CancellationToken.None;

    private ILogbookDocuments? _documents;

    internal ILogbookDocuments Documents => _documents ??= Create();

    internal abstract ILogbookDocuments Create();

    public virtual void Dispose()
    {
    }

    private static readonly long _updatedMs = new DateTimeOffset(2026, 12, 8, 10, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();

    // Fixtures name their dates as the old ISO text for readability; the store holds epoch milliseconds.
    private static long? Ms(string? iso) => iso is null ? null : StoredInstant.ParseIso(iso).ToUnixTimeMilliseconds();

    private static JsonObject Project(string projectId, string status = "Planned", string priority = "Normal", bool deleting = false)
    {
        var document = new JsonObject
        {
            ["id"] = $"project:{projectId}",
            ["type"] = "project",
            ["projectId"] = projectId,
            ["vesselId"] = Vessel,
            ["status"] = status,
            ["priority"] = priority,
            ["title"] = "Fix the étoile hatch ⚓",
            ["stamp"] = new JsonObject { ["updatedAt"] = _updatedMs },
        };
        if (deleting)
        {
            document["deleting"] = true;
        }

        return document;
    }

    private static JsonObject Task(string projectId, string taskId, string status = "ToDo", string? dueDate = null) => new()
    {
        ["id"] = $"task:{projectId}:{taskId}",
        ["type"] = "task",
        ["projectId"] = projectId,
        ["taskId"] = taskId,
        ["status"] = status,
        ["dueDate"] = Ms(dueDate),
    };

    private static JsonObject Note(string projectId, string noteId, string recordedAt) => new()
    {
        ["id"] = $"note:{projectId}:{noteId}",
        ["type"] = "note",
        ["projectId"] = projectId,
        ["noteId"] = noteId,
        ["recordedAt"] = Ms(recordedAt),
        ["attachments"] = new JsonArray(new JsonObject { ["name"] = "a.pdf" }),
    };

    private async Task AddAsync(string vesselId, params JsonObject[] documents)
    {
        foreach (var document in documents)
        {
            Assert.Equal(DocumentStatus.Ok, (await Documents.CreateAsync(vesselId, document, _none)).Status);
        }
    }

    private async Task<string[]> IdsAsync(LogbookQuery query) =>
        [.. (await Documents.QueryAsync(Vessel, query, _none)).Select(stored => (string)stored.Body["id"]!)];

    [Fact]
    public async Task ReadingAMissingDocumentGivesNull() =>
        Assert.Null(await Documents.ReadAsync(Vessel, "project:none", _none));

    [Fact]
    public async Task ACreatedDocumentReadsBackWithItsETagAndItsBodyIntact()
    {
        var created = await Documents.CreateAsync(Vessel, Project("p1"), _none);

        var stored = await Documents.ReadAsync(Vessel, "project:p1", _none);

        Assert.Equal(DocumentStatus.Ok, created.Status);
        Assert.NotNull(created.ETag);
        Assert.Equal(created.ETag, stored!.ETag);
        Assert.Equal(created.ETag, (string?)stored.Body["_etag"]);
        Assert.Equal("Fix the étoile hatch ⚓", (string?)stored.Body["title"]);
        Assert.Equal(_updatedMs, (long?)stored.Body["stamp"]!["updatedAt"]);
    }

    [Fact]
    public async Task CreatingTheSameIdAgainIsAConflictAndKeepsTheFirst()
    {
        await AddAsync(Vessel, Project("p1", priority: "High"));

        var again = await Documents.CreateAsync(Vessel, Project("p1", priority: "Low"), _none);

        Assert.Equal(DocumentStatus.AlreadyExists, again.Status);
        Assert.Equal("High", (string?)(await Documents.ReadAsync(Vessel, "project:p1", _none))!.Body["priority"]);
    }

    [Fact]
    public async Task ReplacingWithTheCurrentETagWritesAndGivesANewETag()
    {
        var created = await Documents.CreateAsync(Vessel, Project("p1"), _none);

        var replaced = await Documents.ReplaceAsync(Vessel, Project("p1", status: "Complete"), created.ETag!, _none);

        Assert.Equal(DocumentStatus.Ok, replaced.Status);
        Assert.NotEqual(created.ETag, replaced.ETag);
        var stored = await Documents.ReadAsync(Vessel, "project:p1", _none);
        Assert.Equal(replaced.ETag, stored!.ETag);
        Assert.Equal("Complete", (string?)stored.Body["status"]);
    }

    [Fact]
    public async Task ReplacingWithAStaleETagFailsThePreconditionAndChangesNothing()
    {
        var created = await Documents.CreateAsync(Vessel, Project("p1"), _none);
        await Documents.ReplaceAsync(Vessel, Project("p1", status: "Complete"), created.ETag!, _none);

        var stale = await Documents.ReplaceAsync(Vessel, Project("p1", status: "Blocked"), created.ETag!, _none);

        Assert.Equal(DocumentStatus.PreconditionFailed, stale.Status);
        Assert.Equal("Complete", (string?)(await Documents.ReadAsync(Vessel, "project:p1", _none))!.Body["status"]);
    }

    [Fact]
    public async Task ReplacingAMissingDocumentIsNotFound() =>
        Assert.Equal(DocumentStatus.NotFound, (await Documents.ReplaceAsync(Vessel, Project("p1"), "\"x\"", _none)).Status);

    [Fact]
    public async Task DeletingNeedsAMatchingETagWhenOneIsGivenAndOtherwiseDeletesWhateverIsStored()
    {
        var created = await Documents.CreateAsync(Vessel, Project("p1"), _none);
        await AddAsync(Vessel, Project("p2"));

        Assert.Equal(DocumentStatus.PreconditionFailed, (await Documents.DeleteAsync(Vessel, "project:p1", "\"stale\"", _none)).Status);
        Assert.NotNull(await Documents.ReadAsync(Vessel, "project:p1", _none));
        Assert.Equal(DocumentStatus.Ok, (await Documents.DeleteAsync(Vessel, "project:p1", created.ETag, _none)).Status);
        Assert.Equal(DocumentStatus.Ok, (await Documents.DeleteAsync(Vessel, "project:p2", null, _none)).Status);
        Assert.Equal(DocumentStatus.NotFound, (await Documents.DeleteAsync(Vessel, "project:p2", null, _none)).Status);
        Assert.Equal(DocumentStatus.NotFound, (await Documents.DeleteAsync(Vessel, "project:p2", "\"x\"", _none)).Status);
    }

    [Fact]
    public async Task ABatchDeletesEverythingOrNothing()
    {
        await AddAsync(Vessel, Project("p1"), Task("p1", "t1"), Task("p1", "t2"));

        var missing = await Documents.DeleteBatchAsync(Vessel, ["task:p1:t1", "task:p1:gone", "task:p1:t2"], _none);
        Assert.Equal(DocumentStatus.NotFound, missing.Status);
        Assert.NotNull(await Documents.ReadAsync(Vessel, "task:p1:t1", _none));
        Assert.NotNull(await Documents.ReadAsync(Vessel, "task:p1:t2", _none));

        var done = await Documents.DeleteBatchAsync(Vessel, ["task:p1:t1", "task:p1:t2"], _none);
        Assert.Equal(DocumentStatus.Ok, done.Status);
        Assert.Null(await Documents.ReadAsync(Vessel, "task:p1:t1", _none));
        Assert.NotNull(await Documents.ReadAsync(Vessel, "project:p1", _none));
    }

    [Fact]
    public async Task ABatchOfTheLimitIsDeletedAndOneOverIsRefused()
    {
        var ids = Enumerable.Range(0, ILogbookDocuments.MaxBatchOperations + 1).Select(taskIdx => $"t{taskIdx}").ToArray();
        await AddAsync(Vessel, [.. ids.Select(taskId => Task("p1", taskId))]);

        await Assert.ThrowsAnyAsync<Exception>(() =>
            Documents.DeleteBatchAsync(Vessel, [.. ids.Select(taskId => $"task:p1:{taskId}")], _none));

        Assert.Equal(DocumentStatus.Ok, (await Documents.DeleteBatchAsync(Vessel, [.. ids.Take(ILogbookDocuments.MaxBatchOperations).Select(taskId => $"task:p1:{taskId}")], _none)).Status);
        Assert.Single(await IdsAsync(new LogbookQuery(LogbookQueryKind.Tasks, "p1")));
    }

    [Fact]
    public async Task VesselsAreKeptApartEvenWithTheSameIds()
    {
        await AddAsync(Vessel, Project("p1", priority: "High"));
        await AddAsync("sim", Project("p1", priority: "Low"));

        Assert.Equal("High", (string?)(await Documents.ReadAsync(Vessel, "project:p1", _none))!.Body["priority"]);
        Assert.Equal("Low", (string?)(await Documents.ReadAsync("sim", "project:p1", _none))!.Body["priority"]);
        await Documents.DeleteAsync("sim", "project:p1", null, _none);
        Assert.NotNull(await Documents.ReadAsync(Vessel, "project:p1", _none));
        Assert.Single(await IdsAsync(new LogbookQuery(LogbookQueryKind.Projects)));
    }

    [Fact]
    public async Task ProjectsAreListedByIdLeavingOutThoseBeingDeletedAndMatchingTheFilter()
    {
        await AddAsync(Vessel,
            Project("p3", "Blocked", "High"), Project("p1", "Planned", "Normal"), Project("p2", "Complete", "High"), Project("p4", "Planned", "High", deleting: true));

        Assert.Equal(["project:p1", "project:p2", "project:p3"], await IdsAsync(new LogbookQuery(LogbookQueryKind.Projects)));
        var openHigh = new LogbookQuery(LogbookQueryKind.Projects) { Filter = ProjectFilter.Open with { Only = ProjectPriority.High } };
        Assert.Equal(["project:p3"], await IdsAsync(openHigh));
        Assert.Equal(1, await Documents.CountAsync(Vessel, openHigh, _none));
        Assert.Equal(3, await Documents.CountAsync(Vessel, new LogbookQuery(LogbookQueryKind.Projects), _none));
        var notHigh = new LogbookQuery(LogbookQueryKind.Projects) { Filter = ProjectFilter.Any with { Except = ProjectPriority.High } };
        Assert.Equal(["project:p1"], await IdsAsync(notHigh));
    }

    [Fact]
    public async Task ProjectRowsCarryOnlyWhatPagingNeedsAndNoETag()
    {
        await AddAsync(Vessel, Project("p1", "Blocked", "High"));

        var row = Assert.Single(await Documents.QueryAsync(Vessel, new LogbookQuery(LogbookQueryKind.ProjectRows), _none));

        Assert.Equal(string.Empty, row.ETag);
        Assert.Equal(["priority", "projectId", "status", "updatedAt"], row.Body.Where(property => property.Value is not null).Select(property => property.Key).Order(StringComparer.Ordinal));
        Assert.Equal(_updatedMs, (long?)row.Body["updatedAt"]);
    }

    [Fact]
    public async Task ProjectsByIdsAndTheTasksAndNotesOfProjectsAreScopedToTheIdsGiven()
    {
        await AddAsync(Vessel,
            Project("p1"), Project("p2"), Project("p3", deleting: true),
            Task("p1", "t1"), Task("p2", "t2"), Task("p3", "t3"),
            Note("p1", "n1", "2026-12-01T00:00:00.0000000Z"), Note("p2", "n2", "2026-12-01T00:00:00.0000000Z"));
        var ids = new LogbookQuery(LogbookQueryKind.ProjectsByIds) { ProjectIds = ["p2", "p1", "p3", "none"] };

        Assert.Equal(["project:p1", "project:p2"], await IdsAsync(ids));
        Assert.Equal(["task:p1:t1", "task:p2:t2", "task:p3:t3"], (await IdsAsync(ids with { Kind = LogbookQueryKind.TasksOfProjects })).Order(StringComparer.Ordinal));
        var tallies = await Documents.QueryAsync(Vessel, ids with { Kind = LogbookQueryKind.NoteTallies }, _none);
        Assert.Equal(2, tallies.Count);
        Assert.All(tallies, tally => Assert.Equal("a.pdf", (string?)tally.Body["attachments"]![0]!["name"]));
        Assert.All(tallies, tally => Assert.Equal(string.Empty, tally.ETag));
    }

    [Fact]
    public async Task TasksAreByIdAndNotesNewestFirstWithTheLaterIdFirstOnATie()
    {
        await AddAsync(Vessel,
            Task("p1", "tb"), Task("p1", "ta"), Task("p2", "tz"),
            Note("p1", "n1", "2026-12-01T00:00:00.0000000Z"), Note("p1", "n3", "2026-12-02T00:00:00.0000000Z"),
            Note("p1", "n2", "2026-12-02T00:00:00.0000000Z"), Note("p2", "n9", "2026-12-09T00:00:00.0000000Z"));

        Assert.Equal(["task:p1:ta", "task:p1:tb"], await IdsAsync(new LogbookQuery(LogbookQueryKind.Tasks, "p1")));
        Assert.Equal(["note:p1:n3", "note:p1:n2", "note:p1:n1"], await IdsAsync(new LogbookQuery(LogbookQueryKind.Notes, "p1")));
        Assert.Equal(2, await Documents.CountAsync(Vessel, new LogbookQuery(LogbookQueryKind.Tasks, "p1"), _none));
        Assert.Equal(3, await Documents.CountAsync(Vessel, new LogbookQuery(LogbookQueryKind.Notes, "p1"), _none));
    }

    [Fact]
    public async Task ChildrenAreOnlyIdsOfTheProjectsTasksAndNotes()
    {
        await AddAsync(Vessel, Project("p1"), Task("p1", "t1"), Note("p1", "n1", "2026-12-01T00:00:00.0000000Z"), Task("p2", "t2"));

        var children = await Documents.QueryAsync(Vessel, new LogbookQuery(LogbookQueryKind.Children, "p1"), _none);

        Assert.Equal(["note:p1:n1", "task:p1:t1"], children.Select(child => (string)child.Body["id"]!).Order(StringComparer.Ordinal));
        Assert.All(children, child => Assert.Single(child.Body));
    }

    [Fact]
    public async Task OnlyTasksNotDoneAndDueBeforeTheCutoffAreListedWithTheirProject()
    {
        await AddAsync(Vessel,
            Task("p1", "early", dueDate: "2026-12-01T00:00:00.0000000Z"),
            Task("p2", "done", status: "Done", dueDate: "2026-12-01T00:00:00.0000000Z"),
            Task("p3", "onTheCutoff", dueDate: "2026-12-10T00:00:00.0000000Z"),
            Task("p4", "late", dueDate: "2026-12-11T00:00:00.0000000Z"),
            Task("p5", "undated"));
        var cutoff = new DateTimeOffset(2026, 12, 10, 0, 0, 0, TimeSpan.Zero);

        var due = await Documents.QueryAsync(Vessel, new LogbookQuery(LogbookQueryKind.TasksDueBefore) { Before = cutoff }, _none);

        Assert.Equal(["p1"], due.Select(row => (string)row.Body["projectId"]!));
    }

    [Fact]
    public async Task DueDatesAreComparedAsInstants()
    {
        var early = Task("p1", "early");
        early["dueDate"] = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        var late = Task("p2", "late");
        late["dueDate"] = new DateTimeOffset(2026, 12, 11, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        await AddAsync(Vessel, early, late);

        var due = await Documents.QueryAsync(
            Vessel, new LogbookQuery(LogbookQueryKind.TasksDueBefore) { Before = new DateTimeOffset(2026, 12, 10, 0, 0, 0, TimeSpan.Zero) }, _none);

        Assert.Equal(["p1"], due.Select(row => (string)row.Body["projectId"]!));
    }

    // Decision #83: old ISO text is refused, naming the document and field, never skipped.
    [Fact]
    public async Task ADueDateOfIsoTextIsRefusedNamingTheDocument()
    {
        var text = Task("p3", "textDue");
        text["dueDate"] = "2026-12-02T00:00:00.0000000Z";
        await AddAsync(Vessel, text);

        var refused = await Assert.ThrowsAsync<InvalidDataException>(() => Documents.QueryAsync(
            Vessel, new LogbookQuery(LogbookQueryKind.TasksDueBefore) { Before = new DateTimeOffset(2026, 12, 10, 0, 0, 0, TimeSpan.Zero) }, _none));

        Assert.Contains("dueDate", refused.Message, StringComparison.Ordinal);
        Assert.Contains("migrate-dates --apply", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NotesListNewestFirstByInstant()
    {
        JsonObject Note(string id, long recordedAt) => new() { ["id"] = $"note:p1:{id}", ["type"] = "note", ["projectId"] = "p1", ["noteId"] = id, ["recordedAt"] = recordedAt };
        long Ms(int day) => new DateTimeOffset(2026, 12, day, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        await AddAsync(Vessel, Note("a", Ms(1)), Note("b", Ms(3)), Note("c", Ms(5)), Note("d", Ms(2)));

        Assert.Equal(["note:p1:c", "note:p1:b", "note:p1:d", "note:p1:a"], await IdsInOrderAsync(new LogbookQuery(LogbookQueryKind.Notes, "p1")));
    }

    [Fact]
    public async Task ANoteRecordedAtOfIsoTextIsRefusedNamingTheDocument()
    {
        await AddAsync(Vessel, new JsonObject { ["id"] = "note:p1:t", ["type"] = "note", ["projectId"] = "p1", ["noteId"] = "t", ["recordedAt"] = "2026-12-03T00:00:00.0000000Z" });

        var refused = await Assert.ThrowsAsync<InvalidDataException>(() => Documents.QueryAsync(Vessel, new LogbookQuery(LogbookQueryKind.Notes, "p1"), _none));

        Assert.Contains("note:p1:t", refused.Message, StringComparison.Ordinal);
        Assert.Contains("recordedAt", refused.Message, StringComparison.Ordinal);
    }

    private async Task<List<string>> IdsInOrderAsync(LogbookQuery query) =>
        [.. (await Documents.QueryAsync(Vessel, query, _none)).Select(document => (string)document.Body["id"]!)];

    [Fact]
    public async Task PeopleAreListedByIdAndNothingElse()
    {
        await AddAsync(Vessel, Project("p1"),
            new JsonObject { ["id"] = "person:b", ["type"] = "person", ["objectId"] = "b" },
            new JsonObject { ["id"] = "person:a", ["type"] = "person", ["objectId"] = "a" });

        Assert.Equal(["person:a", "person:b"], await IdsAsync(new LogbookQuery(LogbookQueryKind.People)));
    }
}

public sealed class FakeLogbookDocumentsContractFacts : LogbookDocumentsContract
{
    internal override ILogbookDocuments Create() => new FakeLogbookDocuments();
}

public sealed class SqliteLogbookDocumentsContractFacts : LogbookDocumentsContract
{
    private readonly TempSqliteFile _file = new();

    internal override ILogbookDocuments Create() => new SqliteLogbookDocuments(_file.NewDatabase(), TimeProvider.System);

    public override void Dispose() => _file.Dispose();
}
