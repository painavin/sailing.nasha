/*
 * Module Name
 *
 *      LogbookStoreContract.cs
 *
 * Abstract
 *
 *      The contract every ILogbookStore keeps, run against each store by a derived class: ETag conflicts,
 *      not found, cascade delete of a project's tasks and notes, notes newest first, and vessels kept apart (X7).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using NashaLib.Domain;
using NashaLib.Domain.Logbook;
using NashaLib.Storage;

using Xunit;

namespace NashaLib.Tests;

public abstract class LogbookStoreContract : IAsyncLifetime
{
    private ILogbookStore? _store;

    // A new store for each test: xUnit makes a new instance per test.
    protected ILogbookStore Store => _store ??= CreateStore();

    // The live Cosmos facts use vessel ids of their own, so runs never meet each other's records.
    protected virtual string Real => Vessels.Nasha;

    protected virtual string Simulated => Vessels.Sim;

    protected abstract ILogbookStore CreateStore();

    public Task InitializeAsync() => Task.CompletedTask;

    public virtual Task DisposeAsync() => Task.CompletedTask;

    // Attachments is a list, which records compare by reference, so compare it as a sequence.
    protected static void AssertSameNote(ProjectNote expected, ProjectNote actual)
    {
        Assert.Equal(expected with { Attachments = [] }, actual with { Attachments = [] });
        Assert.Equal(expected.Attachments, actual.Attachments);
    }

    private static readonly AuditStamp _stamp = new("actor", DateTimeOffset.UnixEpoch, "actor", DateTimeOffset.UnixEpoch);

    private Project NewProject(string? vesselId = null, string? id = null) =>
        new(id ?? LogbookIds.NewId(), vesselId ?? Real, "Watermaker install", null, "Plumbing", ProjectPriority.Normal,
            ProjectStatus.Planned, null, null, null, null, null, _stamp);

    private static ProjectTask NewTask(Project project, string? id = null) =>
        new(id ?? LogbookIds.NewId(), project.VesselId, project.Id, "Mount the membrane", ProjectTaskStatus.ToDo,
            null, "navin", null, _stamp);

    private static ProjectNote NewNote(Project project, DateTimeOffset? recordedAt = null, string? id = null) =>
        new(id ?? LogbookIds.NewId(), project.VesselId, project.Id, "Membrane housing mounted under the saloon floor.",
            recordedAt ?? DateTimeOffset.UnixEpoch, [], Role.Editor, _stamp);

    private static CancellationToken None => CancellationToken.None;

    [StoreFact]
    public async Task AMissingOrWildcardIfMatchIsAConflictAndChangesNothing()
    {
        var store = Store;
        var project = (await store.CreateProjectAsync(NewProject(), None)).Value;
        var task = (await store.CreateTaskAsync(NewTask(project.Value), None)).Value;
        var note = (await store.CreateNoteAsync(NewNote(project.Value), None)).Value;

        foreach (var ifMatch in new[] { null!, string.Empty, "  ", "*", " * " })
        {
            Assert.Equal(ErrorKind.Conflict, (await store.ReplaceProjectAsync(project.Value with { Title = "Overwritten" }, ifMatch, None)).Error?.Kind);
            Assert.Equal(ErrorKind.Conflict, (await store.ReplaceTaskAsync(task.Value with { Name = "Overwritten" }, ifMatch, None)).Error?.Kind);
            Assert.Equal(ErrorKind.Conflict, (await store.ReplaceNoteAsync(note.Value with { Text = "Overwritten" }, ifMatch, None)).Error?.Kind);
            Assert.Equal(ErrorKind.Conflict, (await store.DeleteTaskAsync(Real, project.Value.Id, task.Value.Id, ifMatch, None)).Error?.Kind);
            Assert.Equal(ErrorKind.Conflict, (await store.DeleteNoteAsync(Real, project.Value.Id, note.Value.Id, ifMatch, None)).Error?.Kind);
            Assert.Equal(ErrorKind.Conflict, (await store.DeleteProjectAsync(Real, project.Value.Id, ifMatch, None)).Error?.Kind);
        }

        Assert.Equal(project, (await store.GetProjectAsync(Real, project.Value.Id, None)).Value);
        Assert.Equal(task, (await store.GetTaskAsync(Real, project.Value.Id, task.Value.Id, None)).Value);
        Assert.Equal(note.ETag, (await store.GetNoteAsync(Real, project.Value.Id, note.Value.Id, None)).Value.ETag);
    }

    [StoreFact]
    public async Task EveryFieldReadsBackAsWritten()
    {
        var store = Store;
        // Not UTC on purpose: the instant must survive, whatever offset it was written with.
        var at = new DateTimeOffset(2026, 12, 8, 9, 30, 15, 123, TimeSpan.FromHours(-5)).AddTicks(4567);
        var stamp = new AuditStamp("creator", at, "updater", at.AddHours(2));
        var project = new Project(LogbookIds.NewId(), Real, "Rig check", "Mast, boom and standing rigging", "Rigging",
            ProjectPriority.High, ProjectStatus.Blocked, "Waiting on the rigger", at, at.AddDays(3), at.AddDays(7),
            new ProjectMoney(1234.56m, 99.99m, "EUR"), stamp);
        var task = new ProjectTask(LogbookIds.NewId(), Real, project.Id, "Order shackles", ProjectTaskStatus.Blocked,
            at.AddDays(1), "shannon", "Two 10 mm", stamp);
        var note = new ProjectNote(LogbookIds.NewId(), Real, project.Id, "Line one.\nLine two, \"quoted\".", at,
            [
                new NoteAttachment("photo-1", NoteAttachmentKind.Photo, "mast.heic", "image/heic", 3_000_000, false, NoteAttachmentStatus.Pending),
                new NoteAttachment("receipt-1", NoteAttachmentKind.Document, "receipt.pdf", "application/pdf", 80_000, true, NoteAttachmentStatus.Ready),
            ],
            Role.Owner, stamp);

        await store.CreateProjectAsync(project, None);
        await store.CreateTaskAsync(task, None);
        await store.CreateNoteAsync(note, None);

        Assert.Equal(project, (await store.GetProjectAsync(Real, project.Id, None)).Value.Value);
        Assert.Equal(task, (await store.GetTaskAsync(Real, project.Id, task.Id, None)).Value.Value);
        AssertSameNote(note, (await store.GetNoteAsync(Real, project.Id, note.Id, None)).Value.Value);
        AssertSameNote(note, Assert.Single((await store.ListNotesAsync(Real, project.Id, None)).Value).Value);
    }

    [StoreFact]
    public async Task CreatedProjectReadsBackWithItsETag()
    {
        var store = Store;
        var project = NewProject();

        var created = await store.CreateProjectAsync(project, None);
        var read = await store.GetProjectAsync(project.VesselId, project.Id, None);

        Assert.True(created.IsSuccess);
        Assert.Equal(project, read.Value.Value);
        Assert.Equal(created.Value.ETag, read.Value.ETag);
    }

    [StoreFact]
    public async Task CreatingTheSameIdTwiceIsRefused()
    {
        var store = Store;
        var project = NewProject();
        await store.CreateProjectAsync(project, None);

        var again = await store.CreateProjectAsync(project, None);

        Assert.Equal(ErrorKind.Validation, again.Error?.Kind);
    }

    [StoreFact]
    public async Task ReplaceWithTheReadETagSucceedsAndChangesTheETag()
    {
        var store = Store;
        var created = (await store.CreateProjectAsync(NewProject(), None)).Value;

        var replaced = await store.ReplaceProjectAsync(created.Value with { Status = ProjectStatus.InProgress }, created.ETag, None);

        Assert.True(replaced.IsSuccess);
        Assert.NotEqual(created.ETag, replaced.Value.ETag);
        Assert.Equal(ProjectStatus.InProgress, (await store.GetProjectAsync(Real, created.Value.Id, None)).Value.Value.Status);
    }

    [StoreFact]
    public async Task SecondEditorWithAStaleETagGetsAConflictAndChangesNothing()
    {
        var store = Store;
        var created = (await store.CreateProjectAsync(NewProject(), None)).Value;
        await store.ReplaceProjectAsync(created.Value with { Title = "First edit" }, created.ETag, None);

        var stale = await store.ReplaceProjectAsync(created.Value with { Title = "Second edit" }, created.ETag, None);

        Assert.Equal(ErrorKind.Conflict, stale.Error?.Kind);
        Assert.Equal("First edit", (await store.GetProjectAsync(Real, created.Value.Id, None)).Value.Value.Title);
    }

    [StoreFact]
    public async Task MissingRecordsAreNotFound()
    {
        var store = Store;
        var ghost = NewProject();

        Assert.Equal(ErrorKind.NotFound, (await store.GetProjectAsync(Real, ghost.Id, None)).Error?.Kind);
        Assert.Equal(ErrorKind.NotFound, (await store.ReplaceProjectAsync(ghost, "\"1\"", None)).Error?.Kind);
        Assert.Equal(ErrorKind.NotFound, (await store.DeleteProjectAsync(Real, ghost.Id, "\"1\"", None)).Error?.Kind);
        Assert.Equal(ErrorKind.NotFound, (await store.ListTasksAsync(Real, ghost.Id, None)).Error?.Kind);
        Assert.Equal(ErrorKind.NotFound, (await store.CreateTaskAsync(NewTask(ghost), None)).Error?.Kind);
        Assert.Equal(ErrorKind.NotFound, (await store.GetTaskAsync(Real, ghost.Id, "nope", None)).Error?.Kind);
    }

    [StoreFact]
    public async Task DeletingAProjectDeletesItsTasksAndNotOthers()
    {
        var store = Store;
        var doomed = (await store.CreateProjectAsync(NewProject(), None)).Value;
        var kept = (await store.CreateProjectAsync(NewProject(), None)).Value;
        var doomedTask = (await store.CreateTaskAsync(NewTask(doomed.Value), None)).Value;
        await store.CreateTaskAsync(NewTask(kept.Value), None);

        var deleted = await store.DeleteProjectAsync(Real, doomed.Value.Id, doomed.ETag, None);

        Assert.True(deleted.IsSuccess);
        Assert.Equal(ErrorKind.NotFound, (await store.GetTaskAsync(Real, doomed.Value.Id, doomedTask.Value.Id, None)).Error?.Kind);
        Assert.Single((await store.ListTasksAsync(Real, kept.Value.Id, None)).Value);
    }

    [StoreFact]
    public async Task DeleteWithAStaleETagIsAConflictAndKeepsTheProject()
    {
        var store = Store;
        var created = (await store.CreateProjectAsync(NewProject(), None)).Value;
        await store.ReplaceProjectAsync(created.Value with { Title = "Edited" }, created.ETag, None);

        var stale = await store.DeleteProjectAsync(Real, created.Value.Id, created.ETag, None);

        Assert.Equal(ErrorKind.Conflict, stale.Error?.Kind);
        Assert.True((await store.GetProjectAsync(Real, created.Value.Id, None)).IsSuccess);
    }

    [StoreFact]
    public async Task TaskEditsUseTheirOwnETags()
    {
        var store = Store;
        var project = (await store.CreateProjectAsync(NewProject(), None)).Value.Value;
        var task = (await store.CreateTaskAsync(NewTask(project), None)).Value;

        var done = await store.ReplaceTaskAsync(task.Value with { Status = ProjectTaskStatus.Done }, task.ETag, None);
        var stale = await store.ReplaceTaskAsync(task.Value with { Name = "Stale" }, task.ETag, None);
        var staleDelete = await store.DeleteTaskAsync(Real, project.Id, task.Value.Id, task.ETag, None);
        var delete = await store.DeleteTaskAsync(Real, project.Id, task.Value.Id, done.Value.ETag, None);

        Assert.True(done.IsSuccess);
        Assert.Equal(ErrorKind.Conflict, stale.Error?.Kind);
        Assert.Equal(ErrorKind.Conflict, staleDelete.Error?.Kind);
        Assert.True(delete.IsSuccess);
    }

    [StoreFact]
    public async Task VesselsNeverSeeEachOthersRecords()
    {
        var store = Store;
        var real = (await store.CreateProjectAsync(NewProject(Real, "same-id"), None)).Value;
        var simulated = (await store.CreateProjectAsync(NewProject(Simulated, "same-id"), None)).Value;

        Assert.Equal(Real, Assert.Single(await store.ListProjectsAsync(Real, None)).Value.VesselId);
        Assert.Equal(Simulated, Assert.Single(await store.ListProjectsAsync(Simulated, None)).Value.VesselId);
        Assert.True((await store.DeleteProjectAsync(Simulated, simulated.Value.Id, simulated.ETag, None)).IsSuccess);
        Assert.True((await store.GetProjectAsync(Real, real.Value.Id, None)).IsSuccess);
    }

    [StoreFact]
    public async Task AProjectHoldsAtMostTheTaskLimit()
    {
        var store = Store;
        var project = (await store.CreateProjectAsync(NewProject(), None)).Value.Value;
        foreach (var taskIdx in Enumerable.Range(0, LogbookLimits.MaxTasksPerProject))
        {
            Assert.True((await store.CreateTaskAsync(NewTask(project, $"task-{taskIdx}"), None)).IsSuccess);
        }

        var oneTooMany = await store.CreateTaskAsync(NewTask(project), None);

        Assert.Equal(ErrorKind.Validation, oneTooMany.Error?.Kind);
    }

    [StoreFact]
    public async Task ConcurrentEditsWithTheSameETagLetExactlyOneWin()
    {
        var store = Store;
        var created = (await store.CreateProjectAsync(NewProject(), None)).Value;

        var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(editIdx =>
            Task.Run(() => store.ReplaceProjectAsync(created.Value with { Title = $"Edit {editIdx}" }, created.ETag, None))));

        Assert.Single(results, result => result.IsSuccess);
        Assert.All(results.Where(result => result.IsFailure), result => Assert.Equal(ErrorKind.Conflict, result.Error!.Kind));
    }

    [StoreFact]
    public async Task CreatedNoteReadsBackWithItsETag()
    {
        var store = Store;
        var project = (await store.CreateProjectAsync(NewProject(), None)).Value.Value;
        var note = NewNote(project);

        var created = await store.CreateNoteAsync(note, None);
        var read = await store.GetNoteAsync(project.VesselId, project.Id, note.Id, None);

        Assert.True(created.IsSuccess);
        AssertSameNote(note, read.Value.Value);
        Assert.Equal(created.Value.ETag, read.Value.ETag);
    }

    [StoreFact]
    public async Task CreatingTheSameNoteIdTwiceIsRefused()
    {
        var store = Store;
        var project = (await store.CreateProjectAsync(NewProject(), None)).Value.Value;
        var note = NewNote(project);
        await store.CreateNoteAsync(note, None);

        var again = await store.CreateNoteAsync(note with { Text = "Again" }, None);

        Assert.Equal(ErrorKind.Validation, again.Error?.Kind);
        Assert.Equal(note.Text, (await store.GetNoteAsync(project.VesselId, project.Id, note.Id, None)).Value.Value.Text);
    }

    [StoreFact]
    public async Task NotesListNewestFirstWithTheLaterIdFirstOnATie()
    {
        var store = Store;
        var project = (await store.CreateProjectAsync(NewProject(), None)).Value.Value;
        var day = new DateTimeOffset(2026, 12, 8, 14, 0, 0, TimeSpan.Zero);
        await store.CreateNoteAsync(NewNote(project, day.AddDays(-2), "note-a"), None);
        await store.CreateNoteAsync(NewNote(project, day, "note-b"), None);
        await store.CreateNoteAsync(NewNote(project, day.AddDays(-1), "note-c"), None);
        await store.CreateNoteAsync(NewNote(project, day, "note-d"), None);

        var listed = await store.ListNotesAsync(project.VesselId, project.Id, None);

        Assert.Equal(["note-d", "note-b", "note-c", "note-a"], listed.Value.Select(note => note.Value.Id));
    }

    [StoreFact]
    public async Task NoteEditsUseTheirOwnETags()
    {
        var store = Store;
        var project = (await store.CreateProjectAsync(NewProject(), None)).Value;
        var note = (await store.CreateNoteAsync(NewNote(project.Value), None)).Value;

        var edited = await store.ReplaceNoteAsync(note.Value with { Text = "Membrane mounted; plumbing next." }, note.ETag, None);
        var stale = await store.ReplaceNoteAsync(note.Value with { Text = "Stale" }, note.ETag, None);
        var staleDelete = await store.DeleteNoteAsync(Real, project.Value.Id, note.Value.Id, note.ETag, None);
        var unchangedProject = await store.GetProjectAsync(Real, project.Value.Id, None);
        var delete = await store.DeleteNoteAsync(Real, project.Value.Id, note.Value.Id, edited.Value.ETag, None);

        Assert.True(edited.IsSuccess);
        Assert.NotEqual(note.ETag, edited.Value.ETag);
        Assert.Equal(ErrorKind.Conflict, stale.Error?.Kind);
        Assert.Equal(ErrorKind.Conflict, staleDelete.Error?.Kind);
        Assert.Equal(project.ETag, unchangedProject.Value.ETag);
        Assert.True(delete.IsSuccess);
        Assert.Empty((await store.ListNotesAsync(Real, project.Value.Id, None)).Value);
    }

    [StoreFact]
    public async Task MissingNotesAreNotFound()
    {
        var store = Store;
        var ghost = NewProject();
        var project = (await store.CreateProjectAsync(NewProject(), None)).Value.Value;
        var missing = NewNote(project);

        Assert.Equal(ErrorKind.NotFound, (await store.ListNotesAsync(Real, ghost.Id, None)).Error?.Kind);
        Assert.Equal(ErrorKind.NotFound, (await store.CreateNoteAsync(NewNote(ghost), None)).Error?.Kind);
        Assert.Equal(ErrorKind.NotFound, (await store.GetNoteAsync(Real, project.Id, missing.Id, None)).Error?.Kind);
        Assert.Equal(ErrorKind.NotFound, (await store.ReplaceNoteAsync(missing, "\"1\"", None)).Error?.Kind);
        Assert.Equal(ErrorKind.NotFound, (await store.DeleteNoteAsync(Real, project.Id, missing.Id, "\"1\"", None)).Error?.Kind);
    }

    [StoreFact]
    public async Task DeletingAProjectDeletesItsNotesAndNotOthers()
    {
        var store = Store;
        var doomed = (await store.CreateProjectAsync(NewProject(), None)).Value;
        var kept = (await store.CreateProjectAsync(NewProject(), None)).Value;
        var doomedNote = (await store.CreateNoteAsync(NewNote(doomed.Value), None)).Value;
        await store.CreateNoteAsync(NewNote(kept.Value), None);

        var deleted = await store.DeleteProjectAsync(Real, doomed.Value.Id, doomed.ETag, None);
        var recreated = await store.CreateProjectAsync(doomed.Value, None);

        Assert.True(deleted.IsSuccess);
        Assert.Equal(ErrorKind.NotFound, (await store.GetNoteAsync(Real, doomed.Value.Id, doomedNote.Value.Id, None)).Error?.Kind);
        Assert.Empty((await store.ListNotesAsync(Real, recreated.Value.Value.Id, None)).Value);
        Assert.Single((await store.ListNotesAsync(Real, kept.Value.Id, None)).Value);
    }

    [StoreFact]
    public async Task VesselsNeverSeeEachOthersNotes()
    {
        var store = Store;
        var real = (await store.CreateProjectAsync(NewProject(Real, "same-project"), None)).Value;
        var simulated = (await store.CreateProjectAsync(NewProject(Simulated, "same-project"), None)).Value;
        var realNote = (await store.CreateNoteAsync(NewNote(real.Value, id: "same-note") with { Text = "Real" }, None)).Value;
        var simNote = (await store.CreateNoteAsync(NewNote(simulated.Value, id: "same-note") with { Text = "Simulated" }, None)).Value;

        Assert.Equal("Real", Assert.Single((await store.ListNotesAsync(Real, "same-project", None)).Value).Value.Text);
        Assert.Equal("Simulated", Assert.Single((await store.ListNotesAsync(Simulated, "same-project", None)).Value).Value.Text);
        Assert.True((await store.DeleteNoteAsync(Simulated, "same-project", "same-note", simNote.ETag, None)).IsSuccess);
        AssertSameNote(realNote.Value, (await store.GetNoteAsync(Real, "same-project", "same-note", None)).Value.Value);
        Assert.True((await store.DeleteProjectAsync(Simulated, "same-project", simulated.ETag, None)).IsSuccess);
        Assert.Single((await store.ListNotesAsync(Real, "same-project", None)).Value);
    }

    [StoreFact]
    public async Task AProjectHoldsAtMostTheNoteLimit()
    {
        var store = Store;
        var project = (await store.CreateProjectAsync(NewProject(), None)).Value.Value;
        foreach (var noteIdx in Enumerable.Range(0, LogbookLimits.MaxNotesPerProject))
        {
            Assert.True((await store.CreateNoteAsync(NewNote(project, id: $"note-{noteIdx}"), None)).IsSuccess);
        }

        var oneTooMany = await store.CreateNoteAsync(NewNote(project), None);

        Assert.Equal(ErrorKind.Validation, oneTooMany.Error?.Kind);
    }

    [StoreFact]
    public async Task ConcurrentNoteEditsWithTheSameETagLetExactlyOneWin()
    {
        var store = Store;
        var project = (await store.CreateProjectAsync(NewProject(), None)).Value.Value;
        var created = (await store.CreateNoteAsync(NewNote(project), None)).Value;

        var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(editIdx =>
            Task.Run(() => store.ReplaceNoteAsync(created.Value with { Text = $"Edit {editIdx}" }, created.ETag, None))));

        Assert.Single(results, result => result.IsSuccess);
        Assert.All(results.Where(result => result.IsFailure), result => Assert.Equal(ErrorKind.Conflict, result.Error!.Kind));
    }
}
