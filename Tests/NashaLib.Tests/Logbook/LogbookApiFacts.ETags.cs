/*
 * Module Name
 *
 *      LogbookApiFacts.ETags.cs
 *
 * Abstract
 *
 *      LogbookApi ETag, If-Match, 412 and concurrent-edit facts (part of
 *      LogbookApiFacts).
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
using NashaApi.Apis;
using NashaLib.Common;
using NashaLib.Logbook;
using Xunit;
using F = NashaLib.Tests.LogbookApiFixture;

namespace NashaLib.Tests;

public partial class LogbookApiFacts
{
    // ---- ETags, If-Match and 412 ----

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("*")]
    [InlineData(null)]
    public async Task WritesWithoutAnETagAreA400(string? ifMatch)
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        LogbookApi api = fixture.Api;

        List<Result> results = new()
        {
            await api.UpdateProjectAsync(
                F.Editor,
                new UpdateProjectCommand(
                    seed.ProjectRef,
                    F.ProjectRequest(),
                    ifMatch!
                ),
                None
            ),
            await api.DeleteProjectAsync(
                F.Editor,
                new DeleteProjectCommand(seed.ProjectRef, ifMatch!),
                None
            ),
            await api.UpdateTaskAsync(
                F.Editor,
                new UpdateTaskCommand(seed.TaskRef, F.TaskRequest(), ifMatch!),
                None
            ),
            await api.DeleteTaskAsync(
                F.Editor,
                new DeleteTaskCommand(seed.TaskRef, ifMatch!),
                None
            ),
            await api.UpdateNoteAsync(
                F.Editor,
                new UpdateNoteCommand(
                    seed.NoteRef,
                    new ProjectNoteUpdateRequest("x"),
                    ifMatch!
                ),
                None
            ),
            await api.DeleteNoteAsync(
                F.Editor,
                new DeleteNoteCommand(seed.NoteRef, ifMatch!),
                None
            ),
        };

        Assert.All(results, result =>
            Assert.Equal(ErrorKind.Validation, result.Error?.Kind)
        );
        Assert.Empty(fixture.Audit.Entries);
    }

    [Fact]
    public async Task AStaleETagIsA412AndChangesNothing()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        LogbookApi api = fixture.Api;
        const string Stale = "\"999\"";

        List<Result> results = new()
        {
            await api.UpdateProjectAsync(
                F.Editor,
                new UpdateProjectCommand(
                    seed.ProjectRef,
                    F.ProjectRequest(),
                    Stale
                ),
                None
            ),
            await api.DeleteProjectAsync(
                F.Editor,
                new DeleteProjectCommand(seed.ProjectRef, Stale),
                None
            ),
            await api.UpdateTaskAsync(
                F.Editor,
                new UpdateTaskCommand(seed.TaskRef, F.TaskRequest(), Stale),
                None
            ),
            await api.DeleteTaskAsync(
                F.Editor,
                new DeleteTaskCommand(seed.TaskRef, Stale),
                None
            ),
            await api.UpdateNoteAsync(
                F.Editor,
                new UpdateNoteCommand(
                    seed.NoteRef,
                    new ProjectNoteUpdateRequest("x"),
                    Stale
                ),
                None
            ),
            await api.DeleteNoteAsync(
                F.Editor,
                new DeleteNoteCommand(seed.NoteRef, Stale),
                None
            ),
        };

        Assert.All(results, result =>
            Assert.Equal(ErrorKind.Conflict, result.Error?.Kind)
        );
        Assert.All(results, result =>
            Assert.Equal(
                412,
                NashaApi.Helpers.ApiProblems.StatusCodeFor(
                    result.Error!,
                    signedIn: true
                )
            )
        );
        Assert.Equal(
            seed.Project,
            (
                await fixture.Store.GetProjectAsync(
                    Vessels.Nasha,
                    seed.Project.Value.Id,
                    None
                )
            ).Value
        );
        Assert.Equal(
            seed.Task,
            (
                await fixture.Store.GetTaskAsync(
                    Vessels.Nasha,
                    seed.Project.Value.Id,
                    seed.Task.Value.Id,
                    None
                )
            ).Value
        );
        Assert.Equal(
            seed.Note,
            (
                await fixture.Store.GetNoteAsync(
                    Vessels.Nasha,
                    seed.Project.Value.Id,
                    seed.Note.Value.Id,
                    None
                )
            ).Value
        );
        Assert.Empty(fixture.Audit.Entries);
    }

    // A stale edit is a 412 even when its body is also invalid: reloading comes
    // first.
    [Fact]
    public async Task AStaleETagWinsOverAnInvalidBody()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();

        Result<ProjectResponse> result = await fixture.Api.UpdateProjectAsync(
            F.Editor,
            new UpdateProjectCommand(
                seed.ProjectRef,
                F.ProjectRequest() with
                {
                    Title = "",
                },
                "\"999\""
            ),
            None
        );

        Assert.Equal(ErrorKind.Conflict, result.Error?.Kind);
    }

    [Fact]
    public async Task TheETagFromOneWriteIsTheOneForTheNext()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();

        ProjectTaskResponse first = (
            await fixture.Api.UpdateTaskAsync(
                F.Editor,
                new UpdateTaskCommand(
                    seed.TaskRef,
                    F.TaskRequest(),
                    seed.Task.ETag
                ),
                None
            )
        ).Value;
        Result<ProjectTaskResponse> second = await fixture.Api.UpdateTaskAsync(
            F.Editor,
            new UpdateTaskCommand(
                seed.TaskRef,
                F.TaskRequest() with
                {
                    Status = ProjectTaskStatus.Done,
                },
                first.Etag
            ),
            None
        );
        Result<ProjectTaskResponse> replayed =
            await fixture.Api.UpdateTaskAsync(
                F.Editor,
                new UpdateTaskCommand(
                    seed.TaskRef,
                    F.TaskRequest(),
                    first.Etag
                ),
                None
            );

        Assert.True(second.IsSuccess);
        Assert.Equal(ErrorKind.Conflict, replayed.Error?.Kind);
    }

    // ---- Concurrency ----

    [Fact]
    public async Task OfTwoEditsFromTheSameReadOnlyOneWins()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        UpdateProjectCommand command = new(
            seed.ProjectRef,
            F.ProjectRequest(),
            seed.Project.ETag
        );

        Result<ProjectResponse>[] results = await Task.WhenAll(
            Enumerable
                .Range(0, 8)
                .Select(_ =>
                    Task.Run(() =>
                        fixture.Api.UpdateProjectAsync(F.Editor, command, None)
                    )
                )
        );

        Assert.Single(results, result => result.IsSuccess);
        Assert.All(results.Where(result => result.IsFailure), result =>
            Assert.Equal(ErrorKind.Conflict, result.Error?.Kind)
        );
        Assert.Single(fixture.Audit.Entries);
    }

    [Fact]
    public async Task ConcurrentCreatesEachGetTheirOwnIdAndAuditEntry()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();

        Result<ProjectNoteResponse>[] notes = await Task.WhenAll(
            Enumerable
                .Range(0, 25)
                .Select(noteIdx =>
                    Task.Run(() =>
                        fixture.Api.CreateNoteAsync(
                            F.Editor,
                            new CreateNoteCommand(
                                seed.ProjectRef,
                                F.NoteRequest($"Entry {noteIdx}")
                            ),
                            None
                        )
                    )
                )
        );

        Assert.All(notes, note => Assert.True(note.IsSuccess));
        Assert.Equal(
            25,
            notes.Select(note => note.Value.Id).Distinct().Count()
        );
        Assert.Equal(25, fixture.Audit.Entries.Count);
    }
}
