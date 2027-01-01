/*
 * Module Name
 *
 *      LogbookApiFacts.ProjectBump.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 5
 *
 * Abstract
 *
 *      LogbookApi facts: creating or editing a note or a task moves the
 *      project's UpdatedAt (part of LogbookApiFacts).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using NashaApi.Apis;
using NashaLib.Common;
using NashaLib.Logbook;
using Xunit;
using F = NashaLib.Tests.LogbookApiFixture;

namespace NashaLib.Tests;

// Fails or conflicts the first replaces of a project, as a store would.
public class ProjectReplaceFaultStore : DispatchProxy
{
    public ILogbookStore Inner { get; set; } = null!;

    public int ConflictsLeft { get; set; }

    public bool Throws { get; set; }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod?.Name == nameof(ILogbookStore.ReplaceProjectAsync))
        {
            if (Throws)
            {
                throw new InvalidOperationException("The store refused.");
            }

            if (ConflictsLeft > 0)
            {
                ConflictsLeft--;
                Result<Versioned<Project>> conflict = Error.Conflict("Stale.");
                return Task.FromResult(conflict);
            }
        }

        return targetMethod?.Invoke(Inner, args);
    }
}

public partial class LogbookApiFacts
{
    // ---- A note or task write moves the project up ----

    private static readonly TimeSpan _later = TimeSpan.FromHours(3);

    private static async Task<DateTimeOffset> ProjectUpdatedAtAsync(
        F fixture,
        LogbookSeed seed
    ) =>
        (
            await fixture.Store.GetProjectAsync(
                Vessels.Nasha,
                seed.Project.Value.Id,
                None
            )
        )
            .Value
            .Value
            .Stamp
            .UpdatedAt;

    [Fact]
    public async Task ACreatedNoteMovesTheProjectUp()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        LogbookSeed other = await fixture.SeedAsync();
        fixture.Clock.Advance(_later);

        Result<ProjectNoteResponse> created = await fixture.Api.CreateNoteAsync(
            F.Editor,
            new CreateNoteCommand(seed.ProjectRef, F.NoteRequest()),
            None
        );

        Assert.True(created.IsSuccess);
        Assert.Equal(
            F.Now + _later,
            await ProjectUpdatedAtAsync(fixture, seed)
        );
        Assert.Equal(
            seed.Project.Value.Stamp.UpdatedBy,
            (
                await fixture.Store.GetProjectAsync(
                    Vessels.Nasha,
                    seed.Project.Value.Id,
                    None
                )
            )
                .Value
                .Value
                .Stamp
                .UpdatedBy
        );
        DashboardResponse dashboard = (
            await fixture.Api.GetDashboardAsync(F.Crew, Vessels.Nasha, None)
        ).Value;
        DashboardPanelResponse recent = dashboard.Panels.Single(panel =>
            panel.Panel == DashboardPanel.RecentlyUpdated
        );
        Assert.Equal(seed.Project.Value.Id, recent.Projects[0].Id);
        Assert.Contains(recent.Projects, project =>
            project.Id == other.Project.Value.Id
        );
    }

    [Fact]
    public async Task AnEditedNoteMovesTheProjectUp()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        fixture.Clock.Advance(_later);

        Result<ProjectNoteResponse> updated = await fixture.Api.UpdateNoteAsync(
            F.Editor,
            new UpdateNoteCommand(
                seed.NoteRef,
                new ProjectNoteUpdateRequest("Changed."),
                seed.Note.ETag
            ),
            None
        );

        Assert.True(updated.IsSuccess);
        Assert.Equal(
            F.Now + _later,
            await ProjectUpdatedAtAsync(fixture, seed)
        );
    }

    [Fact]
    public async Task ACreatedOrEditedTaskMovesTheProjectUp()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        fixture.Clock.Advance(_later);

        ProjectTaskResponse task = (
            await fixture.Api.CreateTaskAsync(
                F.Editor,
                new CreateTaskCommand(seed.ProjectRef, F.TaskRequest()),
                None
            )
        ).Value;
        Assert.Equal(
            F.Now + _later,
            await ProjectUpdatedAtAsync(fixture, seed)
        );

        fixture.Clock.Advance(_later);
        Result<ProjectTaskResponse> updated = await fixture.Api.UpdateTaskAsync(
            F.Editor,
            new UpdateTaskCommand(
                new TaskRef(Vessels.Nasha, seed.Project.Value.Id, task.Id),
                F.TaskRequest(F.KeyOf(F.EditorId)),
                task.Etag
            ),
            None
        );

        Assert.True(updated.IsSuccess);
        Assert.Equal(
            F.Now + _later + _later,
            await ProjectUpdatedAtAsync(fixture, seed)
        );
    }

    [Fact]
    public async Task DeletingANoteOrTaskDoesNotMoveTheProject()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        DateTimeOffset before = await ProjectUpdatedAtAsync(fixture, seed);
        fixture.Clock.Advance(_later);

        Result deleted = await fixture.Api.DeleteNoteAsync(
            F.Editor,
            new DeleteNoteCommand(seed.NoteRef, seed.Note.ETag),
            None
        );

        Assert.True(deleted.IsSuccess);
        Assert.Equal(before, await ProjectUpdatedAtAsync(fixture, seed));
    }

    [Fact]
    public async Task TheProjectsStampNeverMovesBackwards()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        DateTimeOffset before = await ProjectUpdatedAtAsync(fixture, seed);
        fixture.Clock.Advance(TimeSpan.FromDays(-30));

        Result<ProjectNoteResponse> created = await fixture.Api.CreateNoteAsync(
            F.Editor,
            new CreateNoteCommand(seed.ProjectRef, F.NoteRequest()),
            None
        );

        Assert.True(created.IsSuccess);
        Assert.Equal(before, await ProjectUpdatedAtAsync(fixture, seed));
    }

    [Fact]
    public async Task AProjectEditAfterABumpNeedsTheNewETag()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        string stale = seed.Project.ETag;
        fixture.Clock.Advance(_later);
        await fixture.Api.CreateNoteAsync(
            F.Editor,
            new CreateNoteCommand(seed.ProjectRef, F.NoteRequest()),
            None
        );

        // The site reloads after its own writes, so it holds the new etag.
        Result<ProjectResponse> refused = await fixture.Api.UpdateProjectAsync(
            F.Editor,
            new UpdateProjectCommand(
                seed.ProjectRef,
                F.ProjectRequest(),
                stale
            ),
            None
        );
        string fresh = (
            await fixture.Store.GetProjectAsync(
                Vessels.Nasha,
                seed.Project.Value.Id,
                None
            )
        )
            .Value
            .ETag;
        Result<ProjectResponse> allowed = await fixture.Api.UpdateProjectAsync(
            F.Editor,
            new UpdateProjectCommand(
                seed.ProjectRef,
                F.ProjectRequest(),
                fresh
            ),
            None
        );

        Assert.Equal(ErrorKind.Conflict, refused.Error!.Kind);
        Assert.True(allowed.IsSuccess);
    }

    private static (F Fixture, ProjectReplaceFaultStore Fault) FaultyFixture()
    {
        InMemoryLogbookStore inner = new();
        ILogbookStore proxy = DispatchProxy.Create<
            ILogbookStore,
            ProjectReplaceFaultStore
        >();
        ProjectReplaceFaultStore fault = (ProjectReplaceFaultStore)proxy;
        fault.Inner = inner;
        return (new F(store: proxy), fault);
    }

    [Fact]
    public async Task ABumpThatConflictsTwiceIsReadAndTriedAgain()
    {
        (F fixture, ProjectReplaceFaultStore fault) = FaultyFixture();
        LogbookSeed seed = await fixture.SeedAsync();
        fault.ConflictsLeft = 2;
        fixture.Clock.Advance(_later);

        Result<ProjectNoteResponse> created = await fixture.Api.CreateNoteAsync(
            F.Editor,
            new CreateNoteCommand(seed.ProjectRef, F.NoteRequest()),
            None
        );

        Assert.True(created.IsSuccess);
        Assert.Equal(
            F.Now + _later,
            await ProjectUpdatedAtAsync(fixture, seed)
        );
    }

    [Theory]
    [InlineData(3, false)]
    [InlineData(0, true)]
    public async Task ABumpThatFailsStillReturnsTheNoteAndWarns(
        int conflicts,
        bool throws
    )
    {
        (F fixture, ProjectReplaceFaultStore fault) = FaultyFixture();
        LogbookSeed seed = await fixture.SeedAsync();
        DateTimeOffset before = await ProjectUpdatedAtAsync(fixture, seed);
        fault.ConflictsLeft = conflicts;
        fault.Throws = throws;
        fixture.Clock.Advance(_later);

        Result<ProjectNoteResponse> created = await fixture.Api.CreateNoteAsync(
            F.Editor,
            new CreateNoteCommand(seed.ProjectRef, F.NoteRequest()),
            None
        );

        Assert.True(created.IsSuccess);
        Assert.Equal(before, await ProjectUpdatedAtAsync(fixture, seed));
        Assert.Contains(fixture.Logger.Collector.GetSnapshot(), record =>
            record.Level == LogLevel.Warning
        );
        Assert.Single(fixture.Audit.Entries, entry =>
            entry.Action == AuditActions.NoteCreate
        );
    }

    [Fact]
    public async Task ABumpAddsNoAuditEntryOfItsOwn()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        fixture.Clock.Advance(_later);

        await fixture.Api.CreateNoteAsync(
            F.Editor,
            new CreateNoteCommand(seed.ProjectRef, F.NoteRequest()),
            None
        );

        Assert.Equal(
            [AuditActions.NoteCreate],
            fixture.Audit.Entries.Select(entry => entry.Action)
        );
    }

    // ---- A Complete project with no completed date gets the save time ----

    private static async Task<ProjectResponse> CreateProjectAsync(
        F fixture,
        ProjectRequest request
    ) =>
        (
            await fixture.Api.CreateProjectAsync(
                F.Editor,
                new CreateProjectCommand(Vessels.Nasha, request),
                None
            )
        ).Value;

    private static ProjectRequest Done(DateTimeOffset? completed) =>
        F.ProjectRequest() with
        {
            Status = ProjectStatus.Complete,
            DueDate = null,
            CompletedDate = completed,
        };

    private static Task<Result<ProjectResponse>> SaveAsync(
        F fixture,
        ProjectResponse project,
        ProjectRequest request
    ) =>
        fixture.Api.UpdateProjectAsync(
            F.Editor,
            new UpdateProjectCommand(
                new ProjectRef(Vessels.Nasha, project.Id),
                request,
                project.Etag
            ),
            None
        );

    [Fact]
    public async Task ACompleteProjectCreatedWithoutADateIsDoneNow()
    {
        F fixture = new();

        ProjectResponse created = await CreateProjectAsync(fixture, Done(null));

        Assert.Equal(F.Now, created.CompletedDate);
    }

    [Fact]
    public async Task ACompleteProjectCreatedWithADateKeepsIt()
    {
        F fixture = new();

        ProjectResponse created = await CreateProjectAsync(
            fixture,
            Done(F.Now.AddDays(-2))
        );

        Assert.Equal(F.Now.AddDays(-2), created.CompletedDate);
    }

    [Fact]
    public async Task UpdatingToCompleteWithoutADateIsDoneNow()
    {
        F fixture = new();
        ProjectResponse open = await CreateProjectAsync(
            fixture,
            F.ProjectRequest()
        );
        fixture.Clock.Advance(_later);

        ProjectResponse done = (
            await SaveAsync(fixture, open, Done(null))
        ).Value;

        Assert.Equal(F.Now + _later, done.CompletedDate);
    }

    [Fact]
    public async Task AnExplicitDateIsNotOverwrittenByALaterSave()
    {
        F fixture = new();
        ProjectResponse done = await CreateProjectAsync(
            fixture,
            Done(F.Now.AddDays(-2))
        );
        fixture.Clock.Advance(_later);

        ProjectResponse saved = (
            await SaveAsync(fixture, done, Done(F.Now.AddDays(-2)))
        ).Value;

        Assert.Equal(F.Now.AddDays(-2), saved.CompletedDate);
    }

    [Fact]
    public async Task AnOldCompleteProjectWithoutADateGetsTheTimeOfTheSave()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        Project old = seed.Project.Value with
        {
            Status = ProjectStatus.Complete,
            CompletedDate = null,
        };
        Versioned<Project> stored = (
            await fixture.Store.ReplaceProjectAsync(
                old,
                seed.Project.ETag,
                None
            )
        ).Value;
        fixture.Clock.Advance(_later);

        Result<ProjectResponse> saved = await fixture.Api.UpdateProjectAsync(
            F.Editor,
            new UpdateProjectCommand(
                seed.ProjectRef,
                Done(null) with
                {
                    StartDate = null,
                    Title = old.Title,
                },
                stored.ETag
            ),
            None
        );

        Assert.Equal(F.Now + _later, saved.Value.CompletedDate);
    }

    [Fact]
    public async Task LeavingCompleteKeepsTheRequestsCompletedDate()
    {
        F fixture = new();
        ProjectResponse done = await CreateProjectAsync(fixture, Done(null));

        ProjectResponse reopened = (
            await SaveAsync(
                fixture,
                done,
                F.ProjectRequest() with
                {
                    Status = ProjectStatus.Active,
                    CompletedDate = null,
                }
            )
        ).Value;

        Assert.Null(reopened.CompletedDate);
    }
}
