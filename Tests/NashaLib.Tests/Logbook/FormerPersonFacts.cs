/*
 * Module Name
 *
 *      FormerPersonFacts.cs
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 3
 *
 * Abstract
 *
 *      A person who leaves keeps their name on everything they did. Retiring
 *      marks LeftAt, the picker and assignment checks honour it, a sign-in
 *      clears it, and --erase blanks name and email but never ids or history.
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
using NashaLib.Common;
using NashaLib.Logbook;
using NashaLib.People;
using Xunit;
using F = NashaLib.Tests.LogbookApiFixture;

namespace NashaLib.Tests;

public class FormerPersonApiFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static readonly JsonSerializerOptions _web = new(
        JsonSerializerDefaults.Web
    );

    private const string ShannonEmail = "shannon.private@example.com";

    private static void Retire(F fixture, Guid objectId)
    {
        int index = fixture.Directory.People.FindIndex(person =>
            person.ObjectId.Equals(
                objectId.ToString("D"),
                StringComparison.OrdinalIgnoreCase
            )
        );
        fixture.Directory.People[index] = fixture.Directory.People[index] with
        {
            Email = ShannonEmail,
            LeftAt = F.Now.AddDays(-1),
        };
    }

    [Fact]
    public async Task NamesSurviveWhenNothingTouchesThePeopleList()
    {
        // An Entra removal never reaches the people list, so the records stay
        // and every name still resolves.
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();

        ProjectDetailResponse detail = (
            await fixture.Api.GetProjectAsync(F.Owner, seed.ProjectRef, None)
        ).Value;

        Assert.Equal("Shannon", Assert.Single(detail.Tasks).AssignedToName);
        Assert.Equal("Navin", Assert.Single(detail.LatestNotes).AuthorName);
        Assert.Null(detail.Tasks[0].AssignedToFormer);
        Assert.Null(detail.LatestNotes[0].AuthorFormer);
    }

    [Fact]
    public async Task AFormerPersonKeepsTheirNameIsFlaggedAndNeverSendsAnEmail()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        Retire(fixture, F.EditorId);
        Retire(fixture, F.OwnerId);

        ProjectDetailResponse detail = (
            await fixture.Api.GetProjectAsync(F.Owner, seed.ProjectRef, None)
        ).Value;
        ProjectListResponse list = (
            await fixture.Api.ListProjectsAsync(
                F.Owner,
                new ListProjectsQuery(Vessels.Nasha),
                None
            )
        ).Value;
        LogbookSettingsResponse settings = (
            await fixture.Api.GetSettingsAsync(F.Owner, Vessels.Nasha, None)
        ).Value;

        Assert.Equal(
            ("Shannon", true),
            (detail.Tasks[0].AssignedToName, detail.Tasks[0].AssignedToFormer)
        );
        Assert.Equal(
            ("Navin", true),
            (
                detail.LatestNotes[0].AuthorName,
                detail.LatestNotes[0].AuthorFormer
            )
        );
        ProjectTaskSummaryResponse summary = list.AllItems()
            .SelectMany(item => item.Tasks)
            .Single();
        Assert.Equal(
            ("Shannon", true),
            (summary.AssignedToName, summary.AssignedToFormer)
        );
        string everything = JsonSerializer.Serialize(
            new object[] { detail, list, settings },
            _web
        );
        Assert.DoesNotContain(
            ShannonEmail,
            everything,
            StringComparison.OrdinalIgnoreCase
        );
        Assert.DoesNotContain(
            ShannonEmail,
            string.Join(
                '\n',
                fixture
                    .Logger.Collector.GetSnapshot()
                    .Select(record => record.Message)
            ),
            StringComparison.OrdinalIgnoreCase
        );
        Assert.DoesNotContain(
            F.EditorId.ToString("D"),
            everything,
            StringComparison.OrdinalIgnoreCase
        );
    }

    [Fact]
    public async Task ThePickerLeavesOutFormerPeopleButKeepsEveryoneElse()
    {
        F fixture = new();
        Retire(fixture, F.EditorId);

        LogbookSettingsResponse settings = (
            await fixture.Api.GetSettingsAsync(F.Owner, Vessels.Nasha, None)
        ).Value;

        Assert.DoesNotContain(settings.Assignees, person =>
            person.Name == "Shannon"
        );
        Assert.Equal(
            ["Alex Crew", "Navin"],
            settings.Assignees.Select(person => person.Name).Order()
        );
    }

    [Fact]
    public async Task AssigningATaskOrProjectToAFormerPersonIsRefused()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        ProjectTaskResponse task = (
            await fixture.Api.CreateTaskAsync(
                F.Owner,
                new CreateTaskCommand(seed.ProjectRef, F.TaskRequest()),
                None
            )
        ).Value;
        Retire(fixture, F.EditorId);
        string former = F.KeyOf(F.EditorId);
        int before = fixture.Audit.Entries.Count;

        Result<ProjectTaskResponse> created = await fixture.Api.CreateTaskAsync(
            F.Owner,
            new CreateTaskCommand(seed.ProjectRef, F.TaskRequest(former)),
            None
        );
        Result<ProjectTaskResponse> changed = await fixture.Api.UpdateTaskAsync(
            F.Owner,
            new UpdateTaskCommand(
                new TaskRef(Vessels.Nasha, seed.ProjectRef.ProjectId, task.Id),
                F.TaskRequest(former),
                task.Etag
            ),
            None
        );
        Result<ProjectResponse> project = await fixture.Api.CreateProjectAsync(
            F.Owner,
            new CreateProjectCommand(
                Vessels.Nasha,
                F.ProjectRequest() with
                {
                    AssignedTo = former,
                }
            ),
            None
        );
        // The task write above moved the project's ETag on.
        string projectEtag = (
            await fixture.Store.GetProjectAsync(
                Vessels.Nasha,
                seed.ProjectRef.ProjectId,
                None
            )
        )
            .Value
            .ETag;
        Result<ProjectResponse> projectChange =
            await fixture.Api.UpdateProjectAsync(
                F.Owner,
                new UpdateProjectCommand(
                    seed.ProjectRef,
                    F.ProjectRequest() with
                    {
                        AssignedTo = former,
                    },
                    projectEtag
                ),
                None
            );

        foreach (
            Error? refused in new[]
            {
                created.Error,
                changed.Error,
                project.Error,
                projectChange.Error,
            }
        )
        {
            Assert.Equal(ErrorKind.Validation, refused?.Kind);
            Assert.Equal(["assignedTo"], refused?.FieldErrors?.Keys);
            Assert.Contains(
                "has left",
                refused!.FieldErrors!["assignedTo"][0],
                StringComparison.Ordinal
            );
        }

        Assert.Equal(before, fixture.Audit.Entries.Count);
    }

    [Fact]
    public async Task EditingOtherFieldsOfItemsAlreadyAssignedToAFormerPersonStillWorks()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        string former = F.KeyOf(F.EditorId);
        ProjectResponse project = (
            await fixture.Api.CreateProjectAsync(
                F.Owner,
                new CreateProjectCommand(
                    Vessels.Nasha,
                    F.ProjectRequest() with
                    {
                        AssignedTo = former,
                    }
                ),
                None
            )
        ).Value;
        Retire(fixture, F.EditorId);

        Result<ProjectTaskResponse> renamedTask =
            await fixture.Api.UpdateTaskAsync(
                F.Owner,
                new UpdateTaskCommand(
                    seed.TaskRef,
                    F.TaskRequest(former) with
                    {
                        Name = "Book the rigger again",
                    },
                    seed.Task.ETag
                ),
                None
            );
        Result<ProjectResponse> retitled = await fixture.Api.UpdateProjectAsync(
            F.Owner,
            new UpdateProjectCommand(
                new ProjectRef(Vessels.Nasha, project.Id),
                F.ProjectRequest(null) with
                {
                    Title = "New title",
                    AssignedTo = former,
                },
                project.Etag
            ),
            None
        );

        Assert.True(renamedTask.IsSuccess, renamedTask.Error?.Message);
        Assert.Equal(
            (former, "Shannon", true),
            (
                renamedTask.Value.AssignedTo,
                renamedTask.Value.AssignedToName,
                renamedTask.Value.AssignedToFormer
            )
        );
        Assert.True(retitled.IsSuccess, retitled.Error?.Message);
        Assert.Equal(
            (former, "New title", true),
            (
                retitled.Value.AssignedTo,
                retitled.Value.Title,
                retitled.Value.AssignedToFormer
            )
        );
    }

    [Fact]
    public async Task AFormerAssigneeCanBeReplacedByACurrentPerson()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        Retire(fixture, F.EditorId);

        Result<ProjectTaskResponse> moved = await fixture.Api.UpdateTaskAsync(
            F.Owner,
            new UpdateTaskCommand(
                seed.TaskRef,
                F.TaskRequest(F.KeyOf(F.CrewId)),
                seed.Task.ETag
            ),
            None
        );

        Assert.True(moved.IsSuccess, moved.Error?.Message);
        Assert.Equal(
            ("Alex Crew", null),
            (moved.Value.AssignedToName, moved.Value.AssignedToFormer)
        );
    }

    [Fact]
    public void ARecordWithoutLeftAtReadsAsNotLeftAndASignInClearsIt()
    {
        PersonSignIn signIn = new(
            F.CrewId.ToString("D"),
            "Alex Crew",
            "alex@example.com",
            ["crew"]
        );
        PersonRecord record = PersonRecord.From(signIn, F.Now);
        PersonRecord left = record with { LeftAt = F.Now.AddDays(-3) };

        Assert.Null(record.LeftAt);
        Assert.True(left.NeedsWrite(PersonRecord.From(signIn, F.Now)));
        Assert.False(record.NeedsWrite(PersonRecord.From(signIn, F.Now)));
        Assert.NotNull(left.ToPerson().LeftAt);
    }

    [Fact]
    public async Task ASignInOnTheInMemoryStoreClearsLeftAt()
    {
        InMemoryPeopleStore store = new(new FixedTimeProvider(F.Now));
        PersonSignIn signIn = new(
            F.CrewId.ToString("D"),
            "Alex Crew",
            "alex@example.com",
            ["crew"]
        );
        await store.RecordAsync(signIn, None);
        store.Put(
            PersonRecord.From(signIn, F.Now) with
            {
                LeftAt = F.Now.AddDays(-1),
            }
        );
        Assert.NotNull(Assert.Single(await store.ListAsync(None)).LeftAt);

        SignInRecording recording = await store.RecordAsync(signIn, None);

        Assert.Equal(SignInRecording.Updated, recording);
        Assert.Null(Assert.Single(await store.ListAsync(None)).LeftAt);
    }
}

// The verbs and the people store over the raw documents, on the fake and on
// Sqlite.
public abstract class FormerPersonCommandContract
{
    private static readonly CancellationToken _none = CancellationToken.None;

    private static readonly DateTimeOffset _joined = new(
        2026,
        6,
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

    private const string AlexId = "cccccccc-0000-4000-8000-000000000001";

    private const string AlexEmail = "alex.crew@example.com";

    private const string SamId = "cccccccc-0000-4000-8000-000000000002";

    private readonly InMemoryAuditLog _audit = new();

    private ILogbookDocuments? _documents;

    internal abstract ILogbookDocuments CreateDocuments();

    private ILogbookDocuments Documents => _documents ??= CreateDocuments();

    private CosmosPeopleStore People =>
        new(Documents, new FixedTimeProvider(_run));

    private CosmosLogbookStore Store => new(Documents, TimeProvider.System);

    private static string Short(string id) =>
        id[..LogbookPeopleCommand.ShortIdLength];

    private RetirePersonCommand Retire(FakeConsole console) =>
        new(_audit, console, new FixedTimeProvider(_run), Documents);

    private static FakeConsole Quiet() => new(isInputInteractive: false);

    private async Task SignInAsync(
        string id,
        string name,
        string email,
        string role = "crew"
    ) =>
        await People.RecordAsync(
            new PersonSignIn(id, name, email, [role]),
            _none
        );

    // Alex and Sam, and on both vessels a project and task assigned to Alex and
    // a note Alex wrote.
    private async Task SeedAsync()
    {
        await SignInAsync(AlexId, "Alex Crew", AlexEmail);
        await SignInAsync(
            SamId,
            "Sam Shore",
            "sam@example.com",
            "shorecontact"
        );
        foreach (string? vesselId in new[] { Vessels.Nasha, Vessels.Sim })
        {
            AuditStamp stamp = new(AlexId, _joined, AlexId, _joined);
            Project project = new(
                LogbookIds.NewId(),
                vesselId,
                "Rigging",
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
                AssignedTo = AlexId,
            };
            Assert.True(
                (await Store.CreateProjectAsync(project, _none)).IsSuccess
            );
            ProjectTask task = new(
                LogbookIds.NewId(),
                vesselId,
                project.Id,
                "Splice",
                ProjectTaskStatus.ToDo,
                null,
                AlexId,
                null,
                stamp
            );
            Assert.True((await Store.CreateTaskAsync(task, _none)).IsSuccess);
            ProjectNote note = new(
                LogbookIds.NewId(),
                vesselId,
                project.Id,
                "Spliced.",
                _joined,
                [],
                Role.Crew,
                stamp
            );
            Assert.True((await Store.CreateNoteAsync(note, _none)).IsSuccess);
        }
    }

    private async Task<string> SnapshotAsync(string vesselId) =>
        string.Join(
            '\n',
            (
                await Documents.QueryAsync(
                    vesselId,
                    new LogbookQuery(LogbookQueryKind.All),
                    _none
                )
            ).Select(document => document.Body.ToJsonString())
        );

    private async Task<PersonRecord> AlexAsync() =>
        CosmosDocumentMapping.ToPerson(
            (
                await Documents.ReadAsync(
                    Vessels.Nasha,
                    CosmosDocumentMapping.PersonDocumentId(AlexId),
                    _none
                )
            )!.Body
        );

    [Fact]
    public async Task ADryRunWritesNothingAndShowsTheEmailInFullButNotTheId()
    {
        await SeedAsync();
        string before = await SnapshotAsync(Vessels.Nasha);
        FakeConsole console = Quiet();

        Result result = await Retire(console)
            .RunAsync(new RetirePersonOptions(AlexEmail), _none);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(before, await SnapshotAsync(Vessels.Nasha));
        Assert.Empty(_audit.Entries);
        string output = console.OutWriter.ToString();
        Assert.Contains(AlexEmail, output, StringComparison.Ordinal);
        Assert.Contains(Short(AlexId), output, StringComparison.Ordinal);
        Assert.DoesNotContain(AlexId, output, StringComparison.Ordinal);
        Assert.Contains(
            "1 projects, 1 tasks and 1 notes",
            output,
            StringComparison.Ordinal
        );
        Assert.Contains("Dry run", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RetiringSetsLeftAtAndChangesNoAssignmentOrAuthorship()
    {
        await SeedAsync();
        List<string> work = (
            await Documents.QueryAsync(
                Vessels.Nasha,
                new LogbookQuery(LogbookQueryKind.All),
                _none
            )
        )
            .Where(document =>
                (string?)document.Body["type"]
                != CosmosDocumentMapping.PersonType
            )
            .Select(document => document.Body.ToJsonString())
            .Order()
            .ToList();
        string otherVessel = await SnapshotAsync(Vessels.Sim);
        FakeConsole console = Quiet();
        DateTimeOffset leftAt = _run.AddDays(-5);

        Result result = await Retire(console)
            .RunAsync(
                new RetirePersonOptions(AlexId)
                {
                    Apply = true,
                    LeftAt = leftAt,
                },
                _none
            );

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(leftAt, (await AlexAsync()).LeftAt);
        Assert.Null(
            CosmosDocumentMapping
                .ToPerson(
                    (
                        await Documents.ReadAsync(
                            Vessels.Nasha,
                            CosmosDocumentMapping.PersonDocumentId(SamId),
                            _none
                        )
                    )!.Body
                )
                .LeftAt
        );
        List<string> after = (
            await Documents.QueryAsync(
                Vessels.Nasha,
                new LogbookQuery(LogbookQueryKind.All),
                _none
            )
        )
            .Where(document =>
                (string?)document.Body["type"]
                != CosmosDocumentMapping.PersonType
            )
            .Select(document => document.Body.ToJsonString())
            .Order()
            .ToList();
        Assert.Equal(work, after);
        Assert.Equal(otherVessel, await SnapshotAsync(Vessels.Sim));
        AuditEntry entry = Assert.Single(_audit.Entries);
        Assert.True(IdentityKey.TryParse(AlexId, out IdentityKey? id));
        Assert.Equal(
            (AuditActions.PersonRetire, PersonKeys.For(id)),
            (entry.Action, entry.TargetId)
        );
        Assert.Equal(["leftAt"], entry.ChangedFields);
        string logged =
            JsonSerializer.Serialize(entry)
            + console.OutWriter
            + console.ErrorWriter;
        Assert.DoesNotContain(AlexId, logged, StringComparison.Ordinal);
        Assert.DoesNotContain(
            AlexEmail,
            JsonSerializer.Serialize(entry),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ARerunIsANoOp()
    {
        await SeedAsync();
        await Retire(Quiet())
            .RunAsync(
                new RetirePersonOptions(AlexEmail) { Apply = true },
                _none
            );
        string before = await SnapshotAsync(Vessels.Nasha);
        FakeConsole console = Quiet();

        Result again = await Retire(console)
            .RunAsync(
                new RetirePersonOptions(AlexEmail)
                {
                    Apply = true,
                    LeftAt = _run.AddDays(-30),
                },
                _none
            );

        Assert.True(again.IsSuccess);
        Assert.Equal(before, await SnapshotAsync(Vessels.Nasha));
        Assert.Single(_audit.Entries);
        Assert.Contains(
            "Nothing to do",
            console.OutWriter.ToString(),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ASignInAfterRetiringClearsLeftAt()
    {
        await SeedAsync();
        await Retire(Quiet())
            .RunAsync(
                new RetirePersonOptions(AlexEmail) { Apply = true },
                _none
            );
        Assert.NotNull((await AlexAsync()).LeftAt);

        SignInRecording recording = await People.RecordAsync(
            new PersonSignIn(AlexId, "Alex Crew", AlexEmail, ["crew"]),
            _none
        );

        Assert.Equal(SignInRecording.Updated, recording);
        Assert.Null((await AlexAsync()).LeftAt);
    }

    [Fact]
    public async Task AnOldDocumentWithoutLeftAtReadsAsNotLeft()
    {
        await SeedAsync();
        StoredDocument raw = (
            await Documents.ReadAsync(
                Vessels.Nasha,
                CosmosDocumentMapping.PersonDocumentId(AlexId),
                _none
            )
        )!;
        raw.Body.Remove("leftAt");
        await Documents.ReplaceAsync(Vessels.Nasha, raw.Body, raw.ETag, _none);

        Assert.Null((await AlexAsync()).LeftAt);
        Assert.All(await People.ListAsync(_none), person =>
            Assert.Null(person.LeftAt)
        );
    }

    [Fact]
    public async Task ErasingNeedsTheTypedWordAndKeepsIdAssignmentsAuthorshipAndLeftAt()
    {
        await SeedAsync();
        List<string> work = (
            await Documents.QueryAsync(
                Vessels.Nasha,
                new LogbookQuery(LogbookQueryKind.All),
                _none
            )
        )
            .Where(document =>
                (string?)document.Body["type"]
                != CosmosDocumentMapping.PersonType
            )
            .Select(document => document.Body.ToJsonString())
            .Order()
            .ToList();
        FakeConsole dryConsole = Quiet();
        await Retire(dryConsole)
            .RunAsync(
                new RetirePersonOptions(AlexEmail) { Erase = true },
                _none
            );
        Assert.Contains(
            "can't be undone",
            dryConsole.OutWriter.ToString(),
            StringComparison.Ordinal
        );
        Assert.Null((await AlexAsync()).LeftAt);

        Result wrong = await Retire(new FakeConsole(true, "yes"))
            .RunAsync(
                new RetirePersonOptions(AlexEmail)
                {
                    Erase = true,
                    Apply = true,
                },
                _none
            );
        Result piped = await Retire(Quiet())
            .RunAsync(
                new RetirePersonOptions(AlexEmail)
                {
                    Erase = true,
                    Apply = true,
                },
                _none
            );
        Assert.Equal(
            (ErrorKind.Forbidden, ErrorKind.Forbidden),
            (wrong.Error?.Kind, piped.Error?.Kind)
        );
        Assert.Null((await AlexAsync()).LeftAt);
        Assert.Empty(_audit.Entries);

        FakeConsole typed = new(true, $"erase {Short(AlexId)}");
        Result erased = await Retire(typed)
            .RunAsync(
                new RetirePersonOptions(AlexEmail)
                {
                    Erase = true,
                    Apply = true,
                },
                _none
            );

        Assert.True(erased.IsSuccess, erased.Error?.Message);
        PersonRecord alex = await AlexAsync();
        Assert.Equal(
            (AlexId, PersonNames.ErasedName, null),
            (alex.Id, alex.DisplayName, alex.Email)
        );
        Assert.NotNull(alex.LeftAt);
        string raw = (
            await Documents.ReadAsync(
                Vessels.Nasha,
                CosmosDocumentMapping.PersonDocumentId(AlexId),
                _none
            )
        )!.Body.ToJsonString();
        Assert.DoesNotContain("alex.crew", raw, StringComparison.Ordinal);
        Assert.Equal(
            work,
            (
                await Documents.QueryAsync(
                    Vessels.Nasha,
                    new LogbookQuery(LogbookQueryKind.All),
                    _none
                )
            )
                .Where(document =>
                    (string?)document.Body["type"]
                    != CosmosDocumentMapping.PersonType
                )
                .Select(document => document.Body.ToJsonString())
                .Order()
                .ToList()
        );
        Assert.Equal(
            ["leftAt", "displayName", "email"],
            Assert.Single(_audit.Entries).ChangedFields
        );

        // A rerun by id finds it already erased; by the old email there is no
        // record left to find.
        Result again = await Retire(new FakeConsole(true))
            .RunAsync(
                new RetirePersonOptions(AlexId) { Erase = true, Apply = true },
                _none
            );
        Result byEmail = await Retire(Quiet())
            .RunAsync(new RetirePersonOptions(AlexEmail), _none);
        Assert.True(again.IsSuccess);
        Assert.Single(_audit.Entries);
        Assert.Equal(ErrorKind.NotFound, byEmail.Error?.Kind);
    }

    [Fact]
    public async Task ErasingAlsoClearsThePushoverKeyTheAlertEmailAndAPendingSubscribeButARetireAloneKeepsThem()
    {
        await SeedAsync();
        StoredDocument stored = (
            await Documents.ReadAsync(
                Vessels.Nasha,
                CosmosDocumentMapping.PersonDocumentId(AlexId),
                _none
            )
        )!;
        PersonRecord withChannels = CosmosDocumentMapping.ToPerson(
            stored.Body
        ) with
        {
            PushoverKey = "uAAAAAAAAAAAAAAAAAAAAAAAAAAAAA",
            PushoverSubscribedAt = _joined,
            AlertEmail = "alex.alerts@example.invalid",
            PendingPushover = new PendingPushoverAttempt(
                "hashvalue",
                _run.AddMinutes(10),
                PendingPushoverKind.Subscribe
            ),
        };
        DocumentWrite put = await Documents.ReplaceAsync(
            Vessels.Nasha,
            CosmosDocumentMapping.ToDocument(withChannels),
            stored.ETag,
            _none
        );
        Assert.Equal(DocumentStatus.Ok, put.Status);

        await Retire(Quiet())
            .RunAsync(
                new RetirePersonOptions(AlexEmail) { Apply = true },
                _none
            );
        PersonRecord retired = await AlexAsync();
        Assert.Equal(
            ("uAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", "alex.alerts@example.invalid"),
            (retired.PushoverKey, retired.AlertEmail)
        );

        Result erased = await Retire(
                new FakeConsole(true, $"erase {Short(AlexId)}")
            )
            .RunAsync(
                new RetirePersonOptions(AlexEmail)
                {
                    Erase = true,
                    Apply = true,
                },
                _none
            );

        Assert.True(erased.IsSuccess, erased.Error?.Message);
        PersonRecord alex = await AlexAsync();
        Assert.Equal(
            (null, null, null, null),
            (
                alex.PushoverKey,
                alex.PushoverSubscribedAt,
                alex.AlertEmail,
                alex.PendingPushover
            )
        );
        string raw = (
            await Documents.ReadAsync(
                Vessels.Nasha,
                CosmosDocumentMapping.PersonDocumentId(AlexId),
                _none
            )
        )!.Body.ToJsonString();
        Assert.DoesNotContain("uAAAA", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("alex.alerts", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("hashvalue", raw, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ErasingAnAlreadyRetiredPersonOnlyErases()
    {
        await SeedAsync();
        await Retire(Quiet())
            .RunAsync(
                new RetirePersonOptions(AlexEmail)
                {
                    Apply = true,
                    LeftAt = _run.AddDays(-9),
                },
                _none
            );

        Result erased = await Retire(
                new FakeConsole(true, $"erase {Short(AlexId)}")
            )
            .RunAsync(
                new RetirePersonOptions(AlexEmail)
                {
                    Erase = true,
                    Apply = true,
                },
                _none
            );

        Assert.True(erased.IsSuccess);
        Assert.Equal(_run.AddDays(-9), (await AlexAsync()).LeftAt);
        Assert.Equal(["displayName", "email"], _audit.Entries[1].ChangedFields);
    }

    [Fact]
    public async Task ThePersonMustBeFoundUnambiguouslyAndTheDateNotInTheFuture()
    {
        await SeedAsync();
        await SignInAsync(
            "cccccccc-0000-4000-8000-000000000003",
            "Alex Again",
            AlexEmail
        );

        Result ambiguous = await Retire(Quiet())
            .RunAsync(new RetirePersonOptions(AlexEmail), _none);
        Result unknown = await Retire(Quiet())
            .RunAsync(new RetirePersonOptions("nobody@example.com"), _none);
        Result nonsense = await Retire(Quiet())
            .RunAsync(new RetirePersonOptions("not an email"), _none);
        Result future = await Retire(Quiet())
            .RunAsync(
                new RetirePersonOptions(AlexId) { LeftAt = _run.AddDays(1) },
                _none
            );
        Result noVessel = await Retire(Quiet())
            .RunAsync(
                new RetirePersonOptions(AlexId) { VesselId = "nope" },
                _none
            );
        Result noStore = await new RetirePersonCommand(
            _audit,
            Quiet(),
            TimeProvider.System
        ).RunAsync(new RetirePersonOptions(AlexId), _none);

        Assert.Equal(
            [
                ErrorKind.Conflict,
                ErrorKind.NotFound,
                ErrorKind.Validation,
                ErrorKind.Validation,
                ErrorKind.NotFound,
                ErrorKind.Validation,
            ],
            [
                ambiguous.Error!.Kind,
                unknown.Error!.Kind,
                nonsense.Error!.Kind,
                future.Error!.Kind,
                noVessel.Error!.Kind,
                noStore.Error!.Kind,
            ]
        );
        Assert.DoesNotContain(
            AlexEmail,
            ambiguous.Error.Message
                + unknown.Error.Message
                + nonsense.Error.Message,
            StringComparison.Ordinal
        );
        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task ThePeopleListShowsEmailsInFullAndNeverAFullId()
    {
        await SeedAsync();
        await Retire(Quiet())
            .RunAsync(
                new RetirePersonOptions(AlexEmail) { Apply = true },
                _none
            );
        FakeConsole console = Quiet();

        Result result = await new LogbookPeopleCommand(
            console,
            Documents
        ).RunAsync(new LogbookPeopleOptions(), _none);

        Assert.True(result.IsSuccess);
        string[] lines = console
            .OutWriter.ToString()
            .Split('\n', StringSplitOptions.RemoveEmptyEntries);
        string alex = Assert.Single(lines, line =>
            line.Contains("Alex Crew", StringComparison.Ordinal)
        );
        Assert.Contains(AlexEmail, alex, StringComparison.Ordinal);
        Assert.Contains(Short(AlexId), alex, StringComparison.Ordinal);
        Assert.Contains(
            "former since 2026-12-09",
            alex,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "projects 1, tasks 1, notes 1",
            alex,
            StringComparison.Ordinal
        );
        Assert.Contains("roles crew", alex, StringComparison.Ordinal);
        string sam = Assert.Single(lines, line =>
            line.Contains("Sam Shore", StringComparison.Ordinal)
        );
        Assert.Contains("current", sam, StringComparison.Ordinal);
        Assert.Contains(
            "projects 0, tasks 0, notes 0",
            sam,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            AlexId,
            console.OutWriter.ToString(),
            StringComparison.Ordinal
        );
        Assert.Single(_audit.Entries);
    }

    [Fact]
    public async Task PeopleCountsAreScopedToTheVesselAndTheVerbRefusesWithoutDocuments()
    {
        await SeedAsync();
        FakeConsole sim = Quiet();
        await new LogbookPeopleCommand(sim, Documents).RunAsync(
            new LogbookPeopleOptions { VesselId = Vessels.Sim },
            _none
        );
        Result without = await new LogbookPeopleCommand(Quiet()).RunAsync(
            new LogbookPeopleOptions(),
            _none
        );
        Result unknown = await new LogbookPeopleCommand(
            Quiet(),
            Documents
        ).RunAsync(new LogbookPeopleOptions { VesselId = "nope" }, _none);

        Assert.Contains(
            "vessel sim",
            sim.OutWriter.ToString(),
            StringComparison.Ordinal
        );
        Assert.Equal(
            (ErrorKind.Validation, ErrorKind.NotFound),
            (without.Error?.Kind, unknown.Error?.Kind)
        );
    }
}

public sealed class FormerPersonFakeFacts : FormerPersonCommandContract
{
    internal override ILogbookDocuments CreateDocuments() =>
        new FakeLogbookDocuments();
}

public sealed class FormerPersonSqliteFacts
    : FormerPersonCommandContract,
        IDisposable
{
    private readonly TempSqliteFile _file = new();

    internal override ILogbookDocuments CreateDocuments() =>
        new SqliteLogbookDocuments(_file.NewDatabase(), TimeProvider.System);

    public void Dispose() => _file.Dispose();
}
