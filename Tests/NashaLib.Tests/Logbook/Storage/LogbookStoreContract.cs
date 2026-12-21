/*
 * Module Name
 *
 *      LogbookStoreContract.cs
 *
 * Reference
 *
 *      docs/architecture/boat/vessels.md section 1
 *      docs/architecture/common/time-and-dates.md section 1
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *      docs/architecture/logbook/logbook.md section 6
 *      docs/architecture/logbook/logbook.md section 7
 *
 * Abstract
 *
 *      The contract every ILogbookStore keeps, run against each store by a
 *      derived class: ETag conflicts, not found, cascade delete of a project's
 *      tasks and notes, notes newest first, and vessels kept apart.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Logbook;
using Xunit;

namespace NashaLib.Tests;

public abstract partial class LogbookStoreContract : IAsyncLifetime
{
    private ILogbookStore? _store;

    // A new store for each test: xUnit makes a new instance per test.
    protected ILogbookStore Store => _store ??= CreateStore();

    // The live Cosmos facts use vessel ids of their own, so runs never meet
    // each other's records.
    protected virtual string Real => Vessels.Nasha;

    protected virtual string Simulated => Vessels.Sim;

    protected abstract ILogbookStore CreateStore();

    public Task InitializeAsync() => Task.CompletedTask;

    public virtual Task DisposeAsync() => Task.CompletedTask;

    // Attachments is a list, which records compare by reference, so compare it
    // as a sequence.
    protected static void AssertSameNote(
        ProjectNote expected,
        ProjectNote actual
    )
    {
        Assert.Equal(
            expected with
            {
                Attachments = [],
            },
            actual with
            {
                Attachments = [],
            }
        );
        Assert.Equal(expected.Attachments, actual.Attachments);
    }

    private static readonly AuditStamp _stamp = new(
        "actor",
        DateTimeOffset.UnixEpoch,
        "actor",
        DateTimeOffset.UnixEpoch
    );

    private Project NewProject(string? vesselId = null, string? id = null) =>
        new(
            id ?? LogbookIds.NewId(),
            vesselId ?? Real,
            "Watermaker install",
            null,
            "Plumbing",
            ProjectPriority.Normal,
            ProjectStatus.Planned,
            null,
            null,
            null,
            null,
            null,
            _stamp
        );

    private static ProjectTask NewTask(Project project, string? id = null) =>
        new(
            id ?? LogbookIds.NewId(),
            project.VesselId,
            project.Id,
            "Mount the membrane",
            ProjectTaskStatus.ToDo,
            null,
            "navin",
            null,
            _stamp
        );

    private static ProjectNote NewNote(
        Project project,
        DateTimeOffset? recordedAt = null,
        string? id = null
    ) =>
        new(
            id ?? LogbookIds.NewId(),
            project.VesselId,
            project.Id,
            "Membrane housing mounted under the saloon floor.",
            recordedAt ?? DateTimeOffset.UnixEpoch,
            [],
            Role.Editor,
            _stamp
        );

    private static CancellationToken None => CancellationToken.None;

    [StoreFact]
    public async Task AMissingOrWildcardIfMatchIsAConflictAndChangesNothing()
    {
        ILogbookStore store = Store;
        Versioned<Project> project = (
            await store.CreateProjectAsync(NewProject(), None)
        ).Value;
        Versioned<ProjectTask> task = (
            await store.CreateTaskAsync(NewTask(project.Value), None)
        ).Value;
        Versioned<ProjectNote> note = (
            await store.CreateNoteAsync(NewNote(project.Value), None)
        ).Value;

        foreach (
            string? ifMatch in new[] { null!, string.Empty, "  ", "*", " * " }
        )
        {
            Assert.Equal(
                ErrorKind.Conflict,
                (
                    await store.ReplaceProjectAsync(
                        project.Value with
                        {
                            Title = "Overwritten",
                        },
                        ifMatch,
                        None
                    )
                )
                    .Error
                    ?.Kind
            );
            Assert.Equal(
                ErrorKind.Conflict,
                (
                    await store.ReplaceTaskAsync(
                        task.Value with
                        {
                            Name = "Overwritten",
                        },
                        ifMatch,
                        None
                    )
                )
                    .Error
                    ?.Kind
            );
            Assert.Equal(
                ErrorKind.Conflict,
                (
                    await store.ReplaceNoteAsync(
                        note.Value with
                        {
                            Text = "Overwritten",
                        },
                        ifMatch,
                        None
                    )
                )
                    .Error
                    ?.Kind
            );
            Assert.Equal(
                ErrorKind.Conflict,
                (
                    await store.DeleteTaskAsync(
                        Real,
                        project.Value.Id,
                        task.Value.Id,
                        ifMatch,
                        None
                    )
                )
                    .Error
                    ?.Kind
            );
            Assert.Equal(
                ErrorKind.Conflict,
                (
                    await store.DeleteNoteAsync(
                        Real,
                        project.Value.Id,
                        note.Value.Id,
                        ifMatch,
                        None
                    )
                )
                    .Error
                    ?.Kind
            );
            Assert.Equal(
                ErrorKind.Conflict,
                (
                    await store.DeleteProjectAsync(
                        Real,
                        project.Value.Id,
                        ifMatch,
                        None
                    )
                )
                    .Error
                    ?.Kind
            );
        }

        Assert.Equal(
            project,
            (await store.GetProjectAsync(Real, project.Value.Id, None)).Value
        );
        Assert.Equal(
            task,
            (
                await store.GetTaskAsync(
                    Real,
                    project.Value.Id,
                    task.Value.Id,
                    None
                )
            ).Value
        );
        Assert.Equal(
            note.ETag,
            (
                await store.GetNoteAsync(
                    Real,
                    project.Value.Id,
                    note.Value.Id,
                    None
                )
            )
                .Value
                .ETag
        );
    }

    [StoreFact]
    public async Task EveryFieldReadsBackAsWritten()
    {
        ILogbookStore store = Store;
        // Not UTC on purpose: the instant must survive, whatever offset it was
        // written with. Whole milliseconds: time-and-dates section 1 drops
        // finer ticks.
        DateTimeOffset at = new(
            2026,
            12,
            8,
            9,
            30,
            15,
            123,
            TimeSpan.FromHours(-5)
        );
        AuditStamp stamp = new("creator", at, "updater", at.AddHours(2));
        Project project = new(
            LogbookIds.NewId(),
            Real,
            "Rig check",
            "Mast, boom and standing rigging",
            "Rigging",
            ProjectPriority.High,
            ProjectStatus.Blocked,
            "Waiting on the rigger",
            at,
            at.AddDays(3),
            at.AddDays(7),
            new ProjectMoney(1234.56m, "EUR"),
            stamp
        )
        {
            AssignedTo = "bbbbbbbb-0000-4000-8000-000000000002",
        };
        ProjectTask task = new(
            LogbookIds.NewId(),
            Real,
            project.Id,
            "Order shackles",
            ProjectTaskStatus.Blocked,
            at.AddDays(1),
            "shannon",
            "Two 10 mm",
            stamp
        );
        ProjectNote note = new(
            LogbookIds.NewId(),
            Real,
            project.Id,
            "Line one.\nLine two, \"quoted\".",
            at,
            [
                new NoteAttachment(
                    "photo-1",
                    NoteAttachmentKind.Photo,
                    "mast.heic",
                    "image/heic",
                    3_000_000,
                    false,
                    NoteAttachmentStatus.Pending
                )
                {
                    // Caption, capture and the request time survive the store
                    // exactly, accents included.
                    Caption = "Mât — étai \"avant\" ✓",
                    Capture = new AttachmentCapture(
                        at.AddHours(-3),
                        26.123456789012345,
                        -80.98765432109876
                    ),
                    RequestedAt = at.AddMinutes(-1),
                },
                new NoteAttachment(
                    "receipt-1",
                    NoteAttachmentKind.Document,
                    "receipt.pdf",
                    "application/pdf",
                    80_000,
                    true,
                    NoteAttachmentStatus.Ready
                ),
                new NoteAttachment(
                    "link-1",
                    NoteAttachmentKind.Link,
                    string.Empty,
                    string.Empty,
                    0,
                    false,
                    NoteAttachmentStatus.Ready
                )
                {
                    Url = "https://example.com/manual",
                    Title = "Manual",
                },
                new NoteAttachment(
                    "video-1",
                    NoteAttachmentKind.YouTube,
                    string.Empty,
                    string.Empty,
                    0,
                    false,
                    NoteAttachmentStatus.Ready
                )
                {
                    Url = "https://youtu.be/dQw4w9WgXcQ?t=5",
                    VideoId = "dQw4w9WgXcQ",
                },
            ],
            Role.Owner,
            stamp
        );

        await store.CreateProjectAsync(project, None);
        await store.CreateTaskAsync(task, None);
        await store.CreateNoteAsync(note, None);

        Assert.Equal(
            project,
            (await store.GetProjectAsync(Real, project.Id, None)).Value.Value
        );
        Assert.Equal(
            task,
            (await store.GetTaskAsync(Real, project.Id, task.Id, None))
                .Value
                .Value
        );
        AssertSameNote(
            note,
            (await store.GetNoteAsync(Real, project.Id, note.Id, None))
                .Value
                .Value
        );
        AssertSameNote(
            note,
            Assert
                .Single(
                    (await store.ListNotesAsync(Real, project.Id, None)).Value
                )
                .Value
        );
    }

    [StoreFact]
    public async Task CreatedProjectReadsBackWithItsETag()
    {
        ILogbookStore store = Store;
        Project project = NewProject();

        Result<Versioned<Project>> created = await store.CreateProjectAsync(
            project,
            None
        );
        Result<Versioned<Project>> read = await store.GetProjectAsync(
            project.VesselId,
            project.Id,
            None
        );

        Assert.True(created.IsSuccess);
        Assert.Equal(project, read.Value.Value);
        Assert.Equal(created.Value.ETag, read.Value.ETag);
    }

    [StoreFact]
    public async Task CreatingTheSameIdTwiceIsRefused()
    {
        ILogbookStore store = Store;
        Project project = NewProject();
        await store.CreateProjectAsync(project, None);

        Result<Versioned<Project>> again = await store.CreateProjectAsync(
            project,
            None
        );

        Assert.Equal(ErrorKind.Validation, again.Error?.Kind);
    }

    [StoreFact]
    public async Task ReplaceWithTheReadETagSucceedsAndChangesTheETag()
    {
        ILogbookStore store = Store;
        Versioned<Project> created = (
            await store.CreateProjectAsync(NewProject(), None)
        ).Value;

        Result<Versioned<Project>> replaced = await store.ReplaceProjectAsync(
            created.Value with
            {
                Status = ProjectStatus.Active,
            },
            created.ETag,
            None
        );

        Assert.True(replaced.IsSuccess);
        Assert.NotEqual(created.ETag, replaced.Value.ETag);
        Assert.Equal(
            ProjectStatus.Active,
            (await store.GetProjectAsync(Real, created.Value.Id, None))
                .Value
                .Value
                .Status
        );
    }

    [StoreFact]
    public async Task SecondEditorWithAStaleETagGetsAConflictAndChangesNothing()
    {
        ILogbookStore store = Store;
        Versioned<Project> created = (
            await store.CreateProjectAsync(NewProject(), None)
        ).Value;
        await store.ReplaceProjectAsync(
            created.Value with
            {
                Title = "First edit",
            },
            created.ETag,
            None
        );

        Result<Versioned<Project>> stale = await store.ReplaceProjectAsync(
            created.Value with
            {
                Title = "Second edit",
            },
            created.ETag,
            None
        );

        Assert.Equal(ErrorKind.Conflict, stale.Error?.Kind);
        Assert.Equal(
            "First edit",
            (await store.GetProjectAsync(Real, created.Value.Id, None))
                .Value
                .Value
                .Title
        );
    }

    [StoreFact]
    public async Task MissingRecordsAreNotFound()
    {
        ILogbookStore store = Store;
        Project ghost = NewProject();

        Assert.Equal(
            ErrorKind.NotFound,
            (await store.GetProjectAsync(Real, ghost.Id, None)).Error?.Kind
        );
        Assert.Equal(
            ErrorKind.NotFound,
            (await store.ReplaceProjectAsync(ghost, "\"1\"", None)).Error?.Kind
        );
        Assert.Equal(
            ErrorKind.NotFound,
            (await store.DeleteProjectAsync(Real, ghost.Id, "\"1\"", None))
                .Error
                ?.Kind
        );
        Assert.Equal(
            ErrorKind.NotFound,
            (await store.ListTasksAsync(Real, ghost.Id, None)).Error?.Kind
        );
        Assert.Equal(
            ErrorKind.NotFound,
            (await store.CreateTaskAsync(NewTask(ghost), None)).Error?.Kind
        );
        Assert.Equal(
            ErrorKind.NotFound,
            (await store.GetTaskAsync(Real, ghost.Id, "nope", None)).Error?.Kind
        );
    }

    [StoreFact]
    public async Task DeletingAProjectDeletesItsTasksAndNotOthers()
    {
        ILogbookStore store = Store;
        Versioned<Project> doomed = (
            await store.CreateProjectAsync(NewProject(), None)
        ).Value;
        Versioned<Project> kept = (
            await store.CreateProjectAsync(NewProject(), None)
        ).Value;
        Versioned<ProjectTask> doomedTask = (
            await store.CreateTaskAsync(NewTask(doomed.Value), None)
        ).Value;
        await store.CreateTaskAsync(NewTask(kept.Value), None);

        Result deleted = await store.DeleteProjectAsync(
            Real,
            doomed.Value.Id,
            doomed.ETag,
            None
        );

        Assert.True(deleted.IsSuccess);
        Assert.Equal(
            ErrorKind.NotFound,
            (
                await store.GetTaskAsync(
                    Real,
                    doomed.Value.Id,
                    doomedTask.Value.Id,
                    None
                )
            )
                .Error
                ?.Kind
        );
        Assert.Single(
            (await store.ListTasksAsync(Real, kept.Value.Id, None)).Value
        );
    }

    [StoreFact]
    public async Task DeleteWithAStaleETagIsAConflictAndKeepsTheProject()
    {
        ILogbookStore store = Store;
        Versioned<Project> created = (
            await store.CreateProjectAsync(NewProject(), None)
        ).Value;
        await store.ReplaceProjectAsync(
            created.Value with
            {
                Title = "Edited",
            },
            created.ETag,
            None
        );

        Result stale = await store.DeleteProjectAsync(
            Real,
            created.Value.Id,
            created.ETag,
            None
        );

        Assert.Equal(ErrorKind.Conflict, stale.Error?.Kind);
        Assert.True(
            (
                await store.GetProjectAsync(Real, created.Value.Id, None)
            ).IsSuccess
        );
    }

    [StoreFact]
    public async Task TaskEditsUseTheirOwnETags()
    {
        ILogbookStore store = Store;
        Project project = (await store.CreateProjectAsync(NewProject(), None))
            .Value
            .Value;
        Versioned<ProjectTask> task = (
            await store.CreateTaskAsync(NewTask(project), None)
        ).Value;

        Result<Versioned<ProjectTask>> done = await store.ReplaceTaskAsync(
            task.Value with
            {
                Status = ProjectTaskStatus.Done,
            },
            task.ETag,
            None
        );
        Result<Versioned<ProjectTask>> stale = await store.ReplaceTaskAsync(
            task.Value with
            {
                Name = "Stale",
            },
            task.ETag,
            None
        );
        Result staleDelete = await store.DeleteTaskAsync(
            Real,
            project.Id,
            task.Value.Id,
            task.ETag,
            None
        );
        Result delete = await store.DeleteTaskAsync(
            Real,
            project.Id,
            task.Value.Id,
            done.Value.ETag,
            None
        );

        Assert.True(done.IsSuccess);
        Assert.Equal(ErrorKind.Conflict, stale.Error?.Kind);
        Assert.Equal(ErrorKind.Conflict, staleDelete.Error?.Kind);
        Assert.True(delete.IsSuccess);
    }

    [StoreFact]
    public async Task VesselsNeverSeeEachOthersRecords()
    {
        ILogbookStore store = Store;
        Versioned<Project> real = (
            await store.CreateProjectAsync(NewProject(Real, "same-id"), None)
        ).Value;
        Versioned<Project> simulated = (
            await store.CreateProjectAsync(
                NewProject(Simulated, "same-id"),
                None
            )
        ).Value;

        Assert.Equal(
            Real,
            Assert
                .Single(await store.ListProjectsAsync(Real, None))
                .Value.VesselId
        );
        Assert.Equal(
            Simulated,
            Assert
                .Single(await store.ListProjectsAsync(Simulated, None))
                .Value.VesselId
        );
        Assert.True(
            (
                await store.DeleteProjectAsync(
                    Simulated,
                    simulated.Value.Id,
                    simulated.ETag,
                    None
                )
            ).IsSuccess
        );
        Assert.True(
            (await store.GetProjectAsync(Real, real.Value.Id, None)).IsSuccess
        );
    }

    [StoreFact]
    public async Task AProjectHoldsAtMostTheTaskLimit()
    {
        ILogbookStore store = Store;
        Project project = (await store.CreateProjectAsync(NewProject(), None))
            .Value
            .Value;
        foreach (
            int taskIdx in Enumerable.Range(0, LogbookLimits.MaxTasksPerProject)
        )
        {
            Assert.True(
                (
                    await store.CreateTaskAsync(
                        NewTask(project, $"task-{taskIdx}"),
                        None
                    )
                ).IsSuccess
            );
        }

        Result<Versioned<ProjectTask>> oneTooMany = await store.CreateTaskAsync(
            NewTask(project),
            None
        );

        Assert.Equal(ErrorKind.Validation, oneTooMany.Error?.Kind);
    }

    [StoreFact]
    public async Task ConcurrentEditsWithTheSameETagLetExactlyOneWin()
    {
        ILogbookStore store = Store;
        Versioned<Project> created = (
            await store.CreateProjectAsync(NewProject(), None)
        ).Value;

        Result<Versioned<Project>>[] results = await Task.WhenAll(
            Enumerable
                .Range(0, 20)
                .Select(editIdx =>
                    Task.Run(() =>
                        store.ReplaceProjectAsync(
                            created.Value with
                            {
                                Title = $"Edit {editIdx}",
                            },
                            created.ETag,
                            None
                        )
                    )
                )
        );

        Assert.Single(results, result => result.IsSuccess);
        Assert.All(results.Where(result => result.IsFailure), result =>
            Assert.Equal(ErrorKind.Conflict, result.Error!.Kind)
        );
    }

    [StoreFact]
    public async Task CreatedNoteReadsBackWithItsETag()
    {
        ILogbookStore store = Store;
        Project project = (await store.CreateProjectAsync(NewProject(), None))
            .Value
            .Value;
        ProjectNote note = NewNote(project);

        Result<Versioned<ProjectNote>> created = await store.CreateNoteAsync(
            note,
            None
        );
        Result<Versioned<ProjectNote>> read = await store.GetNoteAsync(
            project.VesselId,
            project.Id,
            note.Id,
            None
        );

        Assert.True(created.IsSuccess);
        AssertSameNote(note, read.Value.Value);
        Assert.Equal(created.Value.ETag, read.Value.ETag);
    }

    [StoreFact]
    public async Task CreatingTheSameNoteIdTwiceIsRefused()
    {
        ILogbookStore store = Store;
        Project project = (await store.CreateProjectAsync(NewProject(), None))
            .Value
            .Value;
        ProjectNote note = NewNote(project);
        await store.CreateNoteAsync(note, None);

        Result<Versioned<ProjectNote>> again = await store.CreateNoteAsync(
            note with
            {
                Text = "Again",
            },
            None
        );

        Assert.Equal(ErrorKind.Validation, again.Error?.Kind);
        Assert.Equal(
            note.Text,
            (
                await store.GetNoteAsync(
                    project.VesselId,
                    project.Id,
                    note.Id,
                    None
                )
            )
                .Value
                .Value
                .Text
        );
    }

    [StoreFact]
    public async Task NotesListNewestFirstWithTheLaterIdFirstOnATie()
    {
        ILogbookStore store = Store;
        Project project = (await store.CreateProjectAsync(NewProject(), None))
            .Value
            .Value;
        DateTimeOffset day = new(2026, 12, 8, 14, 0, 0, TimeSpan.Zero);
        await store.CreateNoteAsync(
            NewNote(project, day.AddDays(-2), "note-a"),
            None
        );
        await store.CreateNoteAsync(NewNote(project, day, "note-b"), None);
        await store.CreateNoteAsync(
            NewNote(project, day.AddDays(-1), "note-c"),
            None
        );
        await store.CreateNoteAsync(NewNote(project, day, "note-d"), None);

        Result<IReadOnlyList<Versioned<ProjectNote>>> listed =
            await store.ListNotesAsync(project.VesselId, project.Id, None);

        Assert.Equal(
            ["note-d", "note-b", "note-c", "note-a"],
            listed.Value.Select(note => note.Value.Id)
        );
    }

    [StoreFact]
    public async Task NoteEditsUseTheirOwnETags()
    {
        ILogbookStore store = Store;
        Versioned<Project> project = (
            await store.CreateProjectAsync(NewProject(), None)
        ).Value;
        Versioned<ProjectNote> note = (
            await store.CreateNoteAsync(NewNote(project.Value), None)
        ).Value;

        Result<Versioned<ProjectNote>> edited = await store.ReplaceNoteAsync(
            note.Value with
            {
                Text = "Membrane mounted; plumbing next.",
            },
            note.ETag,
            None
        );
        Result<Versioned<ProjectNote>> stale = await store.ReplaceNoteAsync(
            note.Value with
            {
                Text = "Stale",
            },
            note.ETag,
            None
        );
        Result staleDelete = await store.DeleteNoteAsync(
            Real,
            project.Value.Id,
            note.Value.Id,
            note.ETag,
            None
        );
        Result<Versioned<Project>> unchangedProject =
            await store.GetProjectAsync(Real, project.Value.Id, None);
        Result delete = await store.DeleteNoteAsync(
            Real,
            project.Value.Id,
            note.Value.Id,
            edited.Value.ETag,
            None
        );

        Assert.True(edited.IsSuccess);
        Assert.NotEqual(note.ETag, edited.Value.ETag);
        Assert.Equal(ErrorKind.Conflict, stale.Error?.Kind);
        Assert.Equal(ErrorKind.Conflict, staleDelete.Error?.Kind);
        Assert.Equal(project.ETag, unchangedProject.Value.ETag);
        Assert.True(delete.IsSuccess);
        Assert.Empty(
            (await store.ListNotesAsync(Real, project.Value.Id, None)).Value
        );
    }

    [StoreFact]
    public async Task MissingNotesAreNotFound()
    {
        ILogbookStore store = Store;
        Project ghost = NewProject();
        Project project = (await store.CreateProjectAsync(NewProject(), None))
            .Value
            .Value;
        ProjectNote missing = NewNote(project);

        Assert.Equal(
            ErrorKind.NotFound,
            (await store.ListNotesAsync(Real, ghost.Id, None)).Error?.Kind
        );
        Assert.Equal(
            ErrorKind.NotFound,
            (await store.CreateNoteAsync(NewNote(ghost), None)).Error?.Kind
        );
        Assert.Equal(
            ErrorKind.NotFound,
            (await store.GetNoteAsync(Real, project.Id, missing.Id, None))
                .Error
                ?.Kind
        );
        Assert.Equal(
            ErrorKind.NotFound,
            (await store.ReplaceNoteAsync(missing, "\"1\"", None)).Error?.Kind
        );
        Assert.Equal(
            ErrorKind.NotFound,
            (
                await store.DeleteNoteAsync(
                    Real,
                    project.Id,
                    missing.Id,
                    "\"1\"",
                    None
                )
            )
                .Error
                ?.Kind
        );
    }

    [StoreFact]
    public async Task DeletingAProjectDeletesItsNotesAndNotOthers()
    {
        ILogbookStore store = Store;
        Versioned<Project> doomed = (
            await store.CreateProjectAsync(NewProject(), None)
        ).Value;
        Versioned<Project> kept = (
            await store.CreateProjectAsync(NewProject(), None)
        ).Value;
        Versioned<ProjectNote> doomedNote = (
            await store.CreateNoteAsync(NewNote(doomed.Value), None)
        ).Value;
        await store.CreateNoteAsync(NewNote(kept.Value), None);

        Result deleted = await store.DeleteProjectAsync(
            Real,
            doomed.Value.Id,
            doomed.ETag,
            None
        );
        Result<Versioned<Project>> recreated = await store.CreateProjectAsync(
            doomed.Value,
            None
        );

        Assert.True(deleted.IsSuccess);
        Assert.Equal(
            ErrorKind.NotFound,
            (
                await store.GetNoteAsync(
                    Real,
                    doomed.Value.Id,
                    doomedNote.Value.Id,
                    None
                )
            )
                .Error
                ?.Kind
        );
        Assert.Empty(
            (
                await store.ListNotesAsync(Real, recreated.Value.Value.Id, None)
            ).Value
        );
        Assert.Single(
            (await store.ListNotesAsync(Real, kept.Value.Id, None)).Value
        );
    }

    [StoreFact]
    public async Task VesselsNeverSeeEachOthersNotes()
    {
        ILogbookStore store = Store;
        Versioned<Project> real = (
            await store.CreateProjectAsync(
                NewProject(Real, "same-project"),
                None
            )
        ).Value;
        Versioned<Project> simulated = (
            await store.CreateProjectAsync(
                NewProject(Simulated, "same-project"),
                None
            )
        ).Value;
        Versioned<ProjectNote> realNote = (
            await store.CreateNoteAsync(
                NewNote(real.Value, id: "same-note") with
                {
                    Text = "Real",
                },
                None
            )
        ).Value;
        Versioned<ProjectNote> simNote = (
            await store.CreateNoteAsync(
                NewNote(simulated.Value, id: "same-note") with
                {
                    Text = "Simulated",
                },
                None
            )
        ).Value;

        Assert.Equal(
            "Real",
            Assert
                .Single(
                    (
                        await store.ListNotesAsync(Real, "same-project", None)
                    ).Value
                )
                .Value.Text
        );
        Assert.Equal(
            "Simulated",
            Assert
                .Single(
                    (
                        await store.ListNotesAsync(
                            Simulated,
                            "same-project",
                            None
                        )
                    ).Value
                )
                .Value.Text
        );
        Assert.True(
            (
                await store.DeleteNoteAsync(
                    Simulated,
                    "same-project",
                    "same-note",
                    simNote.ETag,
                    None
                )
            ).IsSuccess
        );
        AssertSameNote(
            realNote.Value,
            (await store.GetNoteAsync(Real, "same-project", "same-note", None))
                .Value
                .Value
        );
        Assert.True(
            (
                await store.DeleteProjectAsync(
                    Simulated,
                    "same-project",
                    simulated.ETag,
                    None
                )
            ).IsSuccess
        );
        Assert.Single(
            (await store.ListNotesAsync(Real, "same-project", None)).Value
        );
    }

    [StoreFact]
    public async Task AProjectHoldsAtMostTheNoteLimit()
    {
        ILogbookStore store = Store;
        Project project = (await store.CreateProjectAsync(NewProject(), None))
            .Value
            .Value;
        foreach (
            int noteIdx in Enumerable.Range(0, LogbookLimits.MaxNotesPerProject)
        )
        {
            Assert.True(
                (
                    await store.CreateNoteAsync(
                        NewNote(project, id: $"note-{noteIdx}"),
                        None
                    )
                ).IsSuccess
            );
        }

        Result<Versioned<ProjectNote>> oneTooMany = await store.CreateNoteAsync(
            NewNote(project),
            None
        );

        Assert.Equal(ErrorKind.Validation, oneTooMany.Error?.Kind);
    }

    [StoreFact]
    public async Task ConcurrentNoteEditsWithTheSameETagLetExactlyOneWin()
    {
        ILogbookStore store = Store;
        Project project = (await store.CreateProjectAsync(NewProject(), None))
            .Value
            .Value;
        Versioned<ProjectNote> created = (
            await store.CreateNoteAsync(NewNote(project), None)
        ).Value;

        Result<Versioned<ProjectNote>>[] results = await Task.WhenAll(
            Enumerable
                .Range(0, 20)
                .Select(editIdx =>
                    Task.Run(() =>
                        store.ReplaceNoteAsync(
                            created.Value with
                            {
                                Text = $"Edit {editIdx}",
                            },
                            created.ETag,
                            None
                        )
                    )
                )
        );

        Assert.Single(results, result => result.IsSuccess);
        Assert.All(results.Where(result => result.IsFailure), result =>
            Assert.Equal(ErrorKind.Conflict, result.Error!.Kind)
        );
    }

    // ---- Sections, counts and pages ----

    private static DateTimeOffset Day(int day) =>
        new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddDays(day);

    private Task<Versioned<Project>> AddAsync(
        ProjectStatus status,
        ProjectPriority priority = ProjectPriority.Normal,
        int updatedDay = 0,
        int? completedDay = null,
        string? vesselId = null,
        string? id = null
    )
    {
        Project project = NewProject(vesselId, id) with
        {
            Status = status,
            Priority = priority,
            BlockedReason =
                status == ProjectStatus.Blocked ? "Waiting for parts" : null,
            CompletedDate = completedDay is { } day ? Day(day) : null,
            Stamp = _stamp with { UpdatedAt = Day(updatedDay) },
        };
        return Unwrap(Store.CreateProjectAsync(project, None));
    }

    private static async Task<Versioned<T>> Unwrap<T>(
        Task<Result<Versioned<T>>> result
    ) => (await result).Value;

    private async Task<(
        IReadOnlyList<string> Ids,
        int Total,
        int Pages
    )> ReadAllAsync(
        ProjectSection section,
        int pageSize,
        string? vesselId = null
    )
    {
        List<string> ids = new();
        int pages = 0;
        ProjectPosition? after = null;
        int total = 0;
        do
        {
            ProjectPage page = await Store.QueryProjectsAsync(
                vesselId ?? Real,
                new ProjectPageRequest(
                    ProjectSections.FilterOf(section),
                    ProjectSections.OrderOf(section),
                    pageSize
                )
                {
                    After = after,
                },
                None
            );
            ids.AddRange(page.Items.Select(project => project.Value.Id));
            total = page.Total;
            after = page.Next;
            pages++;
            Assert.True(pages < 100, "paging never ended");
        } while (after is not null);

        return (ids, total, pages);
    }

    [StoreFact]
    public async Task EveryProjectIsInExactlyOneSectionAndTheCountsAddUp()
    {
        foreach (ProjectStatus status in Enum.GetValues<ProjectStatus>())
        {
            foreach (
                ProjectPriority priority in Enum.GetValues<ProjectPriority>()
            )
            {
                await AddAsync(status, priority);
            }
        }

        List<string> seen = new();
        int totals = 0;
        foreach (ProjectSection section in ProjectSections.All)
        {
            (IReadOnlyList<string>? ids, int total, int _) = await ReadAllAsync(
                section,
                pageSize: 100
            );
            seen.AddRange(ids);
            totals += total;
            Assert.Equal(total, ids.Count);
            Assert.Equal(
                total,
                await Store.CountProjectsAsync(
                    Real,
                    ProjectSections.FilterOf(section),
                    None
                )
            );
        }

        Assert.Equal(15, totals);
        Assert.Equal(15, seen.Distinct().Count());
        Assert.Equal(15, seen.Count);
    }

    // ---- Views of the single pane: filters, not partitions ----

    [StoreFact]
    public async Task EveryViewCountsAndPagesExactlyTheProjectsItsFilterMatchesAcrossPages()
    {
        int dayIdx = 0;
        foreach (ProjectStatus status in Enum.GetValues<ProjectStatus>())
        {
            foreach (
                ProjectPriority priority in Enum.GetValues<ProjectPriority>()
            )
            {
                await AddAsync(
                    status,
                    priority,
                    updatedDay: dayIdx++,
                    completedDay: status
                        is ProjectStatus.Complete
                            or ProjectStatus.Cancelled
                        ? dayIdx
                        : null
                );
            }
        }

        foreach (
            ProjectView view in ProjectViews.All.Where(view =>
                view != ProjectView.Overdue
            )
        )
        {
            ProjectFilter filter = ProjectViews.FilterOf(view);
            List<string> ids = new();
            ProjectPosition? after = null;
            int pages = 0;
            do
            {
                ProjectPage page = await Store.QueryProjectsAsync(
                    Real,
                    new ProjectPageRequest(
                        filter,
                        ProjectViews.OrderOf(view),
                        4
                    )
                    {
                        After = after,
                    },
                    None
                );
                Assert.Equal(
                    await Store.CountProjectsAsync(Real, filter, None),
                    page.Total
                );
                Assert.All(page.Items, project =>
                    Assert.True(
                        filter.Matches(
                            project.Value.Status,
                            project.Value.Priority
                        )
                    )
                );
                ids.AddRange(page.Items.Select(project => project.Value.Id));
                after = page.Next;
                Assert.True(++pages < 20, "paging never ended");
            } while (after is not null);

            Assert.Equal(
                await Store.CountProjectsAsync(Real, filter, None),
                ids.Count
            );
            Assert.Equal(ids.Count, ids.Distinct().Count());
        }

        // High priority is every open High project whatever its status:
        // Planned, Active and Blocked.
        Assert.Equal(
            3,
            await Store.CountProjectsAsync(
                Real,
                ProjectViews.FilterOf(ProjectView.HighPriority),
                None
            )
        );
        Assert.Equal(
            3,
            await Store.CountProjectsAsync(
                Real,
                ProjectViews.FilterOf(ProjectView.Cancelled),
                None
            )
        );
    }

    [StoreFact]
    public async Task TheOpenFirstOrderPagesBlockedActivePlannedThenClosedWorkIdenticallyOnEveryStore()
    {
        await AddAsync(
            ProjectStatus.Complete,
            ProjectPriority.Normal,
            updatedDay: 9,
            completedDay: 1,
            id: "done-1"
        );
        await AddAsync(
            ProjectStatus.Cancelled,
            ProjectPriority.High,
            updatedDay: 2,
            completedDay: 5,
            id: "done-2"
        );
        await AddAsync(
            ProjectStatus.Planned,
            ProjectPriority.Low,
            updatedDay: 7,
            id: "low"
        );
        await AddAsync(
            ProjectStatus.Planned,
            ProjectPriority.Normal,
            updatedDay: 1,
            id: "normal"
        );
        await AddAsync(
            ProjectStatus.Planned,
            ProjectPriority.High,
            updatedDay: 3,
            id: "high"
        );
        await AddAsync(
            ProjectStatus.Active,
            ProjectPriority.Low,
            updatedDay: 4,
            id: "active-old"
        );
        await AddAsync(
            ProjectStatus.Active,
            ProjectPriority.Low,
            updatedDay: 8,
            id: "active"
        );
        await AddAsync(
            ProjectStatus.Blocked,
            ProjectPriority.Low,
            updatedDay: 0,
            id: "blocked"
        );

        List<string> ids = new();
        ProjectPosition? after = null;
        do
        {
            ProjectPage page = await Store.QueryProjectsAsync(
                Real,
                new ProjectPageRequest(
                    ProjectFilter.Any,
                    ProjectOrder.OpenFirst,
                    3
                )
                {
                    After = after,
                },
                None
            );
            ids.AddRange(page.Items.Select(project => project.Value.Id));
            after = page.Next;
        } while (after is not null);

        Assert.Equal(
            [
                "blocked",
                "active",
                "active-old",
                "high",
                "normal",
                "low",
                "done-2",
                "done-1",
            ],
            ids
        );
    }

    [StoreFact]
    public async Task ASectionHoldsTheStatusesAndPrioritiesItIsDefinedBy()
    {
        Versioned<Project> blockedHigh = await AddAsync(
            ProjectStatus.Blocked,
            ProjectPriority.High
        );
        Versioned<Project> active = await AddAsync(ProjectStatus.Active);
        Versioned<Project> plannedHigh = await AddAsync(
            ProjectStatus.Planned,
            ProjectPriority.High
        );
        Versioned<Project> plannedLow = await AddAsync(
            ProjectStatus.Planned,
            ProjectPriority.Low
        );
        Versioned<Project> cancelledHigh = await AddAsync(
            ProjectStatus.Cancelled,
            ProjectPriority.High
        );

        Assert.Equal(
            [blockedHigh.Value.Id],
            (await ReadAllAsync(ProjectSection.Blocked, 10)).Ids
        );
        Assert.Equal(
            [active.Value.Id],
            (await ReadAllAsync(ProjectSection.Active, 10)).Ids
        );
        Assert.Equal(
            [plannedHigh.Value.Id],
            (await ReadAllAsync(ProjectSection.HighPriority, 10)).Ids
        );
        Assert.Equal(
            [plannedLow.Value.Id],
            (await ReadAllAsync(ProjectSection.Planned, 10)).Ids
        );
        Assert.Equal(
            [cancelledHigh.Value.Id],
            (await ReadAllAsync(ProjectSection.Completed, 10)).Ids
        );
    }

    [StoreFact]
    public async Task CountsStayAccurateAfterCreateStatusChangeAndDelete()
    {
        ILogbookStore store = Store;
        ProjectFilter filter = ProjectSections.FilterOf(
            ProjectSection.Completed
        );
        Versioned<Project> first = await AddAsync(ProjectStatus.Complete);
        await AddAsync(ProjectStatus.Complete, completedDay: 3);
        Versioned<Project> planned = await AddAsync(ProjectStatus.Planned);
        Assert.Equal(2, await store.CountProjectsAsync(Real, filter, None));
        Assert.Equal(
            1,
            await store.CountProjectsAsync(
                Real,
                ProjectSections.FilterOf(ProjectSection.Planned),
                None
            )
        );

        // Planned to Complete moves it between sections.
        Versioned<Project> done = (
            await store.ReplaceProjectAsync(
                planned.Value with
                {
                    Status = ProjectStatus.Complete,
                },
                planned.ETag,
                None
            )
        ).Value;
        Assert.Equal(3, await store.CountProjectsAsync(Real, filter, None));
        Assert.Equal(
            0,
            await store.CountProjectsAsync(
                Real,
                ProjectSections.FilterOf(ProjectSection.Planned),
                None
            )
        );

        // A stale write changes nothing, so the count doesn't either.
        Assert.True(
            (
                await store.ReplaceProjectAsync(
                    planned.Value with
                    {
                        Status = ProjectStatus.Blocked,
                    },
                    planned.ETag,
                    None
                )
            ).IsFailure
        );
        Assert.Equal(3, await store.CountProjectsAsync(Real, filter, None));

        Assert.True(
            (
                await store.DeleteProjectAsync(
                    Real,
                    first.Value.Id,
                    first.ETag,
                    None
                )
            ).IsSuccess
        );
        Assert.True(
            (
                await store.DeleteProjectAsync(
                    Real,
                    done.Value.Id,
                    done.ETag,
                    None
                )
            ).IsSuccess
        );
        Assert.Equal(1, await store.CountProjectsAsync(Real, filter, None));
        Assert.Equal(
            1,
            (
                await store.QueryProjectsAsync(
                    Real,
                    new ProjectPageRequest(
                        filter,
                        ProjectOrder.CompletedDesc,
                        10
                    ),
                    None
                )
            ).Total
        );
    }

    [StoreFact]
    public async Task CompletedPagesRunNewestCompletedFirstAndMeetNoProjectTwice()
    {
        // 25 projects: completed on days 0..24, the odd ones without a
        // completed date (so their last update stands in).
        List<(DateTimeOffset At, string Id)> expected =
            new List<(DateTimeOffset At, string Id)>();
        foreach (int day in Enumerable.Range(0, 25))
        {
            Versioned<Project> project = await AddAsync(
                day % 2 == 0 ? ProjectStatus.Complete : ProjectStatus.Cancelled,
                updatedDay: 100 + (day % 2 == 0 ? 0 : day),
                completedDay: day % 2 == 0 ? day : null
            );
            expected.Add(
                (day % 2 == 0 ? Day(day) : Day(100 + day), project.Value.Id)
            );
        }

        (IReadOnlyList<string>? ids, int total, int pages) = await ReadAllAsync(
            ProjectSection.Completed,
            pageSize: 10
        );

        Assert.Equal(25, total);
        Assert.Equal(3, pages);
        Assert.Equal(
            expected
                .OrderByDescending(entry => entry.At)
                .ThenByDescending(entry => entry.Id, StringComparer.Ordinal)
                .Select(entry => entry.Id),
            ids
        );
    }

    [StoreFact]
    public async Task APageThatEndsExactlyOnTheLastProjectHasNoNextPage()
    {
        foreach (int day in Enumerable.Range(0, 20))
        {
            await AddAsync(ProjectStatus.Complete, completedDay: day);
        }

        (IReadOnlyList<string>? ids, int total, int pages) = await ReadAllAsync(
            ProjectSection.Completed,
            pageSize: 10
        );
        ProjectPage countOnly = await Store.QueryProjectsAsync(
            Real,
            new ProjectPageRequest(
                ProjectSections.FilterOf(ProjectSection.Completed),
                ProjectOrder.CompletedDesc,
                0
            ),
            None
        );

        Assert.Equal((20, 20, 2), (ids.Count, total, pages));
        Assert.Empty(countOnly.Items);
        Assert.Equal(20, countOnly.Total);
        Assert.Null(countOnly.Next);
    }

    [StoreFact]
    public async Task PlannedRunsByPriorityThenLatestUpdateAndTiesBreakByIdWithoutGapsOrRepeats()
    {
        List<(ProjectPriority Priority, int Day, string Id)> created =
            new List<(ProjectPriority Priority, int Day, string Id)>();
        foreach (int idx in Enumerable.Range(0, 24))
        {
            // Three priorities and only four distinct update days, so most
            // projects tie on both.
            ProjectPriority priority = (ProjectPriority)(idx % 2);
            Versioned<Project> project = await AddAsync(
                ProjectStatus.Planned,
                priority,
                updatedDay: idx % 4
            );
            created.Add((priority, idx % 4, project.Value.Id));
        }

        (IReadOnlyList<string>? ids, int total, int _) = await ReadAllAsync(
            ProjectSection.Planned,
            pageSize: 5
        );

        Assert.Equal(24, total);
        Assert.Equal(
            created
                .OrderByDescending(entry => entry.Priority)
                .ThenByDescending(entry => entry.Day)
                .ThenByDescending(entry => entry.Id, StringComparer.Ordinal)
                .Select(entry => entry.Id),
            ids
        );
    }

    [StoreFact]
    public async Task APageSeesProjectsAddedOrRemovedBetweenRequestsWithoutRepeatingAny()
    {
        Versioned<Project> oldest = await AddAsync(
            ProjectStatus.Complete,
            completedDay: 1
        );
        await AddAsync(ProjectStatus.Complete, completedDay: 2);
        await AddAsync(ProjectStatus.Complete, completedDay: 3);
        ProjectFilter filter = ProjectSections.FilterOf(
            ProjectSection.Completed
        );
        ProjectPage first = await Store.QueryProjectsAsync(
            Real,
            new ProjectPageRequest(filter, ProjectOrder.CompletedDesc, 2),
            None
        );

        // A newer one appears and the oldest goes: the next page continues
        // after where the first ended.
        await AddAsync(ProjectStatus.Complete, completedDay: 9);
        await Store.DeleteProjectAsync(
            Real,
            oldest.Value.Id,
            oldest.ETag,
            None
        );
        ProjectPage second = await Store.QueryProjectsAsync(
            Real,
            new ProjectPageRequest(filter, ProjectOrder.CompletedDesc, 2)
            {
                After = first.Next,
            },
            None
        );

        Assert.Empty(second.Items);
        Assert.Null(second.Next);
        Assert.Equal(3, second.Total);
    }

    [StoreFact]
    public async Task OtherVesselsProjectsNeverShowInCountsPagesOrLookups()
    {
        Versioned<Project> mine = await AddAsync(ProjectStatus.Complete);
        Versioned<Project> theirs = await AddAsync(
            ProjectStatus.Complete,
            vesselId: Simulated
        );
        ProjectFilter filter = ProjectSections.FilterOf(
            ProjectSection.Completed
        );

        ProjectPage page = await Store.QueryProjectsAsync(
            Real,
            new ProjectPageRequest(filter, ProjectOrder.CompletedDesc, 10),
            None
        );
        IReadOnlyList<Versioned<Project>> lookup = await Store.GetProjectsAsync(
            Real,
            [mine.Value.Id, theirs.Value.Id],
            None
        );
        IReadOnlyDictionary<
            string,
            IReadOnlyList<Versioned<ProjectTask>>
        > tasks = await Store.ListTasksOfProjectsAsync(
            Real,
            [theirs.Value.Id],
            None
        );

        Assert.Equal(
            [mine.Value.Id],
            page.Items.Select(project => project.Value.Id)
        );
        Assert.Equal(1, page.Total);
        Assert.Equal(
            1,
            await Store.CountProjectsAsync(Simulated, filter, None)
        );
        Assert.Equal(
            [mine.Value.Id],
            lookup.Select(project => project.Value.Id)
        );
        Assert.Empty(tasks[theirs.Value.Id]);
    }

    [StoreFact]
    public async Task AProjectBeingDeletedOrUnknownIsLeftOutOfLookups()
    {
        Versioned<Project> kept = await AddAsync(ProjectStatus.Planned);
        Versioned<Project> gone = await AddAsync(ProjectStatus.Planned);
        await Store.DeleteProjectAsync(Real, gone.Value.Id, gone.ETag, None);

        IReadOnlyList<Versioned<Project>> found = await Store.GetProjectsAsync(
            Real,
            [kept.Value.Id, gone.Value.Id, "nope", "has:colon", "has/slash"],
            None
        );

        Assert.Equal(
            [kept.Value.Id],
            found.Select(project => project.Value.Id)
        );
        Assert.Empty(await Store.GetProjectsAsync(Real, [], None));
    }

    [StoreFact]
    public async Task TasksOfManyProjectsComeInOneReadAndStayAccurateThroughCreateAndDelete()
    {
        ILogbookStore store = Store;
        Project busy = (await AddAsync(ProjectStatus.Planned)).Value;
        Project idle = (await AddAsync(ProjectStatus.Planned)).Value;
        Versioned<ProjectTask> first = (
            await store.CreateTaskAsync(NewTask(busy, "t-1"), None)
        ).Value;
        await store.CreateTaskAsync(NewTask(busy, "t-2"), None);
        await store.CreateTaskAsync(NewTask(busy, "t-3"), None);

        IReadOnlyDictionary<
            string,
            IReadOnlyList<Versioned<ProjectTask>>
        > tasks = await store.ListTasksOfProjectsAsync(
            Real,
            [busy.Id, idle.Id],
            None
        );

        Assert.Equal(
            ["t-1", "t-2", "t-3"],
            tasks[busy.Id].Select(task => task.Value.Id)
        );
        Assert.Empty(tasks[idle.Id]);
        Assert.Equal(first.ETag, tasks[busy.Id][0].ETag);

        await store.DeleteTaskAsync(
            Real,
            busy.Id,
            "t-2",
            tasks[busy.Id][1].ETag,
            None
        );
        Assert.Equal(
            ["t-1", "t-3"],
            (await store.ListTasksOfProjectsAsync(Real, [busy.Id], None))[
                busy.Id
            ]
                .Select(task => task.Value.Id)
        );
    }

    [StoreFact]
    public async Task NoteTalliesCountNotesAndAttachmentsAndStayAccurateThroughCreateAndDelete()
    {
        ILogbookStore store = Store;
        Project project = (await AddAsync(ProjectStatus.Planned)).Value;
        Project quiet = (await AddAsync(ProjectStatus.Planned)).Value;
        NoteAttachment Attachment(
            string id,
            NoteAttachmentKind kind,
            bool money
        ) =>
            new(
                id,
                kind,
                $"{id}.bin",
                kind == NoteAttachmentKind.Photo
                    ? "image/jpeg"
                    : "application/pdf",
                10,
                money,
                NoteAttachmentStatus.Ready
            );
        Versioned<ProjectNote> plain = (
            await store.CreateNoteAsync(NewNote(project, Day(1), "n-1"), None)
        ).Value;
        await store.CreateNoteAsync(
            NewNote(project, Day(2), "n-2") with
            {
                Attachments =
                [
                    Attachment("a", NoteAttachmentKind.Photo, false),
                    Attachment("b", NoteAttachmentKind.Photo, true),
                    Attachment("c", NoteAttachmentKind.Document, true),
                    Attachment("d", NoteAttachmentKind.Document, false),
                    new(
                        "e",
                        NoteAttachmentKind.Link,
                        string.Empty,
                        string.Empty,
                        0,
                        false,
                        NoteAttachmentStatus.Ready
                    )
                    {
                        Url = "https://example.com/",
                    },
                ],
            },
            None
        );

        IReadOnlyDictionary<string, NoteTally> tallies =
            await store.TallyNotesAsync(Real, [project.Id, quiet.Id], None);

        Assert.Equal(new NoteTally(2, 1, 1, 1, 1), tallies[project.Id]);
        Assert.Equal(NoteTally.None, tallies[quiet.Id]);

        await store.DeleteNoteAsync(Real, project.Id, "n-1", plain.ETag, None);
        Assert.Equal(
            1,
            (await store.TallyNotesAsync(Real, [project.Id], None))[
                project.Id
            ].Notes
        );
    }

    [StoreFact]
    public async Task UnfinishedTasksDueBeforeTheCutoffAreListedPerTaskAndDoneOrLaterOnesAreNot()
    {
        ILogbookStore store = Store;
        Project project = (await AddAsync(ProjectStatus.Active)).Value;
        Project other = (await AddAsync(ProjectStatus.Active)).Value;
        async Task AddTask(
            Project owner,
            string id,
            ProjectTaskStatus status,
            DateTimeOffset? due
        ) =>
            await store.CreateTaskAsync(
                NewTask(owner, id) with
                {
                    Status = status,
                    DueDate = due,
                },
                None
            );
        await AddTask(project, "late-1", ProjectTaskStatus.ToDo, Day(3));
        await AddTask(project, "late-2", ProjectTaskStatus.Blocked, Day(4));
        await AddTask(project, "done", ProjectTaskStatus.Done, Day(3));
        await AddTask(
            project,
            "on-the-cutoff",
            ProjectTaskStatus.ToDo,
            Day(10)
        );
        await AddTask(project, "no-date", ProjectTaskStatus.ToDo, null);
        await AddTask(other, "late-3", ProjectTaskStatus.InProgress, Day(9));

        IReadOnlyList<string> ids =
            await store.ListProjectIdsOfTasksDueBeforeAsync(
                Real,
                Day(10),
                None
            );

        Assert.Equal(
            new[] { project.Id, project.Id, other.Id }.Order(
                StringComparer.Ordinal
            ),
            ids.Order(StringComparer.Ordinal)
        );
        Assert.Empty(
            await store.ListProjectIdsOfTasksDueBeforeAsync(
                Simulated,
                Day(10),
                None
            )
        );
    }

    [StoreFact]
    public async Task ListingWithAFilterReturnsEveryMatchByIdAndTheOpenFilterLeavesOutClosedOnes()
    {
        Versioned<Project> planned = await AddAsync(ProjectStatus.Planned);
        Versioned<Project> active = await AddAsync(ProjectStatus.Active);
        await AddAsync(ProjectStatus.Complete);
        await AddAsync(ProjectStatus.Cancelled);

        IReadOnlyList<Versioned<Project>> open = await Store.ListProjectsAsync(
            Real,
            ProjectFilter.Open,
            None
        );

        Assert.Equal(
            new[] { planned.Value.Id, active.Value.Id }.Order(
                StringComparer.Ordinal
            ),
            open.Select(project => project.Value.Id)
        );
        Assert.Equal(
            4,
            (await Store.ListProjectsAsync(Real, ProjectFilter.Any, None)).Count
        );
    }

    // The same search data in every store, and the same answers from the one
    // match rule.
    [StoreFact]
    public async Task SearchDataHoldsTheLiveProjectsTheirTasksAndTheNotesTextAndCostOfThisVesselOnly()
    {
        ILogbookStore store = Store;
        Project project = (
            await store.CreateProjectAsync(
                NewProject() with
                {
                    Title = "Rig check",
                    Money = new ProjectMoney(900m),
                },
                None
            )
        )
            .Value
            .Value;
        Project other = (
            await store.CreateProjectAsync(NewProject(Simulated), None)
        )
            .Value
            .Value;
        await store.CreateTaskAsync(
            NewTask(project, "task-b") with
            {
                Name = "Order shackles",
                Notes = "Two 10 mm",
            },
            None
        );
        await store.CreateTaskAsync(NewTask(project, "task-a"), None);
        await store.CreateTaskAsync(NewTask(other), None);
        await store.CreateNoteAsync(
            NewNote(project) with
            {
                Text = "Rigger quoted \"fair\".",
                Cost = 12.5m,
                Attachments =
                [
                    new NoteAttachment(
                        "link-1",
                        NoteAttachmentKind.Link,
                        string.Empty,
                        string.Empty,
                        0,
                        false,
                        NoteAttachmentStatus.Ready
                    )
                    {
                        Url = "https://example.com/m",
                        Title = "Rigging manual",
                    },
                ],
            },
            None
        );
        await store.CreateNoteAsync(NewNote(other), None);

        LogbookSearchData data = await store.ReadSearchDataAsync(
            Real,
            ProjectKind.Project,
            None
        );

        Assert.Equal(project.Id, Assert.Single(data.Projects).Value.Id);
        Assert.Equal(
            ["task-a", "task-b"],
            data.Tasks[project.Id].Select(task => task.Value.Id)
        );
        SearchNote note = Assert.Single(data.Notes[project.Id]);
        Assert.Equal("Rigger quoted \"fair\".", note.Text);
        Assert.Equal(12.5m, note.Cost);
        Assert.Equal("Rigging manual", Assert.Single(note.Attachments).Title);
        Assert.DoesNotContain(other.Id, data.Tasks.Keys);
        Assert.DoesNotContain(other.Id, data.Notes.Keys);
        Assert.DoesNotContain(
            (
                await store.ReadSearchDataAsync(
                    Vessels.Sim,
                    ProjectKind.Project,
                    None
                )
            ).Projects,
            found => found.Value.Id == project.Id
        );
    }

    [StoreFact]
    public async Task SearchDataLeavesOutADeletedProjectAndItsChildren()
    {
        ILogbookStore store = Store;
        Versioned<Project> project = (
            await store.CreateProjectAsync(NewProject(), None)
        ).Value;
        await store.CreateTaskAsync(NewTask(project.Value), None);
        await store.CreateNoteAsync(NewNote(project.Value), None);
        await store.DeleteProjectAsync(
            Real,
            project.Value.Id,
            project.ETag,
            None
        );

        LogbookSearchData data = await store.ReadSearchDataAsync(
            Real,
            ProjectKind.Project,
            None
        );

        Assert.Empty(data.Projects);
        Assert.Empty(data.Tasks);
        Assert.Empty(data.Notes);
    }

    [StoreFact]
    public async Task OneMatchRuleGivesTheSameAnswerInEveryStore()
    {
        ILogbookStore store = Store;
        Project engine = (
            await store.CreateProjectAsync(
                NewProject() with
                {
                    Title = "Engine service",
                    Stamp = _stamp with
                    {
                        UpdatedAt = DateTimeOffset.UnixEpoch.AddDays(2),
                    },
                },
                None
            )
        )
            .Value
            .Value;
        Project sails = (
            await store.CreateProjectAsync(
                NewProject() with
                {
                    Title = "Sail repair",
                    Status = ProjectStatus.Complete,
                },
                None
            )
        )
            .Value
            .Value;
        await store.CreateTaskAsync(
            NewTask(engine) with
            {
                Name = "Change the oil",
            },
            None
        );
        await store.CreateNoteAsync(
            NewNote(sails) with
            {
                Text = "Dinghy OIL stain on the genoa",
            },
            None
        );

        IReadOnlyList<LogbookSearchHit> oil = LogbookSearch.Match(
            (
                await store.ReadSearchDataAsync(Real, ProjectKind.Project, None)
            ).ToSearchable(),
            ["oil"]
        );
        IReadOnlyList<LogbookSearchHit> engineOil = LogbookSearch.Match(
            (
                await store.ReadSearchDataAsync(Real, ProjectKind.Project, None)
            ).ToSearchable(),
            ["engine", "oil"]
        );

        Assert.Equal(
            [engine.Id, sails.Id],
            oil.Select(match => match.ProjectId)
        );
        Assert.Equal([LogbookSearchSource.Task], oil[0].MatchedIn);
        Assert.Equal([LogbookSearchSource.Note], oil[1].MatchedIn);
        Assert.Equal(engine.Id, Assert.Single(engineOil).ProjectId);
        Assert.Equal(
            [LogbookSearchSource.Project, LogbookSearchSource.Task],
            engineOil[0].MatchedIn
        );
    }
}
