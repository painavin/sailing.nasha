/*
 * Module Name
 *
 *      InMemoryLogbookStoreFacts.cs
 *
 * Abstract
 *
 *      The in-memory logbook store keeps the contract the Cosmos store must keep too: ETag conflicts,
 *      not found, cascade delete of a project's tasks, and vessels kept apart (X7).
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

public class InMemoryLogbookStoreFacts
{
    private static readonly AuditStamp _stamp = new("actor", DateTimeOffset.UnixEpoch, "actor", DateTimeOffset.UnixEpoch);

    private static Project NewProject(string vesselId = Vessels.Nasha, string? id = null) =>
        new(id ?? LogbookIds.NewId(), vesselId, "Watermaker install", null, "Plumbing", ProjectPriority.Normal,
            ProjectStatus.Planned, null, null, null, null, null, null, _stamp);

    private static ProjectTask NewTask(Project project, string? id = null) =>
        new(id ?? LogbookIds.NewId(), project.VesselId, project.Id, "Mount the membrane", ProjectTaskStatus.ToDo,
            null, "navin", null, _stamp);

    private static CancellationToken None => CancellationToken.None;

    [Fact]
    public async Task CreatedProjectReadsBackWithItsETag()
    {
        var store = new InMemoryLogbookStore();
        var project = NewProject();

        var created = await store.CreateProjectAsync(project, None);
        var read = await store.GetProjectAsync(project.VesselId, project.Id, None);

        Assert.True(created.IsSuccess);
        Assert.Equal(project, read.Value.Value);
        Assert.Equal(created.Value.ETag, read.Value.ETag);
    }

    [Fact]
    public async Task CreatingTheSameIdTwiceIsRefused()
    {
        var store = new InMemoryLogbookStore();
        var project = NewProject();
        await store.CreateProjectAsync(project, None);

        var again = await store.CreateProjectAsync(project, None);

        Assert.Equal(ErrorKind.Validation, again.Error?.Kind);
    }

    [Fact]
    public async Task ReplaceWithTheReadETagSucceedsAndChangesTheETag()
    {
        var store = new InMemoryLogbookStore();
        var created = (await store.CreateProjectAsync(NewProject(), None)).Value;

        var replaced = await store.ReplaceProjectAsync(created.Value with { Status = ProjectStatus.InProgress }, created.ETag, None);

        Assert.True(replaced.IsSuccess);
        Assert.NotEqual(created.ETag, replaced.Value.ETag);
        Assert.Equal(ProjectStatus.InProgress, (await store.GetProjectAsync(Vessels.Nasha, created.Value.Id, None)).Value.Value.Status);
    }

    [Fact]
    public async Task SecondEditorWithAStaleETagGetsAConflictAndChangesNothing()
    {
        var store = new InMemoryLogbookStore();
        var created = (await store.CreateProjectAsync(NewProject(), None)).Value;
        await store.ReplaceProjectAsync(created.Value with { Title = "First edit" }, created.ETag, None);

        var stale = await store.ReplaceProjectAsync(created.Value with { Title = "Second edit" }, created.ETag, None);

        Assert.Equal(ErrorKind.Conflict, stale.Error?.Kind);
        Assert.Equal("First edit", (await store.GetProjectAsync(Vessels.Nasha, created.Value.Id, None)).Value.Value.Title);
    }

    [Fact]
    public async Task MissingRecordsAreNotFound()
    {
        var store = new InMemoryLogbookStore();
        var ghost = NewProject();

        Assert.Equal(ErrorKind.NotFound, (await store.GetProjectAsync(Vessels.Nasha, ghost.Id, None)).Error?.Kind);
        Assert.Equal(ErrorKind.NotFound, (await store.ReplaceProjectAsync(ghost, "\"1\"", None)).Error?.Kind);
        Assert.Equal(ErrorKind.NotFound, (await store.DeleteProjectAsync(Vessels.Nasha, ghost.Id, "\"1\"", None)).Error?.Kind);
        Assert.Equal(ErrorKind.NotFound, (await store.ListTasksAsync(Vessels.Nasha, ghost.Id, None)).Error?.Kind);
        Assert.Equal(ErrorKind.NotFound, (await store.CreateTaskAsync(NewTask(ghost), None)).Error?.Kind);
        Assert.Equal(ErrorKind.NotFound, (await store.GetTaskAsync(Vessels.Nasha, ghost.Id, "nope", None)).Error?.Kind);
    }

    [Fact]
    public async Task DeletingAProjectDeletesItsTasksAndNotOthers()
    {
        var store = new InMemoryLogbookStore();
        var doomed = (await store.CreateProjectAsync(NewProject(), None)).Value;
        var kept = (await store.CreateProjectAsync(NewProject(), None)).Value;
        var doomedTask = (await store.CreateTaskAsync(NewTask(doomed.Value), None)).Value;
        await store.CreateTaskAsync(NewTask(kept.Value), None);

        var deleted = await store.DeleteProjectAsync(Vessels.Nasha, doomed.Value.Id, doomed.ETag, None);

        Assert.True(deleted.IsSuccess);
        Assert.Equal(ErrorKind.NotFound, (await store.GetTaskAsync(Vessels.Nasha, doomed.Value.Id, doomedTask.Value.Id, None)).Error?.Kind);
        Assert.Single((await store.ListTasksAsync(Vessels.Nasha, kept.Value.Id, None)).Value);
    }

    [Fact]
    public async Task DeleteWithAStaleETagIsAConflictAndKeepsTheProject()
    {
        var store = new InMemoryLogbookStore();
        var created = (await store.CreateProjectAsync(NewProject(), None)).Value;
        await store.ReplaceProjectAsync(created.Value with { Title = "Edited" }, created.ETag, None);

        var stale = await store.DeleteProjectAsync(Vessels.Nasha, created.Value.Id, created.ETag, None);

        Assert.Equal(ErrorKind.Conflict, stale.Error?.Kind);
        Assert.True((await store.GetProjectAsync(Vessels.Nasha, created.Value.Id, None)).IsSuccess);
    }

    [Fact]
    public async Task TaskEditsUseTheirOwnETags()
    {
        var store = new InMemoryLogbookStore();
        var project = (await store.CreateProjectAsync(NewProject(), None)).Value.Value;
        var task = (await store.CreateTaskAsync(NewTask(project), None)).Value;

        var done = await store.ReplaceTaskAsync(task.Value with { Status = ProjectTaskStatus.Done }, task.ETag, None);
        var stale = await store.ReplaceTaskAsync(task.Value with { Name = "Stale" }, task.ETag, None);
        var staleDelete = await store.DeleteTaskAsync(Vessels.Nasha, project.Id, task.Value.Id, task.ETag, None);
        var delete = await store.DeleteTaskAsync(Vessels.Nasha, project.Id, task.Value.Id, done.Value.ETag, None);

        Assert.True(done.IsSuccess);
        Assert.Equal(ErrorKind.Conflict, stale.Error?.Kind);
        Assert.Equal(ErrorKind.Conflict, staleDelete.Error?.Kind);
        Assert.True(delete.IsSuccess);
    }

    [Fact]
    public async Task VesselsNeverSeeEachOthersRecords()
    {
        var store = new InMemoryLogbookStore();
        var real = (await store.CreateProjectAsync(NewProject(Vessels.Nasha, "same-id"), None)).Value;
        var simulated = (await store.CreateProjectAsync(NewProject(Vessels.Sim, "same-id"), None)).Value;

        Assert.Equal(Vessels.Nasha, Assert.Single(await store.ListProjectsAsync(Vessels.Nasha, None)).Value.VesselId);
        Assert.Equal(Vessels.Sim, Assert.Single(await store.ListProjectsAsync(Vessels.Sim, None)).Value.VesselId);
        Assert.True((await store.DeleteProjectAsync(Vessels.Sim, simulated.Value.Id, simulated.ETag, None)).IsSuccess);
        Assert.True((await store.GetProjectAsync(Vessels.Nasha, real.Value.Id, None)).IsSuccess);
    }

    [Fact]
    public async Task AProjectHoldsAtMostTheTaskLimit()
    {
        var store = new InMemoryLogbookStore();
        var project = (await store.CreateProjectAsync(NewProject(), None)).Value.Value;
        foreach (var taskIdx in Enumerable.Range(0, LogbookLimits.MaxTasksPerProject))
        {
            Assert.True((await store.CreateTaskAsync(NewTask(project, $"task-{taskIdx}"), None)).IsSuccess);
        }

        var oneTooMany = await store.CreateTaskAsync(NewTask(project), None);

        Assert.Equal(ErrorKind.Validation, oneTooMany.Error?.Kind);
    }

    [Fact]
    public async Task ConcurrentEditsWithTheSameETagLetExactlyOneWin()
    {
        var store = new InMemoryLogbookStore();
        var created = (await store.CreateProjectAsync(NewProject(), None)).Value;

        var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(editIdx =>
            Task.Run(() => store.ReplaceProjectAsync(created.Value with { Title = $"Edit {editIdx}" }, created.ETag, None))));

        Assert.Single(results, result => result.IsSuccess);
        Assert.All(results.Where(result => result.IsFailure), result => Assert.Equal(ErrorKind.Conflict, result.Error!.Kind));
    }
}
