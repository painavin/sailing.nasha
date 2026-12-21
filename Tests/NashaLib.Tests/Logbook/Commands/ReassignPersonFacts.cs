/*
 * Module Name
 *
 *      ReassignPersonFacts.cs
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 3
 *      docs/architecture/common/time-and-dates.md section 1
 *      docs/architecture/people/people.md section 2
 *
 * Abstract
 *
 *      "logbook reassign-person" on the fake documents and a real SQLite file:
 *      dry run, the exact fields moved, authorship only with the flag, retire
 *      guard, ambiguous or missing person, audit entries, and no email in the
 *      output.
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
using NashaLib.People;
using NashaLib.Settings;
using Xunit;

namespace NashaLib.Tests;

public abstract class ReassignPersonContract
{
    private const string OldId = "aaaaaaaa-0000-4000-8000-000000000001";

    private const string NewId = "bbbbbbbb-0000-4000-8000-000000000002";

    private const string OtherId = "cccccccc-0000-4000-8000-000000000003";

    private const string OldEmail = "navin.code@example.invalid";

    private const string NewEmail = "navin.google@example.invalid";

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

    private ReassignPersonCommand Command() =>
        new(_audit, _console, new FixedTimeProvider(_run), Documents);

    private static ReassignPersonOptions Options(
        string from = OldEmail,
        string to = NewEmail,
        bool apply = false,
        bool authors = false,
        bool retire = false,
        string vessel = Vessels.Nasha
    ) =>
        new(from, to)
        {
            Apply = apply,
            IncludeAuthors = authors,
            RetireFrom = retire,
            VesselId = vessel,
        };

    private async Task PersonAsync(string oid, string name, string email)
    {
        CosmosPeopleStore people = new(Documents, new FixedTimeProvider(_then));
        await people.RecordAsync(
            new PersonSignIn(oid, name, email, ["Owner"]),
            _none
        );
    }

    private async Task<string> ProjectAsync(
        string? owner,
        string creator = OldId,
        string vessel = Vessels.Nasha
    )
    {
        string id = LogbookIds.NewId();
        AuditStamp stamp = new(creator, _then, creator, _then.AddDays(1));
        Project project = new(
            id,
            vessel,
            $"Secret title {id}",
            null,
            "Rigging",
            ProjectPriority.Normal,
            ProjectStatus.Active,
            null,
            null,
            null,
            null,
            null,
            stamp
        )
        {
            AssignedTo = owner,
        };
        Assert.True((await Store.CreateProjectAsync(project, _none)).IsSuccess);
        return id;
    }

    private async Task<string> TaskAsync(
        string projectId,
        string? assignee,
        string creator = OldId
    )
    {
        string id = LogbookIds.NewId();
        ProjectTask task = new(
            id,
            Vessels.Nasha,
            projectId,
            "Secret task",
            ProjectTaskStatus.ToDo,
            null,
            assignee,
            null,
            new AuditStamp(creator, _then, creator, _then)
        );
        Assert.True((await Store.CreateTaskAsync(task, _none)).IsSuccess);
        return id;
    }

    private async Task<string> NoteAsync(string projectId, string author)
    {
        string id = LogbookIds.NewId();
        ProjectNote note = new(
            id,
            Vessels.Nasha,
            projectId,
            "Secret note text",
            _then,
            [],
            Role.Editor,
            new AuditStamp(author, _then, author, _then)
        );
        Assert.True((await Store.CreateNoteAsync(note, _none)).IsSuccess);
        return id;
    }

    // Two people, and: p1 (owned by old, made by old) with two old tasks and a
    // note by old; p2 owned by someone else with one old task and a note by
    // them.
    private async Task<(
        string P1,
        string P2,
        string TaskOld,
        string TaskOther,
        string NoteOld,
        string NoteOther
    )> SeedAsync()
    {
        await PersonAsync(OldId, "Navin Code", OldEmail);
        await PersonAsync(NewId, "Navin Google", NewEmail);
        await PersonAsync(OtherId, "Shannon", "shannon@example.invalid");
        string p1 = await ProjectAsync(OldId);
        string p2 = await ProjectAsync(OtherId, creator: OtherId);
        string taskOld = await TaskAsync(p1, OldId);
        await TaskAsync(p1, OldId, creator: OtherId);
        string taskOther = await TaskAsync(p2, OtherId);
        string noteOld = await NoteAsync(p1, OldId);
        string noteOther = await NoteAsync(p2, OtherId);
        return (p1, p2, taskOld, taskOther, noteOld, noteOther);
    }

    private async Task<JsonObject> RawAsync(
        string id,
        string vessel = Vessels.Nasha
    ) => (await Documents.ReadAsync(vessel, id, _none))!.Body;

    private async Task<string> SnapshotAsync()
    {
        IReadOnlyList<StoredDocument> all = await Documents.QueryAsync(
            Vessels.Nasha,
            new LogbookQuery(LogbookQueryKind.All),
            _none
        );
        return string.Join(
            '\n',
            all.OrderBy(
                    document => (string?)document.Body["id"],
                    StringComparer.Ordinal
                )
                .Select(document => document.Body.ToJsonString())
        );
    }

    private static string Stamp(JsonObject body, string field) =>
        (string)body["stamp"]![field]!;

    // Dates are stored as epoch milliseconds.
    private static DateTimeOffset StampInstant(JsonObject body, string field) =>
        DateTimeOffset.FromUnixTimeMilliseconds((long)body["stamp"]![field]!);

    private string Output => _console.OutWriter.ToString();

    [Fact]
    public async Task ADryRunWritesNothingAndReportsCountsOnly()
    {
        await SeedAsync();
        string before = await SnapshotAsync();

        Result result = await Command().RunAsync(Options(retire: true), _none);

        Assert.True(result.IsSuccess);
        Assert.Equal(before, await SnapshotAsync());
        Assert.Empty(_audit.Entries);
        Assert.Contains(
            "project.assignedTo: 1",
            Output,
            StringComparison.Ordinal
        );
        Assert.Contains("task.assignedTo: 2", Output, StringComparison.Ordinal);
        Assert.Contains(
            "Authorship left alone",
            Output,
            StringComparison.Ordinal
        );
        Assert.Contains("REFUSED", Output, StringComparison.Ordinal);
        Assert.Contains(
            "Dry run: nothing was written",
            Output,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ApplyMovesAssignmentsOnlyLeavingAuthorsStampsAndOtherAssignees()
    {
        (
            string P1,
            string P2,
            string TaskOld,
            string TaskOther,
            string NoteOld,
            string NoteOther
        ) seed = await SeedAsync();

        Result result = await Command().RunAsync(Options(apply: true), _none);

        Assert.True(result.IsSuccess);
        JsonObject p1 = await RawAsync(
            CosmosDocumentMapping.ProjectDocumentId(seed.P1)
        );
        Assert.Equal(NewId, (string?)p1["assignedTo"]);
        Assert.Equal(OldId, Stamp(p1, "createdBy"));
        Assert.Equal(OldId, Stamp(p1, "updatedBy"));
        Assert.Equal(
            _then.AddDays(1).ToUniversalTime(),
            StampInstant(p1, "updatedAt")
        );
        Assert.Equal(
            OtherId,
            (string?)
                (
                    await RawAsync(
                        CosmosDocumentMapping.ProjectDocumentId(seed.P2)
                    )
                )["assignedTo"]
        );
        Assert.Equal(
            NewId,
            (string?)
                (
                    await RawAsync(
                        CosmosDocumentMapping.TaskDocumentId(
                            seed.P1,
                            seed.TaskOld
                        )
                    )
                )["assignedTo"]
        );
        Assert.Equal(
            OtherId,
            (string?)
                (
                    await RawAsync(
                        CosmosDocumentMapping.TaskDocumentId(
                            seed.P2,
                            seed.TaskOther
                        )
                    )
                )["assignedTo"]
        );
        Assert.Equal(
            OldId,
            Stamp(
                await RawAsync(
                    CosmosDocumentMapping.NoteDocumentId(seed.P1, seed.NoteOld)
                ),
                "createdBy"
            )
        );
        Assert.Equal("Secret title", ((string)p1["title"]!)[..12]);
    }

    [Fact]
    public async Task ApplyWritesOneAuditEntryPerChangedDocumentWithFieldNamesOnly()
    {
        (
            string P1,
            string P2,
            string TaskOld,
            string TaskOther,
            string NoteOld,
            string NoteOther
        ) seed = await SeedAsync();

        await Command().RunAsync(Options(apply: true), _none);

        Assert.Equal(3, _audit.Entries.Count);
        Assert.All(_audit.Entries, entry =>
            Assert.Equal(["assignedTo"], entry.ChangedFields)
        );
        Assert.Equal(
            1,
            _audit.Entries.Count(entry =>
                entry.Action == AuditActions.ProjectUpdate
                && entry.TargetId == seed.P1
            )
        );
        Assert.Equal(
            2,
            _audit.Entries.Count(entry =>
                entry.Action == AuditActions.TaskUpdate
            )
        );
    }

    // The CLI prints emails in full, but nothing stored or logged by the verb
    // carries one.
    [Fact]
    public async Task NoAuditEntryCarriesAnEmail()
    {
        await SeedAsync();

        await Command()
            .RunAsync(Options(apply: true, authors: true, retire: true), _none);

        Assert.NotEmpty(_audit.Entries);
        Assert.All(_audit.Entries, entry =>
            Assert.DoesNotContain(
                "example.invalid",
                entry.ToString(),
                StringComparison.Ordinal
            )
        );
    }

    [Fact]
    public async Task IncludeAuthorsAlsoMovesStampsOfProjectsTasksAndNotesAndKeepsTheRole()
    {
        (
            string P1,
            string P2,
            string TaskOld,
            string TaskOther,
            string NoteOld,
            string NoteOther
        ) seed = await SeedAsync();

        Result result = await Command()
            .RunAsync(Options(apply: true, authors: true), _none);

        Assert.True(result.IsSuccess);
        JsonObject note = await RawAsync(
            CosmosDocumentMapping.NoteDocumentId(seed.P1, seed.NoteOld)
        );
        Assert.Equal(NewId, Stamp(note, "createdBy"));
        Assert.Equal(NewId, Stamp(note, "updatedBy"));
        Assert.Equal("Editor", (string?)note["authorRole"]);
        JsonObject p1 = await RawAsync(
            CosmosDocumentMapping.ProjectDocumentId(seed.P1)
        );
        Assert.Equal(
            (NewId, NewId),
            (Stamp(p1, "createdBy"), Stamp(p1, "updatedBy"))
        );
        Assert.Equal(_then.AddDays(1), StampInstant(p1, "updatedAt"));
        Assert.Equal(
            OtherId,
            Stamp(
                await RawAsync(
                    CosmosDocumentMapping.NoteDocumentId(
                        seed.P2,
                        seed.NoteOther
                    )
                ),
                "createdBy"
            )
        );
        Assert.Contains(_audit.Entries, entry =>
            entry.Action == AuditActions.NoteUpdate
            && entry.ChangedFields.SequenceEqual(["createdBy", "updatedBy"])
        );
        Assert.Contains(
            "authorRole is kept as stored",
            Output,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ARerunChangesNothingAndWritesNoAudit()
    {
        await SeedAsync();
        await Command().RunAsync(Options(apply: true, authors: true), _none);
        string snapshot = await SnapshotAsync();
        int audited = _audit.Entries.Count;

        Result again = await Command()
            .RunAsync(Options(apply: true, authors: true), _none);

        Assert.True(again.IsSuccess);
        Assert.Equal(snapshot, await SnapshotAsync());
        Assert.Equal(audited, _audit.Entries.Count);
        Assert.Contains(
            "Applied: 0 document(s)",
            Output,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task RetireWithoutAuthorsIsRefusedBeforeAnythingIsWritten()
    {
        await SeedAsync();
        string before = await SnapshotAsync();

        Result result = await Command()
            .RunAsync(Options(apply: true, retire: true), _none);

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
        Assert.Equal(before, await SnapshotAsync());
        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task RetireWithAuthorsDeletesTheOldPersonAndAuditsIt()
    {
        await SeedAsync();

        Result result = await Command()
            .RunAsync(Options(apply: true, authors: true, retire: true), _none);

        Assert.True(result.IsSuccess);
        Assert.Null(
            await Documents.ReadAsync(
                Vessels.Nasha,
                CosmosDocumentMapping.PersonDocumentId(OldId),
                _none
            )
        );
        Assert.NotNull(
            await Documents.ReadAsync(
                Vessels.Nasha,
                CosmosDocumentMapping.PersonDocumentId(NewId),
                _none
            )
        );
        Assert.Contains(_audit.Entries, entry =>
            entry.Action == AuditActions.PersonRetire
            && entry.ChangedFields.SequenceEqual(["document"])
        );
        IReadOnlyList<StoredDocument> people = await Documents.QueryAsync(
            Vessels.Nasha,
            new LogbookQuery(LogbookQueryKind.People),
            _none
        );
        Assert.Equal(2, people.Count);
    }

    [Fact]
    public async Task RetireIsRefusedWhileAnotherVesselStillPointsAtTheOldPerson()
    {
        await SeedAsync();
        await ProjectAsync(OldId, vessel: Vessels.Sim);

        Result result = await Command()
            .RunAsync(Options(apply: true, authors: true, retire: true), _none);

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
        Assert.NotNull(
            await Documents.ReadAsync(
                Vessels.Nasha,
                CosmosDocumentMapping.PersonDocumentId(OldId),
                _none
            )
        );
    }

    [Fact]
    public async Task AnotherVesselIsUntouchedWhenOneIsReassigned()
    {
        await SeedAsync();
        string simProject = await ProjectAsync(OldId, vessel: Vessels.Sim);

        await Command().RunAsync(Options(apply: true, authors: true), _none);

        Assert.Equal(
            OldId,
            (string?)
                (
                    await RawAsync(
                        CosmosDocumentMapping.ProjectDocumentId(simProject),
                        Vessels.Sim
                    )
                )["assignedTo"]
        );
        Assert.Equal(
            OldId,
            Stamp(
                await RawAsync(
                    CosmosDocumentMapping.ProjectDocumentId(simProject),
                    Vessels.Sim
                ),
                "createdBy"
            )
        );
    }

    [Fact]
    public async Task RerunningAfterRetireStillResolvesTheOldObjectIdAndDoesNothing()
    {
        await SeedAsync();
        await Command()
            .RunAsync(Options(apply: true, authors: true, retire: true), _none);

        Result again = await Command()
            .RunAsync(
                Options(
                    from: OldId,
                    to: NewId,
                    apply: true,
                    authors: true,
                    retire: true
                ),
                _none
            );

        Assert.True(again.IsSuccess);
        Assert.Contains("already gone", Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ObjectIdsResolveLikeEmails()
    {
        await SeedAsync();

        Result result = await Command()
            .RunAsync(
                Options(from: OldId, to: NewId.ToUpperInvariant(), apply: true),
                _none
            );

        Assert.True(result.IsSuccess);
        Assert.Contains(
            "Applied: 3 document(s)",
            Output,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ASamePersonByEmailOrByIdIsRefused()
    {
        await SeedAsync();

        Result byEmail = await Command()
            .RunAsync(
                Options(
                    from: OldEmail,
                    to: OldEmail.ToUpperInvariant(),
                    apply: true
                ),
                _none
            );
        Result mixed = await Command()
            .RunAsync(Options(from: OldEmail, to: OldId, apply: true), _none);

        Assert.Equal(ErrorKind.Validation, byEmail.Error?.Kind);
        Assert.Equal(ErrorKind.Validation, mixed.Error?.Kind);
        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task AMissingOrAmbiguousPersonIsRefusedWithoutEchoingTheEmail()
    {
        await SeedAsync();
        await PersonAsync(
            "dddddddd-0000-4000-8000-000000000004",
            "Twin",
            OldEmail
        );

        Result ambiguous = await Command()
            .RunAsync(Options(apply: true), _none);
        Result missingTo = await Command()
            .RunAsync(
                Options(from: OldId, to: "nobody@example.invalid", apply: true),
                _none
            );
        Result missingToId = await Command()
            .RunAsync(
                Options(
                    from: OldId,
                    to: "eeeeeeee-0000-4000-8000-000000000005",
                    apply: true
                ),
                _none
            );
        Result junk = await Command()
            .RunAsync(Options(from: "not an id", apply: true), _none);

        Assert.Equal(ErrorKind.Conflict, ambiguous.Error?.Kind);
        Assert.Equal(ErrorKind.NotFound, missingTo.Error?.Kind);
        Assert.Equal(ErrorKind.NotFound, missingToId.Error?.Kind);
        Assert.Equal(ErrorKind.Validation, junk.Error?.Kind);
        Assert.DoesNotContain(
            "example.invalid",
            missingTo.Error?.Message,
            StringComparison.Ordinal
        );
        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task TheReportPrintsTheWholeEmailButNoTitleNoteTextOrFullObjectId()
    {
        await SeedAsync();

        await Command().RunAsync(Options(), _none);
        await Command()
            .RunAsync(Options(apply: true, authors: true, retire: true), _none);

        Assert.DoesNotContain("*****", Output, StringComparison.Ordinal);
        Assert.DoesNotContain("Secret", Output, StringComparison.Ordinal);
        Assert.DoesNotContain(OldId, Output, StringComparison.Ordinal);
        Assert.DoesNotContain(NewId, Output, StringComparison.Ordinal);
        Assert.Contains(
            "navin.code@example.invalid",
            Output,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "navin.google@example.invalid",
            Output,
            StringComparison.Ordinal
        );
        Assert.Contains("aaaaaaaa...", Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task VerifyFlagsAnAssigneeWhoseDocumentWasRetiredAndPassesAfterAReassign()
    {
        await SeedAsync();
        await Documents.DeleteAsync(
            Vessels.Nasha,
            CosmosDocumentMapping.PersonDocumentId(OldId),
            null,
            _none
        );
        VerifyCommand verify = new(_console, Documents);

        Result dangling = await verify.RunAsync(new VerifyOptions(), _none);
        await Command()
            .RunAsync(
                Options(from: OldId, to: NewId, apply: true, authors: true),
                _none
            );
        Result fixedUp = await verify.RunAsync(new VerifyOptions(), _none);

        Assert.True(dangling.IsFailure);
        Assert.True(fixedUp.IsSuccess);
    }

    [Fact]
    public async Task AnUnknownVesselIsNotFoundAndWithoutStoredDocumentsItRefuses()
    {
        Result unknown = await Command()
            .RunAsync(Options(vessel: "nope"), _none);
        Result without = await new ReassignPersonCommand(
            _audit,
            _console,
            TimeProvider.System
        ).RunAsync(Options(), _none);

        Assert.Equal(ErrorKind.NotFound, unknown.Error?.Kind);
        Assert.Equal(ErrorKind.Validation, without.Error?.Kind);
    }

    private ReassignPersonCommand MergeCommand(ILogbookDocuments documents) =>
        new(_audit, _console, new FixedTimeProvider(_run), documents);

    private static ReassignPersonOptions MergeOptions(
        bool apply = false,
        bool retire = false,
        string from = OldEmail,
        string to = NewEmail
    ) =>
        new(from, to)
        {
            Apply = apply,
            Merge = true,
            RetireFrom = retire,
        };

    private async Task GiveOldPersonAsync(
        string? key = null,
        string? alertEmail = null,
        bool listed = false
    )
    {
        StoredDocument stored = (
            await Documents.ReadAsync(
                Vessels.Nasha,
                CosmosDocumentMapping.PersonDocumentId(OldId),
                _none
            )
        )!;
        PersonRecord person = CosmosDocumentMapping.ToPerson(stored.Body) with
        {
            PushoverKey = key,
            AlertEmail = alertEmail,
        };
        Assert.Equal(
            DocumentStatus.Ok,
            (
                await Documents.ReplaceAsync(
                    Vessels.Nasha,
                    CosmosDocumentMapping.ToDocument(person),
                    stored.ETag,
                    _none
                )
            ).Status
        );
        if (listed)
        {
            string area = SettingDocuments.IdOf(
                SettingsCatalog
                    .All.Single(setting =>
                        setting.Key == SettingKeys.AlertRecipients
                    )
                    .Area
            );
            Result saved = await new CosmosSettingsStore(Documents).UpdateAsync(
                Vessels.Nasha,
                area,
                body =>
                {
                    body["values"] = new JsonObject
                    {
                        [SettingKeys.AlertRecipients] = new JsonArray(
                            OtherId,
                            OldId
                        ),
                    };
                    return Result.Success();
                },
                _none
            );
            Assert.True(saved.IsSuccess);
        }
    }

    private async Task SetListAsync(params string[] ids)
    {
        string area = SettingDocuments.IdOf(
            SettingsCatalog
                .All.Single(setting =>
                    setting.Key == SettingKeys.AlertRecipients
                )
                .Area
        );
        Result saved = await new CosmosSettingsStore(Documents).UpdateAsync(
            Vessels.Nasha,
            area,
            body =>
            {
                body["values"] = new JsonObject
                {
                    [SettingKeys.AlertRecipients] = new JsonArray([
                        .. ids.Select(id => (JsonNode?)JsonValue.Create(id)),
                    ]),
                };
                return Result.Success();
            },
            _none
        );
        Assert.True(saved.IsSuccess);
    }

    [Theory]
    [InlineData(true, false, false, "alarm recipients list")]
    [InlineData(false, true, false, "Pushover key")]
    [InlineData(false, false, true, "alert email")]
    public async Task AMergeIsRefusedNamingWhatWouldBeLostAndChangesNothingDryRunOrApply(
        bool listed,
        bool key,
        bool email,
        string named
    )
    {
        await SeedAsync();
        await GiveOldPersonAsync(
            key ? "uAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" : null,
            email ? "old.alerts@example.invalid" : null,
            listed
        );
        string before = await SnapshotAsync();

        Result dry = await Command().RunAsync(MergeOptions(), _none);
        Result applied = await Command()
            .RunAsync(MergeOptions(apply: true), _none);

        Assert.Equal(ErrorKind.Validation, dry.Error?.Kind);
        Assert.Contains(named, dry.Error!.Message, StringComparison.Ordinal);
        Assert.Equal(dry.Error.Message, applied.Error?.Message);
        Assert.DoesNotContain(
            "uAAAA",
            dry.Error.Message,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            "old.alerts",
            dry.Error.Message,
            StringComparison.Ordinal
        );
        Assert.Equal(before, await SnapshotAsync());
        Assert.NotNull(
            await Documents.ReadAsync(
                Vessels.Nasha,
                CosmosDocumentMapping.PersonDocumentId(OldId),
                _none
            )
        );
        Assert.Empty(_audit.Entries);
    }

    [Theory]
    [InlineData(true, false, false, "alarm recipients list")]
    [InlineData(false, true, false, "Pushover key")]
    [InlineData(false, false, true, "alert email")]
    public async Task RetireFromIsRefusedNamingWhatWouldBeLostAndChangesNothingDryRunOrApply(
        bool listed,
        bool key,
        bool email,
        string named
    )
    {
        await SeedAsync();
        await GiveOldPersonAsync(
            key ? "uAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" : null,
            email ? "old.alerts@example.invalid" : null,
            listed
        );
        string before = await SnapshotAsync();

        Result dry = await Command()
            .RunAsync(Options(authors: true, retire: true), _none);
        Result applied = await Command()
            .RunAsync(Options(apply: true, authors: true, retire: true), _none);

        Assert.Equal(ErrorKind.Validation, dry.Error?.Kind);
        Assert.Contains(named, dry.Error!.Message, StringComparison.Ordinal);
        Assert.Contains("retire", dry.Error.Message, StringComparison.Ordinal);
        Assert.Equal(dry.Error.Message, applied.Error?.Message);
        Assert.DoesNotContain(
            "uAAAA",
            dry.Error.Message,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            "old.alerts",
            dry.Error.Message,
            StringComparison.Ordinal
        );
        Assert.Equal(before, await SnapshotAsync());
        Assert.NotNull(
            await Documents.ReadAsync(
                Vessels.Nasha,
                CosmosDocumentMapping.PersonDocumentId(OldId),
                _none
            )
        );
        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task RetireFromStillDeletesAPersonWithNoAlarmListEntryKeyOrEmailEvenWhenOthersAreListed()
    {
        await SeedAsync();
        await SetListAsync(OtherId);

        Result applied = await Command()
            .RunAsync(Options(apply: true, authors: true, retire: true), _none);

        Assert.True(applied.IsSuccess, applied.Error?.Message);
        Assert.Null(
            await Documents.ReadAsync(
                Vessels.Nasha,
                CosmosDocumentMapping.PersonDocumentId(OldId),
                _none
            )
        );
    }

    [Fact]
    public async Task RetireFromRechecksTheAlarmListAfterTheWritesAndBeforeTheDeleteAndKeepsThePerson()
    {
        await SeedAsync();
        HookDocuments late = new(Documents);
        late.AfterFirstReplace = () => SetListAsync(OtherId, OldId);

        Result result = await MergeCommand(late)
            .RunAsync(Options(apply: true, authors: true, retire: true), _none);

        Assert.Equal(ErrorKind.Conflict, result.Error?.Kind);
        Assert.Contains(
            "alarm recipients list",
            result.Error?.Message,
            StringComparison.Ordinal
        );
        Assert.NotNull(
            await Documents.ReadAsync(
                Vessels.Nasha,
                CosmosDocumentMapping.PersonDocumentId(OldId),
                _none
            )
        );
        Assert.DoesNotContain(_audit.Entries, entry =>
            entry.Action == AuditActions.PersonRetire
        );
    }

    [Fact]
    public async Task AMergeRechecksTheAlarmListAfterTheWritesAndBeforeTheDeleteAndKeepsThePerson()
    {
        await SeedAsync();
        HookDocuments late = new(Documents);
        late.AfterFirstReplace = () => SetListAsync(OldId);

        Result result = await MergeCommand(late)
            .RunAsync(MergeOptions(apply: true), _none);

        Assert.Equal(ErrorKind.Conflict, result.Error?.Kind);
        Assert.NotNull(
            await Documents.ReadAsync(
                Vessels.Nasha,
                CosmosDocumentMapping.PersonDocumentId(OldId),
                _none
            )
        );
        Assert.DoesNotContain(_audit.Entries, entry =>
            entry.Action == AuditActions.PersonMerge
        );
    }

    [Fact]
    public async Task AMergeStillGoesAheadForAPersonWithNoAlarmListEntryKeyOrEmailEvenWhenOthersAreListed()
    {
        await SeedAsync();
        string area = SettingDocuments.IdOf(
            SettingsCatalog
                .All.Single(setting =>
                    setting.Key == SettingKeys.AlertRecipients
                )
                .Area
        );
        await new CosmosSettingsStore(Documents).UpdateAsync(
            Vessels.Nasha,
            area,
            body =>
            {
                body["values"] = new JsonObject
                {
                    [SettingKeys.AlertRecipients] = new JsonArray(OtherId),
                };
                return Result.Success();
            },
            _none
        );

        Result applied = await Command()
            .RunAsync(MergeOptions(apply: true), _none);

        Assert.True(applied.IsSuccess, applied.Error?.Message);
        Assert.Null(
            await Documents.ReadAsync(
                Vessels.Nasha,
                CosmosDocumentMapping.PersonDocumentId(OldId),
                _none
            )
        );
    }

    [Fact]
    public async Task MergeMovesAssignmentsAndAuthorsOnEveryVesselThenRemovesTheOldPerson()
    {
        (
            string P1,
            string P2,
            string TaskOld,
            string TaskOther,
            string NoteOld,
            string NoteOther
        ) seed = await SeedAsync();
        string simProject = await ProjectAsync(OldId, vessel: Vessels.Sim);
        string keeperBefore = (
            await Documents.ReadAsync(
                Vessels.Nasha,
                CosmosDocumentMapping.PersonDocumentId(NewId),
                _none
            )
        )!.Body.ToJsonString();

        Result result = await Command()
            .RunAsync(MergeOptions(apply: true), _none);

        Assert.True(result.IsSuccess);
        JsonObject p1 = await RawAsync(
            CosmosDocumentMapping.ProjectDocumentId(seed.P1)
        );
        Assert.Equal(
            (NewId, NewId, NewId),
            (
                (string?)p1["assignedTo"],
                Stamp(p1, "createdBy"),
                Stamp(p1, "updatedBy")
            )
        );
        Assert.Equal(
            NewId,
            Stamp(
                await RawAsync(
                    CosmosDocumentMapping.NoteDocumentId(seed.P1, seed.NoteOld)
                ),
                "createdBy"
            )
        );
        JsonObject sim = await RawAsync(
            CosmosDocumentMapping.ProjectDocumentId(simProject),
            Vessels.Sim
        );
        Assert.Equal(
            (NewId, NewId),
            ((string?)sim["assignedTo"], Stamp(sim, "createdBy"))
        );
        Assert.Equal(
            OtherId,
            (string?)
                (
                    await RawAsync(
                        CosmosDocumentMapping.ProjectDocumentId(seed.P2)
                    )
                )["assignedTo"]
        );
        Assert.Null(
            await Documents.ReadAsync(
                Vessels.Nasha,
                CosmosDocumentMapping.PersonDocumentId(OldId),
                _none
            )
        );
        Assert.Equal(
            keeperBefore,
            (
                await Documents.ReadAsync(
                    Vessels.Nasha,
                    CosmosDocumentMapping.PersonDocumentId(NewId),
                    _none
                )
            )!.Body.ToJsonString()
        );
        Assert.Contains(
            "Merged: the old person document was deleted",
            Output,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "will re-create this record; sign out of it first, or run this again",
            Output,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task MergeAuditsTheRemovalWithIdsOnlyAndNoNamesOrEmails()
    {
        await SeedAsync();

        await Command().RunAsync(MergeOptions(apply: true), _none);

        AuditEntry merged = Assert.Single(_audit.Entries, entry =>
            entry.Action == AuditActions.PersonMerge
        );
        Assert.Equal(OldId, merged.TargetId);
        Assert.Equal(["document"], merged.ChangedFields);
        Assert.DoesNotContain(_audit.Entries, entry =>
            entry.Action == AuditActions.PersonRetire
        );
        Assert.All(_audit.Entries, entry =>
        {
            Assert.DoesNotContain(
                "example.invalid",
                entry.ToString(),
                StringComparison.Ordinal
            );
            Assert.DoesNotContain(
                "Navin",
                entry.ToString(),
                StringComparison.Ordinal
            );
        });
    }

    [Fact]
    public async Task MergeDryRunChangesNothingAndSaysTheOldRecordWouldBeRemoved()
    {
        await SeedAsync();
        await ProjectAsync(OldId, vessel: Vessels.Sim);
        string before = await SnapshotAsync();

        Result result = await Command().RunAsync(MergeOptions(), _none);

        Assert.True(result.IsSuccess);
        Assert.Equal(before, await SnapshotAsync());
        Assert.Empty(_audit.Entries);
        Assert.Contains(
            "--merge: the old person document would be deleted",
            Output,
            StringComparison.Ordinal
        );
        Assert.Contains("Authorship moved", Output, StringComparison.Ordinal);
        Assert.Contains(
            "Dry run: nothing was written",
            Output,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain("REFUSED", Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MergeWithRetireFromIsRejectedBeforeAnythingIsRead()
    {
        await SeedAsync();
        string before = await SnapshotAsync();

        Result result = await Command()
            .RunAsync(MergeOptions(apply: true, retire: true), _none);

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
        Assert.Contains(
            "--merge",
            result.Error?.Message,
            StringComparison.Ordinal
        );
        Assert.Equal(before, await SnapshotAsync());
        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task ARerunOfAMergeIsANoOpThatSucceedsAndRepeatsTheReminder()
    {
        await SeedAsync();
        await Command().RunAsync(MergeOptions(apply: true), _none);
        string snapshot = await SnapshotAsync();
        int audited = _audit.Entries.Count;

        Result again = await Command()
            .RunAsync(MergeOptions(apply: true, from: OldId, to: NewId), _none);

        Assert.True(again.IsSuccess);
        Assert.Equal(snapshot, await SnapshotAsync());
        Assert.Equal(audited, _audit.Entries.Count);
        Assert.Contains(
            "Merge: the old person document is already gone",
            Output,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "Applied: 0 document(s)",
            Output,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AMergeStopsBeforeWritingWhenAVesselCannotBeRead()
    {
        await SeedAsync();
        string before = await SnapshotAsync();
        HookDocuments unreadable = new(Documents)
        {
            FailQueryFor = Vessels.Sim,
        };

        Result result = await MergeCommand(unreadable)
            .RunAsync(MergeOptions(apply: true), _none);

        Assert.Equal(ErrorKind.Conflict, result.Error?.Kind);
        Assert.Contains(
            Vessels.Sim,
            result.Error?.Message,
            StringComparison.Ordinal
        );
        Assert.Equal(before, await SnapshotAsync());
        Assert.Empty(_audit.Entries);
        Assert.NotNull(
            await Documents.ReadAsync(
                Vessels.Nasha,
                CosmosDocumentMapping.PersonDocumentId(OldId),
                _none
            )
        );
    }

    [Fact]
    public async Task AMergeKeepsTheOldRecordWhenAReferenceAppearsAfterThePlanWasMade()
    {
        await SeedAsync();
        HookDocuments late = new(Documents);
        late.AfterFirstReplace = async () =>
            await ProjectAsync(OldId, vessel: Vessels.Sim);

        Result result = await MergeCommand(late)
            .RunAsync(MergeOptions(apply: true), _none);

        Assert.Equal(ErrorKind.Conflict, result.Error?.Kind);
        Assert.Contains(
            "3 reference(s)",
            result.Error?.Message,
            StringComparison.Ordinal
        );
        Assert.NotNull(
            await Documents.ReadAsync(
                Vessels.Nasha,
                CosmosDocumentMapping.PersonDocumentId(OldId),
                _none
            )
        );
        Assert.DoesNotContain(_audit.Entries, entry =>
            entry.Action == AuditActions.PersonMerge
        );
    }

    private sealed class HookDocuments(ILogbookDocuments inner)
        : ILogbookDocuments
    {
        private bool _fired;

        public string? FailQueryFor { get; set; }

        public Func<Task>? AfterFirstReplace { get; set; }

        public Task<StoredDocument?> ReadAsync(
            string vesselId,
            string id,
            CancellationToken cancellationToken
        ) => inner.ReadAsync(vesselId, id, cancellationToken);

        public Task<DocumentWrite> CreateAsync(
            string vesselId,
            JsonObject document,
            CancellationToken cancellationToken
        ) => inner.CreateAsync(vesselId, document, cancellationToken);

        public async Task<DocumentWrite> ReplaceAsync(
            string vesselId,
            JsonObject document,
            string ifMatch,
            CancellationToken cancellationToken
        )
        {
            DocumentWrite written = await inner.ReplaceAsync(
                vesselId,
                document,
                ifMatch,
                cancellationToken
            );
            if (!_fired && AfterFirstReplace is not null)
            {
                _fired = true;
                await AfterFirstReplace();
            }

            return written;
        }

        public Task<DocumentWrite> DeleteAsync(
            string vesselId,
            string id,
            string? ifMatch,
            CancellationToken cancellationToken
        ) => inner.DeleteAsync(vesselId, id, ifMatch, cancellationToken);

        public Task<BatchWrite> ReplaceAndCreateAsync(
            string vesselId,
            JsonObject replacement,
            string ifMatch,
            IReadOnlyList<JsonObject> creations,
            CancellationToken cancellationToken
        ) =>
            inner.ReplaceAndCreateAsync(
                vesselId,
                replacement,
                ifMatch,
                creations,
                cancellationToken
            );

        public Task<DocumentWrite> DeleteBatchAsync(
            string vesselId,
            IReadOnlyList<string> ids,
            CancellationToken cancellationToken
        ) => inner.DeleteBatchAsync(vesselId, ids, cancellationToken);

        public Task<IReadOnlyList<StoredDocument>> QueryAsync(
            string vesselId,
            LogbookQuery query,
            CancellationToken cancellationToken
        ) =>
            vesselId == FailQueryFor
                ? throw new InvalidOperationException("unreadable")
                : inner.QueryAsync(vesselId, query, cancellationToken);

        public Task<int> CountAsync(
            string vesselId,
            LogbookQuery query,
            CancellationToken cancellationToken
        ) => inner.CountAsync(vesselId, query, cancellationToken);
    }
}

public sealed class ReassignPersonFakeFacts : ReassignPersonContract
{
    internal override ILogbookDocuments CreateDocuments() =>
        new FakeLogbookDocuments();
}

public sealed class ReassignPersonSqliteFacts
    : ReassignPersonContract,
        IDisposable
{
    private readonly TempSqliteFile _file = new();

    internal override ILogbookDocuments CreateDocuments() =>
        new SqliteLogbookDocuments(_file.NewDatabase(), TimeProvider.System);

    public void Dispose() => _file.Dispose();
}
