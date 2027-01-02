/*
 * Module Name
 *
 *      LogbookVerifyFacts.cs
 *
 * Abstract
 *
 *      "logbook verify": every check flags its seeded bad data and passes a
 *      clean set, the report prints ids and counts but no email, and the verb
 *      writes nothing; the command runs against the fake documents and a real
 *      SQLite file.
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
using NashaLib.Notify;
using NashaLib.Settings;
using Xunit;

namespace NashaLib.Tests;

public class VerifyRulesFacts
{
    internal const string Oid = "aaaaaaaa-0000-4000-8000-0000000000a1";

    internal const string SecretEmail = "private.person@example.invalid";

    private static readonly long _stamp = new DateTimeOffset(
        2026,
        11,
        1,
        9,
        0,
        0,
        TimeSpan.Zero
    ).ToUnixTimeMilliseconds();

    private const string HashedId = "0123456789abcdef0123456789abcdef";

    internal static JsonObject Person(string oid = Oid) =>
        new()
        {
            ["id"] = $"person:{oid}",
            ["type"] = "person",
            ["vesselId"] = Vessels.Nasha,
            ["objectId"] = oid,
            ["displayName"] = "Someone",
            ["email"] = SecretEmail,
            ["lastSeen"] = _stamp,
        };

    internal static JsonObject Project(
        string projectId = "p1",
        string status = "Active",
        string? owner = Oid
    ) =>
        new()
        {
            ["id"] = $"project:{projectId}",
            ["type"] = "project",
            ["projectId"] = projectId,
            ["vesselId"] = Vessels.Nasha,
            ["title"] = "Watermaker",
            ["status"] = status,
            ["assignedTo"] = owner,
            ["money"] = new JsonObject { ["budget"] = 5000m },
            ["stamp"] = new JsonObject
            {
                ["createdBy"] = Oid,
                ["createdAt"] = _stamp,
                ["updatedBy"] = Oid,
                ["updatedAt"] = _stamp,
            },
        };

    internal static JsonObject Task(
        string projectId = "p1",
        string taskId = "t1",
        string? assignee = Oid
    ) =>
        new()
        {
            ["id"] = $"task:{projectId}:{taskId}",
            ["type"] = "task",
            ["taskId"] = taskId,
            ["projectId"] = projectId,
            ["vesselId"] = Vessels.Nasha,
            ["status"] = "ToDo",
            ["assignedTo"] = assignee,
            ["stamp"] = new JsonObject
            {
                ["createdBy"] = Oid,
                ["createdAt"] = _stamp,
                ["updatedBy"] = Oid,
                ["updatedAt"] = _stamp,
            },
        };

    internal static JsonObject Note(
        string projectId = "p1",
        string noteId = "n1",
        decimal? cost = 12.5m
    ) =>
        new()
        {
            ["id"] = $"note:{projectId}:{noteId}",
            ["type"] = "note",
            ["noteId"] = noteId,
            ["projectId"] = projectId,
            ["vesselId"] = Vessels.Nasha,
            ["recordedAt"] = _stamp,
            ["cost"] = cost,
            ["stamp"] = new JsonObject
            {
                ["createdBy"] = Oid,
                ["createdAt"] = _stamp,
                ["updatedBy"] = Oid,
                ["updatedAt"] = _stamp,
            },
        };

    internal static JsonObject[] Clean() =>
        [Person(), Project(), Task(), Note()];

    private static VerifyCheck Run(int number, params JsonObject[] documents) =>
        VerifyRules
            .Verify(Vessels.Nasha, documents)
            .Checks.Single(check => check.Number == number);

    [Fact]
    public void ACleanSetPassesEveryCheck()
    {
        VerifyReport report = VerifyRules.Verify(Vessels.Nasha, Clean());

        Assert.Equal(8, report.Checks.Count);
        Assert.Equal(0, report.Problems);
    }

    private static JsonObject Tool(object? purchasedAt, decimal paid = 40m) =>
        new()
        {
            ["id"] = "spare:t1",
            ["type"] = "spare",
            ["vesselId"] = Vessels.Nasha,
            ["kind"] = "Tool",
            ["paid"] = paid,
            ["purchasedAt"] = purchasedAt switch
            {
                long epoch => epoch,
                string text => text,
                _ => null,
            },
        };

    [Fact]
    public void AToolWithAPriceAndEpochMillisecondDateIsClean()
    {
        VerifyReport report = VerifyRules.Verify(Vessels.Nasha, [Tool(_stamp)]);

        Assert.Equal(0, report.Problems);
    }

    [Fact]
    public void Check7FlagsAToolPurchaseDateHeldAsIsoText() =>
        Assert.Equal(1, Run(7, Tool("2026-11-01T09:00:00.000Z")).Problems);

    [Theory]
    [InlineData(-1)]
    [InlineData(1000001)]
    public void Check5FlagsAToolPriceOutOfRange(int paid) =>
        Assert.Equal(1, Run(5, Tool(_stamp, paid)).Problems);

    [Fact]
    public void Check5FlagsAPriceOnAnItemThatIsNotATool()
    {
        JsonObject spare = Tool(_stamp);
        spare.Remove("kind");

        Assert.Equal(1, Run(5, spare).Problems);
    }

    [Theory]
    [InlineData("InProgress")]
    [InlineData("Testing")]
    [InlineData("Sailing")]
    public void Check1FlagsRetiredAndUnknownStatuses(string status)
    {
        VerifyCheck check = Run(1, Project("p1", status), Project("p2"));

        Assert.Equal(1, check.Problems);
        Assert.Equal(["project:p1"], check.Examples);
    }

    [Fact]
    public void Check1ExplainsTheRetiredNames() =>
        Assert.Contains(
            "retired",
            Assert.Single(Run(1, Project("p1", "Testing")).Notes),
            StringComparison.Ordinal
        );

    [Fact]
    public void Check2FlagsAMissingOrWrongVesselIdAndAnUnknownTypeAndCountsByType()
    {
        JsonObject noVessel = Project("p1");
        noVessel.Remove("vesselId");
        JsonObject odd = new()
        {
            ["id"] = "mystery:1",
            ["type"] = "mystery",
            ["vesselId"] = Vessels.Nasha,
        };
        JsonObject otherVessel = Project("p3");
        otherVessel["vesselId"] = Vessels.Sim;

        VerifyCheck check = Run(2, noVessel, odd, otherVessel, Project("p2"));

        Assert.Equal(3, check.Problems);
        Assert.Contains(
            "mystery 1",
            Assert.Single(check.Notes),
            StringComparison.Ordinal
        );
        Assert.Contains(
            "project 3",
            Assert.Single(check.Notes),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void Check2NamesTheStoresOwnTypeConstants()
    {
        Assert.Equal("setting", SettingDocuments.DocumentType);
        Assert.Equal("test-alarm", TestAlarmRecord.DocumentType);
    }

    [Theory]
    [InlineData("setting", "alerts:pushover-token")]
    [InlineData("setting", "settings:alerts")]
    [InlineData("test-alarm", "test-alarm:nasha")]
    [InlineData("public-passages", "public-passages:nasha")]
    [InlineData("segment", "segment:nasha:1")]
    [InlineData("lifetime-stats", "lifetime-stats:nasha")]
    [InlineData("tracking-run", "tracking-run:nasha")]
    public void Check2KnowsTheDocumentTypesTheStoreWrites(
        string type,
        string id
    )
    {
        JsonObject document = new()
        {
            ["id"] = id,
            ["type"] = type,
            ["vesselId"] = Vessels.Nasha,
        };

        Assert.Equal(0, Run(2, document).Problems);
    }

    [Fact]
    public void Check3FlagsAnOwnerOrAssigneeWhoIsNoPersonAndOnlyCountsTheUnassigned()
    {
        string stranger = "bbbbbbbb-0000-4000-8000-0000000000b2";

        VerifyCheck check = Run(
            3,
            Person(),
            Project("p1", owner: stranger),
            Project("p2", owner: null),
            Task("p1", "t1", stranger),
            Task("p1", "t2", null)
        );

        Assert.Equal(2, check.Problems);
        Assert.Equal(
            ["project:p1", "task:p1:t1"],
            check.Examples.Order(StringComparer.Ordinal)
        );
        Assert.Contains("Projects with no owner: 1", check.Notes);
        Assert.Contains("Tasks with no assignee: 1", check.Notes);
    }

    [Fact]
    public void Check3ResolvesAPersonFromAnotherPartition()
    {
        VerifyReport report = VerifyRules.Verify(
            Vessels.Nasha,
            [Project()],
            [Oid]
        );

        Assert.Equal(
            0,
            report.Checks.Single(check => check.Number == 3).Problems
        );
    }

    [Fact]
    public void Check4FlagsOrphanTasksAndNotes()
    {
        VerifyCheck check = Run(
            4,
            Project("p1"),
            Task("gone", "t1"),
            Note("gone", "n1"),
            Task("p1", "t2")
        );

        Assert.Equal(2, check.Problems);
        Assert.Equal(["task:gone:t1", "note:gone:n1"], check.Examples);
    }

    [Fact]
    public void Check5FlagsALegacyActualCost()
    {
        JsonObject project = Project();
        project["money"]!["actualCost"] = 10m;

        Assert.Equal(["project:p1"], Run(5, project).Examples);
    }

    [Fact]
    public void Check5FlagsANegativeNoteCost()
    {
        VerifyCheck check = Run(
            5,
            Project("p1"),
            Note("p1", "n1", -1m),
            Note("p1", "n2", 5m),
            Note("p1", "n3", 0m),
            Note("p1", "n4", null)
        );

        Assert.Equal(["note:p1:n1"], check.Examples);
    }

    [Fact]
    public void Check5FlagsANoteCostOverTheLimitOrWithThreeDecimals()
    {
        VerifyCheck check = Run(
            5,
            Project("p1"),
            Note("p1", "n1", 1000000.01m),
            Note("p1", "n2", 1.005m),
            Note("p1", "n3", 1000000m),
            Note("p1", "n4", 0.01m)
        );

        Assert.Equal(["note:p1:n1", "note:p1:n2"], check.Examples);
    }

    [Fact]
    public void Check5FlagsASpentOnWithNoCostBefore1900OrPastTheLastWrite()
    {
        long Ms(int year, int month, int day) =>
            new DateTimeOffset(
                year,
                month,
                day,
                9,
                0,
                0,
                TimeSpan.Zero
            ).ToUnixTimeMilliseconds();
        JsonObject WithSpentOn(string noteId, decimal? cost, long spentOn)
        {
            JsonObject note = Note("p1", noteId, cost);
            note["spentOn"] = spentOn;
            return note;
        }

        VerifyCheck check = Run(
            5,
            Project("p1"),
            WithSpentOn("n1", 5m, Ms(2020, 3, 10)),
            WithSpentOn("n2", null, Ms(2020, 3, 10)),
            WithSpentOn("n3", 5m, Ms(1899, 12, 31)),
            WithSpentOn("n4", 5m, Ms(2026, 11, 2)),
            WithSpentOn("n5", 5m, Ms(2026, 11, 3)),
            Note("p1", "n6", 5m)
        );

        // The last write is 1 November 2026 09:00; a day past it is allowed.
        Assert.Equal(
            ["note:p1:n2", "note:p1:n3", "note:p1:n5"],
            check.Examples
        );
    }

    [Fact]
    public void Check6FlagsADuplicateIdAndAnIdThatIsNotItsRecords()
    {
        JsonObject wrong = Task("p1", "t2");
        wrong["id"] = "task:p1:other";

        VerifyCheck check = Run(
            6,
            Project(),
            Task("p1", "t1"),
            Task("p1", "t1"),
            wrong
        );

        Assert.Equal(["task:p1:t1", "task:p1:other"], check.Examples);
    }

    [Fact]
    public void Check6FlagsAnImportedDocumentWhoseIdIsNotAHash()
    {
        JsonObject imported = Project("hand-made");
        imported["stamp"]!["createdBy"] = ImportActor.Id;
        JsonObject good = Project(HashedId);
        good["stamp"]!["createdBy"] = ImportActor.Id;

        Assert.Equal(["project:hand-made"], Run(6, imported, good).Examples);
    }

    [Theory]
    [InlineData("recordedAt", "2026-11-01 09:00:00")]
    [InlineData("recordedAt", "yesterday")]
    [InlineData("recordedAt", "2026-11-01T09:00:00+02:00")]
    public void Check7FlagsATimestampThatIsNotUtc(string field, string text)
    {
        JsonObject note = Note();
        note[field] = text;

        Assert.Equal(["note:p1:n1"], Run(7, note).Examples);
    }

    [Fact]
    public void Check7FlagsCreatedAfterUpdatedButNotEqual()
    {
        JsonObject late = Project("p1");
        late["stamp"]!["createdAt"] = _stamp + 86_400_000;

        Assert.Equal(["project:p1"], Run(7, late, Project("p2")).Examples);
    }

    [Fact]
    public void Check7ReportsACompleteProjectWithNoCompletedDateAsInfoOnly()
    {
        JsonObject done = Project("p1", "Complete");
        JsonObject dated = Project("p2", "Complete");
        dated["completedDate"] = _stamp;
        JsonObject open = Project("p3", "Active");

        VerifyCheck check = Run(7, done, dated, open);

        Assert.Equal(0, check.Problems);
        Assert.Equal(
            [
                "[INFO] Complete projects with no completed date: 1 (the app uses the last update)",
            ],
            check.Notes
        );
    }

    [Fact]
    public void Check7HasNoNoteWhenEveryCompleteProjectHasADate()
    {
        JsonObject dated = Project("p1", "Complete");
        dated["completedDate"] = _stamp;

        VerifyCheck check = Run(7, dated, Project("p2", "Active"));

        Assert.Empty(check.Notes);
    }

    [Fact]
    public void Check7StillFlagsAnUndatedCompleteProjectWithABadTimestamp()
    {
        JsonObject done = Project("p1", "Complete");
        done["stamp"]!["createdAt"] = _stamp + 86_400_000;

        VerifyCheck check = Run(7, done);

        Assert.Equal(["project:p1"], check.Examples);
        Assert.Single(check.Notes);
    }

    [Fact]
    public void Check8FlagsAPersonWithoutAnEmailOrObjectIdOrVesselId()
    {
        JsonObject noEmail = Person();
        noEmail.Remove("email");
        JsonObject noOid = Person("bbbbbbbb-0000-4000-8000-0000000000b2");
        noOid.Remove("objectId");
        JsonObject noVessel = Person("cccccccc-0000-4000-8000-0000000000c3");
        noVessel.Remove("vesselId");

        VerifyCheck check = Run(8, noEmail, noOid, noVessel);

        Assert.Equal(3, check.Problems);
    }

    [Fact]
    public void ExamplesAreCappedAtTen()
    {
        JsonObject[] orphans = Enumerable
            .Range(0, 25)
            .Select(orphanIdx => Task("gone", $"t{orphanIdx}"))
            .ToArray();

        VerifyCheck check = Run(4, orphans);

        Assert.Equal(25, check.Problems);
        Assert.Equal(VerifyRules.MaxExamples, check.Examples.Count);
    }
}

public abstract class LogbookVerifyContract
{
    private static readonly CancellationToken _none = CancellationToken.None;

    private readonly FakeConsole _console = new(isInputInteractive: false);

    private ILogbookDocuments? _documents;

    internal abstract ILogbookDocuments CreateDocuments();

    private ILogbookDocuments Documents => _documents ??= CreateDocuments();

    private async Task SeedAsync(params JsonObject[] documents)
    {
        foreach (JsonObject document in documents)
        {
            Assert.Equal(
                DocumentStatus.Ok,
                (
                    await Documents.CreateAsync(Vessels.Nasha, document, _none)
                ).Status
            );
        }
    }

    private Task<Result> RunAsync(string vesselId = Vessels.Nasha) =>
        new VerifyCommand(_console, Documents).RunAsync(
            new VerifyOptions { VesselId = vesselId },
            _none
        );

    [Fact]
    public async Task ACleanLogbookPasses()
    {
        await SeedAsync(VerifyRulesFacts.Clean());

        Result result = await RunAsync();

        Assert.True(result.IsSuccess);
        string text = _console.OutWriter.ToString();
        Assert.Contains("All checks passed", text, StringComparison.Ordinal);
        Assert.DoesNotContain("[PROBLEM]", text, StringComparison.Ordinal);
        Assert.Contains("Documents: 4", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BadDataIsReportedWithIdsAndNeverAnEmail()
    {
        JsonObject retired = VerifyRulesFacts.Project("p2", "InProgress");
        await SeedAsync(VerifyRulesFacts.Clean());
        await SeedAsync(retired, VerifyRulesFacts.Task("gone", "t9"));

        Result result = await RunAsync();

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
        string text = _console.OutWriter.ToString();
        Assert.Contains("2 problems found", text, StringComparison.Ordinal);
        Assert.Contains("project:p2", text, StringComparison.Ordinal);
        Assert.Contains("task:gone:t9", text, StringComparison.Ordinal);
        Assert.DoesNotContain(
            VerifyRulesFacts.SecretEmail,
            text,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain("Someone", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LeftoverIsoDatesAreAProblemWithTheDocumentIdAndAHintNotACrash()
    {
        JsonObject old = VerifyRulesFacts.Note("p1", "old");
        old["recordedAt"] = "2026-11-01T09:00:00.0000000Z";
        JsonObject nested = VerifyRulesFacts.Note("p1", "nested");
        nested["attachments"] = new JsonArray(
            new JsonObject
            {
                ["id"] = "a1",
                ["capture"] = new JsonObject
                {
                    ["capturedAt"] = "2026-11-01T09:00:00.0000000Z",
                },
            }
        );
        await SeedAsync(VerifyRulesFacts.Clean());
        await SeedAsync(old, nested);

        Result result = await RunAsync();

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
        string text = _console.OutWriter.ToString();
        Assert.Contains("[PROBLEM] 7.", text, StringComparison.Ordinal);
        Assert.Contains("note:p1:old", text, StringComparison.Ordinal);
        Assert.Contains("note:p1:nested", text, StringComparison.Ordinal);
        Assert.Contains("rewrite or re-import", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ItWritesNothing()
    {
        await SeedAsync(VerifyRulesFacts.Clean());
        await SeedAsync(VerifyRulesFacts.Project("p2", "Testing"));
        string[] before = (
            await Documents.QueryAsync(
                Vessels.Nasha,
                new LogbookQuery(LogbookQueryKind.All),
                _none
            )
        )
            .Select(stored => stored.ETag)
            .ToArray();

        await RunAsync();

        string[] after = (
            await Documents.QueryAsync(
                Vessels.Nasha,
                new LogbookQuery(LogbookQueryKind.All),
                _none
            )
        )
            .Select(stored => stored.ETag)
            .ToArray();
        Assert.Equal(before, after);
    }

    [Fact]
    public async Task AnotherVesselResolvesItsOwnersFromTheNashaPeople()
    {
        await SeedAsync(VerifyRulesFacts.Person());
        JsonObject project = VerifyRulesFacts.Project("s1");
        project["vesselId"] = Vessels.Sim;
        Assert.Equal(
            DocumentStatus.Ok,
            (await Documents.CreateAsync(Vessels.Sim, project, _none)).Status
        );

        Result result = await RunAsync(Vessels.Sim);

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task AnUnknownVesselIsNotFound() =>
        Assert.Equal(ErrorKind.NotFound, (await RunAsync("nope")).Error?.Kind);

    [Fact]
    public async Task WithoutStoredDocumentsItRefuses()
    {
        Result result = await new VerifyCommand(_console).RunAsync(
            new VerifyOptions(),
            _none
        );

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
    }
}

public sealed class LogbookVerifyFakeFacts : LogbookVerifyContract
{
    internal override ILogbookDocuments CreateDocuments() =>
        new FakeLogbookDocuments();
}

public sealed class LogbookVerifySqliteFacts
    : LogbookVerifyContract,
        IDisposable
{
    private readonly TempSqliteFile _file = new();

    internal override ILogbookDocuments CreateDocuments() =>
        new SqliteLogbookDocuments(_file.NewDatabase(), TimeProvider.System);

    public void Dispose() => _file.Dispose();
}
