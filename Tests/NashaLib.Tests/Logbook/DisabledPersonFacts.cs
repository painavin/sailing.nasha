/*
 * Module Name
 *
 *      DisabledPersonFacts.cs
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 3
 *
 * Abstract
 *
 *      A person whose account is disabled keeps their name on everything they
 *      did. Disabling marks DisabledAt, the picker and assignment checks
 *      honour it, enabling or a sign-in clears it, and no id or history moves.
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

public class DisabledPersonApiFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static readonly JsonSerializerOptions _web = new(
        JsonSerializerDefaults.Web
    );

    private const string ShannonEmail = "shannon.private@example.com";

    private static void Disable(F fixture, Guid objectId)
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
            DisabledAt = F.Now.AddDays(-1),
        };
    }

    [Fact]
    public async Task ADisabledPersonKeepsTheirNameAndNeverSendsAnEmail()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        Disable(fixture, F.EditorId);
        Disable(fixture, F.OwnerId);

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

        Assert.Equal("Shannon", detail.Tasks[0].AssignedToName);
        Assert.Equal("Navin", detail.LatestNotes[0].AuthorName);
        ProjectTaskSummaryResponse summary = list.AllItems()
            .SelectMany(item => item.Tasks)
            .Single();
        Assert.Equal("Shannon", summary.AssignedToName);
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
    public async Task ThePickerLeavesOutDisabledPeopleButKeepsEveryoneElse()
    {
        F fixture = new();
        Disable(fixture, F.EditorId);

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
    public async Task AssigningATaskOrProjectToADisabledPersonIsRefused()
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
        Disable(fixture, F.EditorId);
        string disabled = F.KeyOf(F.EditorId);
        int before = fixture.Audit.Entries.Count;

        Result<ProjectTaskResponse> created = await fixture.Api.CreateTaskAsync(
            F.Owner,
            new CreateTaskCommand(seed.ProjectRef, F.TaskRequest(disabled)),
            None
        );
        Result<ProjectTaskResponse> changed = await fixture.Api.UpdateTaskAsync(
            F.Owner,
            new UpdateTaskCommand(
                new TaskRef(Vessels.Nasha, seed.ProjectRef.ProjectId, task.Id),
                F.TaskRequest(disabled),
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
                    AssignedTo = disabled,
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
                        AssignedTo = disabled,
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
                "Assign the",
                refused!.FieldErrors!["assignedTo"][0],
                StringComparison.Ordinal
            );
        }

        Assert.Equal(before, fixture.Audit.Entries.Count);
    }

    [Fact]
    public async Task EditingOtherFieldsOfItemsAlreadyAssignedToADisabledPersonStillWorks()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        string disabled = F.KeyOf(F.EditorId);
        ProjectResponse project = (
            await fixture.Api.CreateProjectAsync(
                F.Owner,
                new CreateProjectCommand(
                    Vessels.Nasha,
                    F.ProjectRequest() with
                    {
                        AssignedTo = disabled,
                    }
                ),
                None
            )
        ).Value;
        Disable(fixture, F.EditorId);

        Result<ProjectTaskResponse> renamedTask =
            await fixture.Api.UpdateTaskAsync(
                F.Owner,
                new UpdateTaskCommand(
                    seed.TaskRef,
                    F.TaskRequest(disabled) with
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
                    AssignedTo = disabled,
                },
                project.Etag
            ),
            None
        );

        Assert.True(renamedTask.IsSuccess, renamedTask.Error?.Message);
        Assert.Equal(
            (disabled, "Shannon"),
            (renamedTask.Value.AssignedTo, renamedTask.Value.AssignedToName)
        );
        Assert.True(retitled.IsSuccess, retitled.Error?.Message);
        Assert.Equal(
            (disabled, "New title"),
            (retitled.Value.AssignedTo, retitled.Value.Title)
        );
    }

    [Fact]
    public async Task ADisabledAssigneeCanBeReplacedByAnEnabledPerson()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        Disable(fixture, F.EditorId);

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
        Assert.Equal("Alex Crew", moved.Value.AssignedToName);
    }

    [Fact]
    public void ARecordWithoutDisabledAtReadsAsEnabledAndASignInNeverForcesAWriteForIt()
    {
        PersonSignIn signIn = new(
            F.CrewId.ToString("D"),
            "Alex Crew",
            "alex@example.com",
            ["crew"]
        );
        PersonRecord record = PersonRecord.From(signIn, F.Now);
        PersonRecord left = record with { DisabledAt = F.Now.AddDays(-3) };

        Assert.Null(record.DisabledAt);
        Assert.False(left.NeedsWrite(PersonRecord.From(signIn, F.Now)));
        Assert.False(record.NeedsWrite(PersonRecord.From(signIn, F.Now)));
        Assert.NotNull(left.ToPerson().DisabledAt);
    }

    [Fact]
    public async Task ASignInOnTheInMemoryStoreKeepsDisabledAtAndStillRecordsTheNewName()
    {
        InMemoryPeopleStore store = new(new FixedTimeProvider(F.Now));
        PersonSignIn signIn = new(
            F.CrewId.ToString("D"),
            "Alex Crew",
            "alex@example.com",
            ["crew"]
        );
        PersonSignIn renamed = signIn with { DisplayName = "Alex C" };
        await store.RecordAsync(signIn, None);
        store.Put(
            PersonRecord.From(signIn, F.Now) with
            {
                DisabledAt = F.Now.AddDays(-1),
            }
        );
        Assert.NotNull(Assert.Single(await store.ListAsync(None)).DisabledAt);

        SignInRecording recording = await store.RecordAsync(renamed, None);

        Assert.Equal(SignInRecording.Updated, recording);
        PortalPerson stored = Assert.Single(await store.ListAsync(None));
        Assert.NotNull(stored.DisabledAt);
        Assert.Equal("Alex C", stored.DisplayName);
    }
}

// The verbs and the people store over the raw documents, on the fake and on
// Sqlite.
public abstract class DisabledPersonCommandContract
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

    private SetPersonDisabledCommand Disable(FakeConsole console) =>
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

        Result result = await Disable(console)
            .RunAsync(new SetPersonDisabledOptions(AlexEmail, true), _none);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(before, await SnapshotAsync(Vessels.Nasha));
        Assert.Empty(_audit.Entries);
        string output = console.OutWriter.ToString();
        Assert.Contains(AlexEmail, output, StringComparison.Ordinal);
        Assert.Contains(Short(AlexId), output, StringComparison.Ordinal);
        Assert.DoesNotContain(AlexId, output, StringComparison.Ordinal);
        Assert.Contains("Dry run", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RetiringSetsDisabledAtAndChangesNoAssignmentOrAuthorship()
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

        Result result = await Disable(console)
            .RunAsync(
                new SetPersonDisabledOptions(AlexId, true) { Apply = true },
                _none
            );

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(_run, (await AlexAsync()).DisabledAt);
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
                .DisabledAt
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
            (AuditActions.PersonDisable, PersonKeys.For(id)),
            (entry.Action, entry.TargetId)
        );
        Assert.Equal(["disabledAt"], entry.ChangedFields);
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
        await Disable(Quiet())
            .RunAsync(
                new SetPersonDisabledOptions(AlexEmail, true) { Apply = true },
                _none
            );
        string before = await SnapshotAsync(Vessels.Nasha);
        FakeConsole console = Quiet();

        Result again = await Disable(console)
            .RunAsync(
                new SetPersonDisabledOptions(AlexEmail, true) { Apply = true },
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
    public async Task ASignInAfterDisablingKeepsDisabledAtButStillRecordsTheSignIn()
    {
        await SeedAsync();
        await Disable(Quiet())
            .RunAsync(
                new SetPersonDisabledOptions(AlexEmail, true) { Apply = true },
                _none
            );
        Assert.NotNull((await AlexAsync()).DisabledAt);

        SignInRecording recording = await People.RecordAsync(
            new PersonSignIn(AlexId, "Alex Renamed", AlexEmail, ["editor"]),
            _none
        );

        Assert.Equal(SignInRecording.Updated, recording);
        PersonRecord after = await AlexAsync();
        Assert.NotNull(after.DisabledAt);
        Assert.Equal("Alex Renamed", after.DisplayName);
        Assert.Equal(["editor"], after.Roles);
        Assert.Equal(_run, after.LastSeen);
        Assert.False(after.CanBeAlerted);
    }

    [Fact]
    public async Task EnablingClearsDisabledAtAuditsItAndARerunIsANoOp()
    {
        await SeedAsync();
        await Disable(Quiet())
            .RunAsync(
                new SetPersonDisabledOptions(AlexEmail, true) { Apply = true },
                _none
            );

        Result enabled = await Disable(Quiet())
            .RunAsync(
                new SetPersonDisabledOptions(AlexEmail, false) { Apply = true },
                _none
            );
        Result again = await Disable(Quiet())
            .RunAsync(
                new SetPersonDisabledOptions(AlexEmail, false) { Apply = true },
                _none
            );

        Assert.True(enabled.IsSuccess && again.IsSuccess);
        Assert.Null((await AlexAsync()).DisabledAt);
        Assert.Equal(
            [AuditActions.PersonDisable, AuditActions.PersonEnable],
            _audit.Entries.Select(entry => entry.Action)
        );
    }

    [Fact]
    public async Task ThePersonMustBeFoundUnambiguously()
    {
        await SeedAsync();
        await SignInAsync(
            "cccccccc-0000-4000-8000-000000000003",
            "Alex Again",
            AlexEmail
        );

        Result ambiguous = await Disable(Quiet())
            .RunAsync(new SetPersonDisabledOptions(AlexEmail, true), _none);
        Result unknown = await Disable(Quiet())
            .RunAsync(
                new SetPersonDisabledOptions("nobody@example.com", true),
                _none
            );
        Result nonsense = await Disable(Quiet())
            .RunAsync(
                new SetPersonDisabledOptions("not an email", true),
                _none
            );
        Result noStore = await new SetPersonDisabledCommand(
            _audit,
            Quiet(),
            TimeProvider.System
        ).RunAsync(new SetPersonDisabledOptions(AlexId, true), _none);

        Assert.Equal(
            [
                ErrorKind.Conflict,
                ErrorKind.NotFound,
                ErrorKind.Validation,
                ErrorKind.Validation,
            ],
            [
                ambiguous.Error!.Kind,
                unknown.Error!.Kind,
                nonsense.Error!.Kind,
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
        await Disable(Quiet())
            .RunAsync(
                new SetPersonDisabledOptions(AlexEmail, true) { Apply = true },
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
            "disabled since 2026-12-09",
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
        Assert.Contains("enabled", sam, StringComparison.Ordinal);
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

public sealed class DisabledPersonFakeFacts : DisabledPersonCommandContract
{
    internal override ILogbookDocuments CreateDocuments() =>
        new FakeLogbookDocuments();
}

public sealed class DisabledPersonSqliteFacts
    : DisabledPersonCommandContract,
        IDisposable
{
    private readonly TempSqliteFile _file = new();

    internal override ILogbookDocuments CreateDocuments() =>
        new SqliteLogbookDocuments(_file.NewDatabase(), TimeProvider.System);

    public void Dispose() => _file.Dispose();
}
