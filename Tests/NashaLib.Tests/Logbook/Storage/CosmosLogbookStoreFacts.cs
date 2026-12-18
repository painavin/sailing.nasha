/*
 * Module Name
 *
 *      CosmosLogbookStoreFacts.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 6
 *
 * Abstract
 *
 *      What only the Cosmos store has to get right: a project delete larger
 *      than one batch that no caller ever sees half done, an interrupted delete
 *      finished by the next attempt, a create racing a delete, and ids Cosmos
 *      can't store.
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

public class CosmosLogbookStoreFacts
{
    private static readonly AuditStamp _stamp = new(
        "actor",
        DateTimeOffset.UnixEpoch,
        "actor",
        DateTimeOffset.UnixEpoch
    );

    private readonly FakeLogbookDocuments _documents = new();

    private readonly CosmosLogbookStore _store;

    public CosmosLogbookStoreFacts()
    {
        _store = new CosmosLogbookStore(_documents, TimeProvider.System);
    }

    private static CancellationToken None => CancellationToken.None;

    private static Project NewProject(string? id = null) =>
        new(
            id ?? LogbookIds.NewId(),
            Vessels.Nasha,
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

    private static ProjectNote NewNote(Project project, string? id = null) =>
        new(
            id ?? LogbookIds.NewId(),
            project.VesselId,
            project.Id,
            "Membrane mounted.",
            DateTimeOffset.UnixEpoch,
            [],
            Role.Editor,
            _stamp
        );

    // The largest project there can be: 1 + 100 tasks + 500 notes.
    private async Task<Versioned<Project>> FullProjectAsync()
    {
        Versioned<Project> project = (
            await _store.CreateProjectAsync(NewProject(), None)
        ).Value;
        foreach (
            int taskIdx in Enumerable.Range(0, LogbookLimits.MaxTasksPerProject)
        )
        {
            Assert.True(
                (
                    await _store.CreateTaskAsync(
                        NewTask(project.Value, $"task-{taskIdx}"),
                        None
                    )
                ).IsSuccess
            );
        }

        foreach (
            int noteIdx in Enumerable.Range(0, LogbookLimits.MaxNotesPerProject)
        )
        {
            Assert.True(
                (
                    await _store.CreateNoteAsync(
                        NewNote(project.Value, $"note-{noteIdx}"),
                        None
                    )
                ).IsSuccess
            );
        }

        return project;
    }

    private async Task AssertLooksDeletedAsync(Versioned<Project> project)
    {
        string id = project.Value.Id;
        Assert.Equal(
            ErrorKind.NotFound,
            (await _store.GetProjectAsync(Vessels.Nasha, id, None)).Error?.Kind
        );
        Assert.DoesNotContain(
            await _store.ListProjectsAsync(Vessels.Nasha, None),
            listed => listed.Value.Id == id
        );
        Assert.Equal(
            ErrorKind.NotFound,
            (await _store.ListTasksAsync(Vessels.Nasha, id, None)).Error?.Kind
        );
        Assert.Equal(
            ErrorKind.NotFound,
            (await _store.ListNotesAsync(Vessels.Nasha, id, None)).Error?.Kind
        );
        Assert.Equal(
            ErrorKind.NotFound,
            (await _store.GetTaskAsync(Vessels.Nasha, id, "task-99", None))
                .Error
                ?.Kind
        );
        Assert.Equal(
            ErrorKind.NotFound,
            (await _store.GetNoteAsync(Vessels.Nasha, id, "note-499", None))
                .Error
                ?.Kind
        );
        Assert.Equal(
            ErrorKind.NotFound,
            (await _store.CreateTaskAsync(NewTask(project.Value), None))
                .Error
                ?.Kind
        );
        Assert.Equal(
            ErrorKind.NotFound,
            (
                await _store.ReplaceProjectAsync(
                    project.Value with
                    {
                        Title = "Revived?",
                    },
                    project.ETag,
                    None
                )
            )
                .Error
                ?.Kind
        );
        Assert.Equal(
            ErrorKind.NotFound,
            (
                await _store.ReplaceTaskAsync(
                    NewTask(project.Value, "task-0"),
                    "\"any\"",
                    None
                )
            )
                .Error
                ?.Kind
        );
    }

    [Fact]
    public async Task TheLargestProjectDeletesInBatchesTheCosmosLimitAllows()
    {
        Versioned<Project> project = await FullProjectAsync();

        Result deleted = await _store.DeleteProjectAsync(
            Vessels.Nasha,
            project.Value.Id,
            project.ETag,
            None
        );

        Assert.True(deleted.IsSuccess);
        Assert.Equal(0, _documents.Count);
        Assert.Equal(6, _documents.BatchSizes.Count);
        Assert.All(_documents.BatchSizes, size =>
            Assert.InRange(size, 1, ILogbookDocuments.MaxBatchOperations)
        );
    }

    [Fact]
    public async Task AnInterruptedDeleteLooksCompleteAndItsRetryFinishesIt()
    {
        Versioned<Project> project = await FullProjectAsync();
        _documents.FailBatchesAfter = 2;

        await Assert.ThrowsAsync<TimeoutException>(() =>
            _store.DeleteProjectAsync(
                Vessels.Nasha,
                project.Value.Id,
                project.ETag,
                None
            )
        );

        Assert.True(_documents.Count > 1);
        await AssertLooksDeletedAsync(project);

        _documents.FailBatchesAfter = null;
        Result retried = await _store.DeleteProjectAsync(
            Vessels.Nasha,
            project.Value.Id,
            project.ETag,
            None
        );

        Assert.True(retried.IsSuccess);
        Assert.Equal(0, _documents.Count);
    }

    [Fact]
    public async Task SomeoneElsesDeleteOfAnInterruptedProjectFinishesItButIsNotFound()
    {
        Versioned<Project> project = await FullProjectAsync();
        _documents.FailBatchesAfter = 0;
        await Assert.ThrowsAsync<TimeoutException>(() =>
            _store.DeleteProjectAsync(
                Vessels.Nasha,
                project.Value.Id,
                project.ETag,
                None
            )
        );
        _documents.FailBatchesAfter = null;

        Result other = await _store.DeleteProjectAsync(
            Vessels.Nasha,
            project.Value.Id,
            "\"someone-else\"",
            None
        );

        Assert.Equal(ErrorKind.NotFound, other.Error?.Kind);
        Assert.Equal(0, _documents.Count);
    }

    [Fact]
    public async Task CreatingAnInterruptedProjectsIdAgainFinishesTheDeleteFirst()
    {
        Versioned<Project> project = await FullProjectAsync();
        _documents.FailBatchesAfter = 1;
        await Assert.ThrowsAsync<TimeoutException>(() =>
            _store.DeleteProjectAsync(
                Vessels.Nasha,
                project.Value.Id,
                project.ETag,
                None
            )
        );
        _documents.FailBatchesAfter = null;

        Result<Versioned<Project>> recreated = await _store.CreateProjectAsync(
            project.Value with
            {
                Title = "Second attempt",
            },
            None
        );

        Assert.True(recreated.IsSuccess);
        Assert.Empty(
            (
                await _store.ListTasksAsync(
                    Vessels.Nasha,
                    project.Value.Id,
                    None
                )
            ).Value
        );
        Assert.Empty(
            (
                await _store.ListNotesAsync(
                    Vessels.Nasha,
                    project.Value.Id,
                    None
                )
            ).Value
        );
        Assert.Equal(
            "Second attempt",
            (
                await _store.GetProjectAsync(
                    Vessels.Nasha,
                    project.Value.Id,
                    None
                )
            )
                .Value
                .Value
                .Title
        );
    }

    [Fact]
    public async Task AStaleDeleteMarksNothing()
    {
        Versioned<Project> created = (
            await _store.CreateProjectAsync(NewProject(), None)
        ).Value;
        await _store.ReplaceProjectAsync(
            created.Value with
            {
                Title = "Edited",
            },
            created.ETag,
            None
        );

        Result stale = await _store.DeleteProjectAsync(
            Vessels.Nasha,
            created.Value.Id,
            created.ETag,
            None
        );

        Assert.Equal(ErrorKind.Conflict, stale.Error?.Kind);
        JsonObject raw = _documents.Raw(
            Vessels.Nasha,
            CosmosDocumentMapping.ProjectDocumentId(created.Value.Id)
        )!;
        Assert.False(CosmosDocumentMapping.IsDeleting(raw));
    }

    [Fact]
    public async Task ATaskCreatedWhileItsProjectIsDeletedIsTakenBackOut()
    {
        Versioned<Project> project = (
            await _store.CreateProjectAsync(NewProject(), None)
        ).Value;
        // The delete runs after the task's create passed its project check, and
        // sweeps before the task lands or after.
        _documents.AfterCreate = async () =>
            Assert.True(
                (
                    await _store.DeleteProjectAsync(
                        Vessels.Nasha,
                        project.Value.Id,
                        project.ETag,
                        None
                    )
                ).IsSuccess
            );

        Result<Versioned<ProjectTask>> created = await _store.CreateTaskAsync(
            NewTask(project.Value),
            None
        );

        Assert.Equal(ErrorKind.NotFound, created.Error?.Kind);
        Assert.Equal(0, _documents.Count);
    }

    [Fact]
    public async Task ANoteCreatedWhileItsProjectIsBeingDeletedIsTakenBackOut()
    {
        Versioned<Project> project = (
            await _store.CreateProjectAsync(NewProject(), None)
        ).Value;
        await _store.CreateTaskAsync(NewTask(project.Value), None);
        // An interrupted delete: the project is marked, and its sweep fails,
        // while the note lands.
        _documents.FailBatchesAfter = 0;
        _documents.AfterCreate = () =>
            Assert.ThrowsAsync<TimeoutException>(() =>
                _store.DeleteProjectAsync(
                    Vessels.Nasha,
                    project.Value.Id,
                    project.ETag,
                    None
                )
            );

        Result<Versioned<ProjectNote>> created = await _store.CreateNoteAsync(
            NewNote(project.Value, "late-note"),
            None
        );

        Assert.Equal(ErrorKind.NotFound, created.Error?.Kind);
        Assert.Null(
            _documents.Raw(
                Vessels.Nasha,
                CosmosDocumentMapping.NoteDocumentId(
                    project.Value.Id,
                    "late-note"
                )
            )
        );
        Assert.Equal(
            ErrorKind.NotFound,
            (await _store.ListNotesAsync(Vessels.Nasha, project.Value.Id, None))
                .Error
                ?.Kind
        );
    }

    [Theory]
    [InlineData("with/slash")]
    [InlineData("with:colon")]
    [InlineData("with space")]
    [InlineData("")]
    public async Task IdsCosmosCantStoreAreRefusedOrNotFound(string id)
    {
        Project project = (await _store.CreateProjectAsync(NewProject(), None))
            .Value
            .Value;

        Assert.Equal(
            ErrorKind.Validation,
            (await _store.CreateProjectAsync(NewProject(id), None)).Error?.Kind
        );
        Assert.Equal(
            ErrorKind.Validation,
            (await _store.CreateTaskAsync(NewTask(project, id), None))
                .Error
                ?.Kind
        );
        Assert.Equal(
            ErrorKind.Validation,
            (await _store.CreateNoteAsync(NewNote(project, id), None))
                .Error
                ?.Kind
        );
        Assert.Equal(
            ErrorKind.NotFound,
            (await _store.GetProjectAsync(Vessels.Nasha, id, None)).Error?.Kind
        );
        Assert.Equal(
            ErrorKind.NotFound,
            (await _store.GetTaskAsync(Vessels.Nasha, project.Id, id, None))
                .Error
                ?.Kind
        );
        Assert.Equal(
            ErrorKind.NotFound,
            (
                await _store.DeleteNoteAsync(
                    Vessels.Nasha,
                    project.Id,
                    id,
                    "\"1\"",
                    None
                )
            )
                .Error
                ?.Kind
        );
    }

    [Fact]
    public async Task TasksWithTheSameIdInDifferentProjectsAreDifferentRecords()
    {
        Project first = (await _store.CreateProjectAsync(NewProject(), None))
            .Value
            .Value;
        Project second = (await _store.CreateProjectAsync(NewProject(), None))
            .Value
            .Value;

        Assert.True(
            (
                await _store.CreateTaskAsync(NewTask(first, "same"), None)
            ).IsSuccess
        );
        Assert.True(
            (
                await _store.CreateTaskAsync(NewTask(second, "same"), None)
            ).IsSuccess
        );
        Assert.True(
            (
                await _store.CreateNoteAsync(NewNote(first, "same"), None)
            ).IsSuccess
        );
    }

    [Fact]
    public async Task TwoCreatesRacingOnAMarkedIdLeaveExactlyOneProject()
    {
        foreach (int raceIdx in Enumerable.Range(0, 20))
        {
            FakeLogbookDocuments documents = new();
            CosmosLogbookStore store = new(documents, TimeProvider.System);
            Versioned<Project> project = (
                await store.CreateProjectAsync(
                    NewProject($"race-{raceIdx}"),
                    None
                )
            ).Value;
            await store.CreateTaskAsync(NewTask(project.Value), None);
            documents.FailBatchesAfter = 0;
            await Assert.ThrowsAsync<TimeoutException>(() =>
                store.DeleteProjectAsync(
                    Vessels.Nasha,
                    project.Value.Id,
                    project.ETag,
                    None
                )
            );
            documents.FailBatchesAfter = null;

            Result<Versioned<Project>>[] results = await Task.WhenAll(
                Task.Run(() =>
                    store.CreateProjectAsync(
                        project.Value with
                        {
                            Title = "First",
                        },
                        None
                    )
                ),
                Task.Run(() =>
                    store.CreateProjectAsync(
                        project.Value with
                        {
                            Title = "Second",
                        },
                        None
                    )
                )
            );

            Result<Versioned<Project>> winner = Assert.Single(results, result =>
                result.IsSuccess
            );
            Assert.Equal(
                ErrorKind.Validation,
                Assert.Single(results, result => result.IsFailure).Error?.Kind
            );
            Assert.Equal(
                winner.Value,
                (
                    await store.GetProjectAsync(
                        Vessels.Nasha,
                        project.Value.Id,
                        None
                    )
                ).Value
            );
            Assert.Empty(
                (
                    await store.ListTasksAsync(
                        Vessels.Nasha,
                        project.Value.Id,
                        None
                    )
                ).Value
            );
        }
    }

    [Fact]
    public async Task AFinisherHoldingAnOldMarkNeverDeletesTheProjectReCreatedInItsPlace()
    {
        Versioned<Project> project = (
            await _store.CreateProjectAsync(NewProject(), None)
        ).Value;
        await _store.CreateTaskAsync(NewTask(project.Value), None);
        _documents.FailBatchesAfter = 0;
        await Assert.ThrowsAsync<TimeoutException>(() =>
            _store.DeleteProjectAsync(
                Vessels.Nasha,
                project.Value.Id,
                project.ETag,
                None
            )
        );
        _documents.FailBatchesAfter = null;

        // While the retry sweeps, someone else finishes the delete and creates
        // the project again, with a task.
        Versioned<Project>? replacement = null;
        _documents.AfterQuery = async _ =>
        {
            replacement = (
                await _store.CreateProjectAsync(
                    project.Value with
                    {
                        Title = "New",
                    },
                    None
                )
            ).Value;
            await _store.CreateTaskAsync(
                NewTask(replacement.Value, "new-task"),
                None
            );
        };

        Result retried = await _store.DeleteProjectAsync(
            Vessels.Nasha,
            project.Value.Id,
            project.ETag,
            None
        );

        Assert.True(retried.IsSuccess);
        Assert.Equal(
            replacement,
            (
                await _store.GetProjectAsync(
                    Vessels.Nasha,
                    project.Value.Id,
                    None
                )
            ).Value
        );
        Assert.Single(
            (
                await _store.ListTasksAsync(
                    Vessels.Nasha,
                    project.Value.Id,
                    None
                )
            ).Value
        );
    }

    [Fact]
    public async Task ACallerWhoGivesUpAfterTheMarkStillGetsTheDeleteFinished()
    {
        Versioned<Project> project = await FullProjectAsync();
        using CancellationTokenSource caller = new CancellationTokenSource();
        _documents.AfterReplace = () =>
        {
            caller.Cancel();
            return Task.CompletedTask;
        };

        Result deleted = await _store.DeleteProjectAsync(
            Vessels.Nasha,
            project.Value.Id,
            project.ETag,
            caller.Token
        );

        Assert.True(deleted.IsSuccess);
        Assert.Equal(0, _documents.Count);
    }

    [Fact]
    public async Task AListThatADeleteSweptHalfwayIsNotFound()
    {
        Versioned<Project> project = await FullProjectAsync();
        _documents.AfterQuery = async query =>
        {
            if (query.Kind == LogbookQueryKind.Notes)
            {
                await _store.DeleteProjectAsync(
                    Vessels.Nasha,
                    project.Value.Id,
                    project.ETag,
                    None
                );
            }
        };

        Result<IReadOnlyList<Versioned<ProjectNote>>> listed =
            await _store.ListNotesAsync(Vessels.Nasha, project.Value.Id, None);

        Assert.Equal(ErrorKind.NotFound, listed.Error?.Kind);
    }

    [Fact]
    public async Task AnUnusableIfMatchNeverReachesCosmos()
    {
        Project project = NewProject();
        int before = _documents.Calls;

        Assert.Equal(
            ErrorKind.Conflict,
            (await _store.ReplaceProjectAsync(project, "*", None)).Error?.Kind
        );
        Assert.Equal(
            ErrorKind.Conflict,
            (
                await _store.DeleteProjectAsync(
                    Vessels.Nasha,
                    project.Id,
                    " ",
                    None
                )
            )
                .Error
                ?.Kind
        );
        Assert.Equal(
            ErrorKind.Conflict,
            (await _store.ReplaceTaskAsync(NewTask(project), null!, None))
                .Error
                ?.Kind
        );
        Assert.Equal(
            ErrorKind.Conflict,
            (
                await _store.DeleteNoteAsync(
                    Vessels.Nasha,
                    project.Id,
                    "n1",
                    string.Empty,
                    None
                )
            )
                .Error
                ?.Kind
        );
        Assert.Equal(before, _documents.Calls);
    }

    [Fact]
    public async Task ETagsAreCosmosETags()
    {
        Versioned<Project> created = (
            await _store.CreateProjectAsync(NewProject(), None)
        ).Value;

        JsonObject raw = _documents.Raw(
            Vessels.Nasha,
            CosmosDocumentMapping.ProjectDocumentId(created.Value.Id)
        )!;

        Assert.Equal((string?)raw["_etag"], created.ETag);
    }

    // The cost of a page doesn't grow with the number of projects shown.
    [Fact]
    public async Task ManyProjectsTasksAndNoteTalliesAreOneQueryEach()
    {
        List<Project> projects = new();
        foreach (int projectIdx in Enumerable.Range(0, 30))
        {
            Project project = (
                await _store.CreateProjectAsync(NewProject(), None)
            )
                .Value
                .Value;
            await _store.CreateTaskAsync(NewTask(project), None);
            await _store.CreateNoteAsync(NewNote(project), None);
            projects.Add(project);
        }

        List<string> ids = projects.Select(project => project.Id).ToList();
        int before = _documents.Calls;
        IReadOnlyDictionary<
            string,
            IReadOnlyList<Versioned<ProjectTask>>
        > tasks = await _store.ListTasksOfProjectsAsync(
            Vessels.Nasha,
            ids,
            None
        );
        int afterTasks = _documents.Calls;
        IReadOnlyDictionary<string, NoteTally> tallies =
            await _store.TallyNotesAsync(Vessels.Nasha, ids, None);
        int afterTallies = _documents.Calls;

        Assert.Equal(1, afterTasks - before);
        Assert.Equal(1, afterTallies - afterTasks);
        Assert.All(ids, id => Assert.Single(tasks[id]));
        Assert.All(ids, id => Assert.Equal(1, tallies[id].Notes));
    }

    [Fact]
    public async Task AFirstPageThatHoldsTheWholeSectionNeedsNoOrderingRead()
    {
        foreach (int projectIdx in Enumerable.Range(0, 5))
        {
            await _store.CreateProjectAsync(NewProject(), None);
        }

        ProjectFilter filter = ProjectSections.FilterOf(ProjectSection.Planned);
        int before = _documents.Calls;
        ProjectPage all = await _store.QueryProjectsAsync(
            Vessels.Nasha,
            new ProjectPageRequest(
                filter,
                ProjectOrder.PriorityThenUpdatedDesc,
                10
            ),
            None
        );
        int allCalls = _documents.Calls - before;
        before = _documents.Calls;
        ProjectPage partial = await _store.QueryProjectsAsync(
            Vessels.Nasha,
            new ProjectPageRequest(
                filter,
                ProjectOrder.PriorityThenUpdatedDesc,
                2
            ),
            None
        );
        int partialCalls = _documents.Calls - before;

        // A count and one read of the documents, against a count, the ordering
        // rows and the page's documents.
        Assert.Equal((5, null), (all.Items.Count, all.Next));
        Assert.Equal(2, allCalls);
        Assert.Equal((2, 5), (partial.Items.Count, partial.Total));
        Assert.NotNull(partial.Next);
        Assert.Equal(3, partialCalls);
    }
}
