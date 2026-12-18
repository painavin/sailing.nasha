/*
 * Module Name
 *
 *      LogbookApiFacts.Tasks.cs
 *
 * Reference
 *
 *      docs/architecture/boat/vessels.md section 1
 *
 * Abstract
 *
 *      LogbookApi task facts, including reaching tasks and notes only through
 *      their own parent (part of LogbookApiFacts).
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
using NashaApi.Helpers;
using NashaLib.Common;
using Xunit;
using F = NashaLib.Tests.LogbookApiFixture;

namespace NashaLib.Tests;

public partial class LogbookApiFacts
{
    // ---- Cross-parent reach ----

    public static TheoryData<
        string,
        string
    > TaskAndNoteWritesThroughTheWrongParent()
    {
        TheoryData<string, string> data = new();
        foreach (
            string? write in new[]
            {
                "UpdateTask",
                "DeleteTask",
                "UpdateNote",
                "DeleteNote",
            }
        )
        {
            data.Add(write, "project");
            data.Add(write, "vessel");
        }

        return data;
    }

    // The right id and ETag through another project or vessel is a 404, and
    // nothing changes.
    [Theory]
    [MemberData(nameof(TaskAndNoteWritesThroughTheWrongParent))]
    public async Task TasksAndNotesCantBeReachedThroughTheWrongParent(
        string write,
        string wrong
    )
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        LogbookSeed other = await fixture.SeedAsync();
        await fixture.SeedAsync(Vessels.Sim);
        LogbookApi api = fixture.Api;
        NashaPrincipal owner = F.Owner;
        TaskRef ViaWrongParent(TaskRef task) =>
            wrong == "project"
                ? task with
                {
                    ProjectId = other.Project.Value.Id,
                }
                : task with
                {
                    VesselId = Vessels.Sim,
                };
        NoteRef ViaWrongNoteParent(NoteRef note) =>
            wrong == "project"
                ? note with
                {
                    ProjectId = other.Project.Value.Id,
                }
                : note with
                {
                    VesselId = Vessels.Sim,
                };

        Result result = write switch
        {
            "UpdateTask" => await api.UpdateTaskAsync(
                owner,
                new UpdateTaskCommand(
                    ViaWrongParent(seed.TaskRef),
                    F.TaskRequest(),
                    seed.Task.ETag
                ),
                None
            ),
            "DeleteTask" => await api.DeleteTaskAsync(
                owner,
                new DeleteTaskCommand(
                    ViaWrongParent(seed.TaskRef),
                    seed.Task.ETag
                ),
                None
            ),
            "UpdateNote" => await api.UpdateNoteAsync(
                owner,
                new UpdateNoteCommand(
                    ViaWrongNoteParent(seed.NoteRef),
                    new ProjectNoteUpdateRequest("Moved?"),
                    seed.Note.ETag
                ),
                None
            ),
            "DeleteNote" => await api.DeleteNoteAsync(
                owner,
                new DeleteNoteCommand(
                    ViaWrongNoteParent(seed.NoteRef),
                    seed.Note.ETag
                ),
                None
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(write)),
        };

        Assert.Equal(ErrorKind.NotFound, result.Error?.Kind);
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

    [Fact]
    public async Task TasksAndNotesAreOnlyReadThroughTheirOwnProjectAndVessel()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        LogbookSeed other = await fixture.SeedAsync();
        LogbookSeed sim = await fixture.SeedAsync(Vessels.Sim);

        ProjectDetailResponse otherDetail = (
            await fixture.Api.GetProjectAsync(F.Owner, other.ProjectRef, None)
        ).Value;
        ProjectNoteListResponse otherNotes = (
            await fixture.Api.ListNotesAsync(F.Owner, other.ProjectRef, None)
        ).Value;
        ProjectDetailResponse simDetail = (
            await fixture.Api.GetProjectAsync(F.Owner, sim.ProjectRef, None)
        ).Value;
        Result<ProjectNoteListResponse> crossVesselNotes =
            await fixture.Api.ListNotesAsync(
                F.Owner,
                seed.ProjectRef with
                {
                    VesselId = Vessels.Sim,
                },
                None
            );

        Assert.Equal(
            [other.Task.Value.Id],
            otherDetail.Tasks.Select(task => task.Id)
        );
        Assert.Equal(
            [other.Note.Value.Id],
            otherNotes.Notes.Select(note => note.Id)
        );
        Assert.Equal(
            [sim.Task.Value.Id],
            simDetail.Tasks.Select(task => task.Id)
        );
        Assert.Equal(
            [sim.Note.Value.Id],
            simDetail.LatestNotes.Select(note => note.Id)
        );
        Assert.Equal(ErrorKind.NotFound, crossVesselNotes.Error?.Kind);
    }

    // ---- Tasks ----

    [Fact]
    public async Task ATaskBelongsToItsProjectAndIsShownInTheDetail()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();

        ProjectTaskResponse task = (
            await fixture.Api.CreateTaskAsync(
                F.Editor,
                new CreateTaskCommand(seed.ProjectRef, F.TaskRequest()),
                None
            )
        ).Value;
        ProjectDetailResponse detail = (
            await fixture.Api.GetProjectAsync(F.Crew, seed.ProjectRef, None)
        ).Value;

        Assert.Equal(seed.Project.Value.Id, task.ProjectId);
        Assert.Equal(F.Now, task.UpdatedAt);
        // Guid v7 orders by millisecond only, so two tasks made in the same
        // millisecond may list either way.
        Assert.Equal(
            new[] { seed.Task.Value.Id, task.Id }.Order(StringComparer.Ordinal),
            detail.Tasks.Select(item => item.Id).Order(StringComparer.Ordinal)
        );
    }
}
