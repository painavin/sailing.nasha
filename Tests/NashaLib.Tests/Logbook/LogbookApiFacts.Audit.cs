/*
 * Module Name
 *
 *      LogbookApiFacts.Audit.cs
 *
 * Reference
 *
 *      docs/architecture/common/security.md section 1
 *      docs/architecture/common/storage.md section 2
 *      docs/architecture/common/observability.md section 1
 *
 * Abstract
 *
 *      LogbookApi audit facts: an entry on every write and a failed append as a
 *      500 (part of LogbookApiFacts).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Logbook;
using Xunit;
using F = NashaLib.Tests.LogbookApiFixture;

namespace NashaLib.Tests;

public partial class LogbookApiFacts
{
    // ---- Audit ----

    [Fact]
    public async Task EveryWriteIsAuditedWithItsActionActorAndTarget()
    {
        F fixture = new();
        LogbookApi api = fixture.Api;
        NashaPrincipal editor = F.Editor;

        ProjectResponse project = (
            await api.CreateProjectAsync(
                editor,
                new CreateProjectCommand(Vessels.Nasha, F.ProjectRequest()),
                None
            )
        ).Value;
        ProjectRef projectRef = new(Vessels.Nasha, project.Id);
        ProjectResponse updatedProject = (
            await api.UpdateProjectAsync(
                editor,
                new UpdateProjectCommand(
                    projectRef,
                    F.ProjectRequest() with
                    {
                        Status = ProjectStatus.Blocked,
                        BlockedReason = "Parts",
                    },
                    project.Etag
                ),
                None
            )
        ).Value;
        ProjectTaskResponse task = (
            await api.CreateTaskAsync(
                editor,
                new CreateTaskCommand(projectRef, F.TaskRequest()),
                None
            )
        ).Value;
        TaskRef taskRef = new(Vessels.Nasha, project.Id, task.Id);
        ProjectTaskResponse updatedTask = (
            await api.UpdateTaskAsync(
                editor,
                new UpdateTaskCommand(
                    taskRef,
                    F.TaskRequest(F.KeyOf(F.EditorId)),
                    task.Etag
                ),
                None
            )
        ).Value;
        await api.DeleteTaskAsync(
            editor,
            new DeleteTaskCommand(taskRef, updatedTask.Etag),
            None
        );
        ProjectNoteResponse note = (
            await api.CreateNoteAsync(
                editor,
                new CreateNoteCommand(projectRef, F.NoteRequest()),
                None
            )
        ).Value;
        NoteRef noteRef = new(Vessels.Nasha, project.Id, note.Id);
        ProjectNoteResponse updatedNote = (
            await api.UpdateNoteAsync(
                editor,
                new UpdateNoteCommand(
                    noteRef,
                    new ProjectNoteUpdateRequest("Changed."),
                    note.Etag
                ),
                None
            )
        ).Value;
        await api.DeleteNoteAsync(
            editor,
            new DeleteNoteCommand(noteRef, updatedNote.Etag),
            None
        );
        await api.DeleteProjectAsync(
            editor,
            new DeleteProjectCommand(projectRef, updatedProject.Etag),
            None
        );

        IReadOnlyList<AuditEntry> entries = fixture.Audit.Entries;
        Assert.Equal(
            [
                AuditActions.ProjectCreate,
                AuditActions.ProjectUpdate,
                AuditActions.TaskCreate,
                AuditActions.TaskUpdate,
                AuditActions.TaskDelete,
                AuditActions.NoteCreate,
                AuditActions.NoteUpdate,
                AuditActions.NoteDelete,
                AuditActions.ProjectDelete,
            ],
            entries.Select(entry => entry.Action)
        );
        Assert.Equal(
            [
                project.Id,
                project.Id,
                task.Id,
                task.Id,
                task.Id,
                note.Id,
                note.Id,
                note.Id,
                project.Id,
            ],
            entries.Select(entry => entry.TargetId)
        );
        Assert.Equal(
            [
                "project",
                "project",
                "task",
                "task",
                "task",
                "note",
                "note",
                "note",
                "project",
            ],
            entries.Select(entry => entry.TargetType)
        );
        Assert.All(entries, entry =>
        {
            Assert.Equal(F.EditorId.ToString("D"), entry.Actor);
            Assert.Equal(Vessels.Nasha, entry.VesselId);
            Assert.Equal(F.Now, entry.At);
        });
        Assert.Equal(["status", "blockedReason"], entries[1].ChangedFields);
        Assert.Equal(["assignedTo"], entries[3].ChangedFields);
        Assert.Equal(["text"], entries[6].ChangedFields);
        Assert.Empty(entries[8].ChangedFields);
    }

    [Fact]
    public async Task ACreateListsTheFieldsItSet()
    {
        F fixture = new();

        await fixture.Api.CreateProjectAsync(
            F.Editor,
            new CreateProjectCommand(
                Vessels.Nasha,
                F.ProjectRequest(new ProjectMoney(1m))
            ),
            None
        );

        Assert.Equal(
            [
                "title",
                "description",
                "category",
                "priority",
                "status",
                "startDate",
                "dueDate",
                "money",
            ],
            Assert.Single(fixture.Audit.Entries).ChangedFields
        );
    }

    // Names of what changed, never the values: no titles, note text, money or
    // object ids of others.
    [Fact]
    public async Task AuditEntriesCarryFieldNamesNeverValues()
    {
        F fixture = new();
        ProjectRequest request = F.ProjectRequest(
            new ProjectMoney(98765.43m)
        ) with
        {
            Title = "Secret refit",
            Description = "Private words",
        };

        ProjectResponse project = (
            await fixture.Api.CreateProjectAsync(
                F.Owner,
                new CreateProjectCommand(Vessels.Nasha, request),
                None
            )
        ).Value;
        await fixture.Api.CreateNoteAsync(
            F.Owner,
            new CreateNoteCommand(
                new ProjectRef(Vessels.Nasha, project.Id),
                F.NoteRequest("Diary entry text")
            ),
            None
        );

        string json = JsonSerializer.Serialize(fixture.Audit.Entries, _web);
        foreach (
            string? value in new[]
            {
                "Secret refit",
                "Private words",
                "98765",
                "12.34",
                "Diary entry text",
                "Plumbing",
                "navin",
            }
        )
        {
            Assert.DoesNotContain(value, json, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task ANoOpUpdateIsStillAuditedWithNothingChanged()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();

        await fixture.Api.UpdateNoteAsync(
            F.Editor,
            new UpdateNoteCommand(
                seed.NoteRef,
                new ProjectNoteUpdateRequest(seed.Note.Value.Text),
                seed.Note.ETag
            ),
            None
        );

        Assert.Empty(Assert.Single(fixture.Audit.Entries).ChangedFields);
    }

    public static TheoryData<string> EveryWrite() =>
        [
            "CreateProject",
            "UpdateProject",
            "DeleteProject",
            "CreateTask",
            "UpdateTask",
            "DeleteTask",
            "CreateNote",
            "UpdateNote",
            "DeleteNote",
        ];

    // Each write as an Editor on the seed, given the request token.
    private static Func<CancellationToken, Task<Result>> Write(
        F fixture,
        LogbookSeed seed,
        string write
    )
    {
        LogbookApi api = fixture.Api;
        NashaPrincipal editor = F.Editor;
        return write switch
        {
            "CreateProject" => async token =>
                await api.CreateProjectAsync(
                    editor,
                    new CreateProjectCommand(Vessels.Nasha, F.ProjectRequest()),
                    token
                ),
            "UpdateProject" => async token =>
                await api.UpdateProjectAsync(
                    editor,
                    new UpdateProjectCommand(
                        seed.ProjectRef,
                        F.ProjectRequest(),
                        seed.Project.ETag
                    ),
                    token
                ),
            "DeleteProject" => async token =>
                await api.DeleteProjectAsync(
                    editor,
                    new DeleteProjectCommand(
                        seed.ProjectRef,
                        seed.Project.ETag
                    ),
                    token
                ),
            "CreateTask" => async token =>
                await api.CreateTaskAsync(
                    editor,
                    new CreateTaskCommand(seed.ProjectRef, F.TaskRequest()),
                    token
                ),
            "UpdateTask" => async token =>
                await api.UpdateTaskAsync(
                    editor,
                    new UpdateTaskCommand(
                        seed.TaskRef,
                        F.TaskRequest(),
                        seed.Task.ETag
                    ),
                    token
                ),
            "DeleteTask" => async token =>
                await api.DeleteTaskAsync(
                    editor,
                    new DeleteTaskCommand(seed.TaskRef, seed.Task.ETag),
                    token
                ),
            "CreateNote" => async token =>
                await api.CreateNoteAsync(
                    editor,
                    new CreateNoteCommand(
                        seed.ProjectRef,
                        F.NoteRequest("Secret note")
                    ),
                    token
                ),
            "UpdateNote" => async token =>
                await api.UpdateNoteAsync(
                    editor,
                    new UpdateNoteCommand(
                        seed.NoteRef,
                        new ProjectNoteUpdateRequest("Secret note"),
                        seed.Note.ETag
                    ),
                    token
                ),
            "DeleteNote" => async token =>
                await api.DeleteNoteAsync(
                    editor,
                    new DeleteNoteCommand(seed.NoteRef, seed.Note.ETag),
                    token
                ),
            _ => throw new ArgumentOutOfRangeException(nameof(write)),
        };
    }

    // Fail loudly: the exception reaches the host, which answers 500; it is
    // logged at Error, without values.
    [Theory]
    [MemberData(nameof(EveryWrite))]
    public async Task AFailedAuditAppendThrowsAndIsLoggedAtError(string write)
    {
        F fixture = new(new ThrowingAuditLog());
        LogbookSeed seed = await fixture.SeedAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Write(fixture, seed, write)(None)
        );

        // The step line is Information; the failed append is the one error.
        FakeLogRecord record = Assert.Single(
            fixture.Logger.Collector.GetSnapshot(),
            candidate => candidate.Level >= LogLevel.Warning
        );
        Assert.Equal(LogLevel.Error, record.Level);
        Assert.NotNull(record.Exception);
        Assert.DoesNotContain(
            "Secret",
            record.Message,
            StringComparison.Ordinal
        );
    }

    // A caller who disconnects after the store write (their token cancelled)
    // still leaves the write audited.
    [Theory]
    [MemberData(nameof(EveryWrite))]
    public async Task ACancelledRequestAfterTheWriteIsStillAudited(string write)
    {
        CancellationRespectingAuditLog audit = new();
        F fixture = new(audit);
        LogbookSeed seed = await fixture.SeedAsync();
        using CancellationTokenSource disconnected =
            new CancellationTokenSource();
        await disconnected.CancelAsync();

        Result result = await Write(fixture, seed, write)(disconnected.Token);

        Assert.True(result.IsSuccess, result.ToString());
        Assert.Single(audit.Inner.Entries);
    }
}
