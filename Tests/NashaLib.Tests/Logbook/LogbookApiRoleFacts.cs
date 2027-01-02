/*
 * Module Name
 *
 *      LogbookApiRoleFacts.cs
 *
 * Reference
 *
 *      docs/architecture/common/security.md section 1
 *
 * Abstract
 *
 *      The role matrix for every logbook operation: the vessel first (unknown
 *      404, sim needs Editor), then the Logbook area (Crew read, Editor write).
 *      A signed-in refusal is a 404, never a 403; signed out is 401.
 *      A refused call changes nothing and audits nothing.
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
using Microsoft.AspNetCore.Http;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Logbook;
using Xunit;

namespace NashaLib.Tests;

public enum LogbookOperation
{
    GetSettings,
    GetDashboard,
    ListProjects,
    Search,
    GetProject,
    CreateProject,
    UpdateProject,
    DeleteProject,
    CreateTask,
    UpdateTask,
    DeleteTask,
    ListNotes,
    CreateNote,
    UpdateNote,
    DeleteNote,
    RequestUpload,
    RenewUpload,
    CompleteUpload,
    GetAttachmentRead,
    UpdateAttachment,
    DeleteAttachment,
}

public class LogbookApiRoleFacts
{
    private static readonly LogbookOperation[] _reads =
    [
        LogbookOperation.GetSettings,
        LogbookOperation.GetDashboard,
        LogbookOperation.ListProjects,
        LogbookOperation.Search,
        LogbookOperation.GetProject,
        LogbookOperation.ListNotes,
        LogbookOperation.GetAttachmentRead,
    ];

    private static readonly string[] _vessels =
    [
        Vessels.Nasha,
        Vessels.Sim,
        LogbookApiFixture.UnknownVessel,
    ];

    public static TheoryData<
        LogbookOperation,
        LogbookCaller,
        string
    > EveryCall()
    {
        TheoryData<LogbookOperation, LogbookCaller, string> data = new();
        foreach (
            LogbookOperation operation in Enum.GetValues<LogbookOperation>()
        )
        {
            foreach (LogbookCaller caller in Enum.GetValues<LogbookCaller>())
            {
                foreach (string vessel in _vessels)
                {
                    data.Add(operation, caller, vessel);
                }
            }
        }

        return data;
    }

    private static bool IsWrite(LogbookOperation operation) =>
        !_reads.Contains(operation);

    private const int Allowed = 0;

    // Literal, never derived from RoleRules or AreaRules, so a bug there can't
    // hide itself. Columns follow LogbookCaller: Anonymous, Public (signed in,
    // no role), Lookout, Crew, Editor, Owner.
    private static int Expected(
        LogbookOperation operation,
        LogbookCaller caller,
        string vessel
    )
    {
        int[] row = (vessel, IsWrite(operation)) switch
        {
            (Vessels.Nasha, false) =>
            [
                401,
                404,
                Allowed,
                Allowed,
                Allowed,
                Allowed,
            ],
            (Vessels.Nasha, true) => [401, 404, 404, 404, Allowed, Allowed],
            (Vessels.Sim, _) => [401, 404, 404, 404, Allowed, Allowed],
            _ => [404, 404, 404, 404, 404, 404],
        };

        int status = row[(int)caller];
        if (status != Allowed)
        {
            return status;
        }

        return
            operation
                is LogbookOperation.DeleteProject
                    or LogbookOperation.DeleteTask
                    or LogbookOperation.DeleteNote
            ? StatusCodes.Status204NoContent
            : StatusCodes.Status200OK;
    }

    private sealed record Call(
        LogbookOperation Operation,
        NashaPrincipal Principal,
        string Vessel
    )
    {
        // Null sends the ETag just read.
        public string? IfMatch { get; init; }
    }

    private static async Task<Result> CallAsync(
        LogbookApiFixture fixture,
        Call call
    )
    {
        (
            LogbookOperation operation,
            NashaPrincipal? principal,
            string? vessel
        ) = call;

        // An unknown vessel reuses the real boat's ids, so only the vessel can
        // be why it's refused.
        LogbookSeed seed = await fixture.SeedAsync(
            vessel == LogbookApiFixture.UnknownVessel ? Vessels.Nasha : vessel
        );
        ProjectRef project = seed.ProjectRef with { VesselId = vessel };
        TaskRef task = seed.TaskRef with { VesselId = vessel };
        NoteRef note = seed.NoteRef with { VesselId = vessel };
        string projectETag = call.IfMatch ?? seed.Project.ETag;
        string taskETag = call.IfMatch ?? seed.Task.ETag;
        string noteETag = call.IfMatch ?? seed.Note.ETag;
        LogbookApi api = fixture.Api;
        CancellationToken none = CancellationToken.None;

        return operation switch
        {
            LogbookOperation.GetSettings => await api.GetSettingsAsync(
                principal,
                vessel,
                none
            ),
            LogbookOperation.GetDashboard => await api.GetDashboardAsync(
                principal,
                vessel,
                none
            ),
            LogbookOperation.ListProjects => await api.ListProjectsAsync(
                principal,
                new ListProjectsQuery(vessel),
                none
            ),
            LogbookOperation.Search => await api.SearchAsync(
                principal,
                new SearchLogbookQuery(vessel, "rigging"),
                none
            ),
            LogbookOperation.GetProject => await api.GetProjectAsync(
                principal,
                project,
                none
            ),
            LogbookOperation.CreateProject => await api.CreateProjectAsync(
                principal,
                new CreateProjectCommand(
                    vessel,
                    LogbookApiFixture.ProjectRequest()
                ),
                none
            ),
            LogbookOperation.UpdateProject => await api.UpdateProjectAsync(
                principal,
                new UpdateProjectCommand(
                    project,
                    LogbookApiFixture.ProjectRequest(),
                    projectETag
                ),
                none
            ),
            LogbookOperation.DeleteProject => await api.DeleteProjectAsync(
                principal,
                new DeleteProjectCommand(project, projectETag),
                none
            ),
            LogbookOperation.CreateTask => await api.CreateTaskAsync(
                principal,
                new CreateTaskCommand(project, LogbookApiFixture.TaskRequest()),
                none
            ),
            LogbookOperation.UpdateTask => await api.UpdateTaskAsync(
                principal,
                new UpdateTaskCommand(
                    task,
                    LogbookApiFixture.TaskRequest(),
                    taskETag
                ),
                none
            ),
            LogbookOperation.DeleteTask => await api.DeleteTaskAsync(
                principal,
                new DeleteTaskCommand(task, taskETag),
                none
            ),
            LogbookOperation.ListNotes => await api.ListNotesAsync(
                principal,
                project,
                none
            ),
            LogbookOperation.CreateNote => await api.CreateNoteAsync(
                principal,
                new CreateNoteCommand(project, LogbookApiFixture.NoteRequest()),
                none
            ),
            LogbookOperation.UpdateNote => await api.UpdateNoteAsync(
                principal,
                new UpdateNoteCommand(
                    note,
                    new ProjectNoteUpdateRequest("Rigger booked."),
                    noteETag
                ),
                none
            ),
            LogbookOperation.DeleteNote => await api.DeleteNoteAsync(
                principal,
                new DeleteNoteCommand(note, noteETag),
                none
            ),
            LogbookOperation.RequestUpload => await api.RequestUploadAsync(
                principal,
                new UploadAttachmentCommand(
                    note,
                    LogbookApiFixture.UploadRequest()
                ),
                none
            ),
            LogbookOperation.RenewUpload => await api.RenewUploadAsync(
                principal,
                new AttachmentRef(
                    vessel,
                    project.ProjectId,
                    note.NoteId,
                    LogbookApiFixture.PendingId
                ),
                none
            ),
            LogbookOperation.CompleteUpload => await api.CompleteUploadAsync(
                principal,
                new AttachmentRef(
                    vessel,
                    project.ProjectId,
                    note.NoteId,
                    LogbookApiFixture.PendingId
                ),
                none
            ),
            LogbookOperation.GetAttachmentRead =>
                await api.GetAttachmentReadAsync(
                    principal,
                    new AttachmentRef(
                        vessel,
                        project.ProjectId,
                        note.NoteId,
                        LogbookApiFixture.PhotoId
                    ),
                    none
                ),
            LogbookOperation.UpdateAttachment =>
                await api.UpdateAttachmentAsync(
                    principal,
                    new UpdateAttachmentCommand(
                        new AttachmentRef(
                            vessel,
                            project.ProjectId,
                            note.NoteId,
                            LogbookApiFixture.PhotoId
                        ),
                        new UpdateAttachmentRequest { Caption = "Bow" }
                    ),
                    none
                ),
            LogbookOperation.DeleteAttachment =>
                await api.DeleteAttachmentAsync(
                    principal,
                    new AttachmentRef(
                        vessel,
                        project.ProjectId,
                        note.NoteId,
                        LogbookApiFixture.PhotoId
                    ),
                    none
                ),
            _ => throw new ArgumentOutOfRangeException(nameof(call)),
        };
    }

    public static TheoryData<
        LogbookOperation,
        LogbookCaller
    > StaleWritesByRefusedCallers()
    {
        TheoryData<LogbookOperation, LogbookCaller> data = new();
        LogbookOperation[] withIfMatch =
        [
            LogbookOperation.UpdateProject,
            LogbookOperation.DeleteProject,
            LogbookOperation.UpdateTask,
            LogbookOperation.DeleteTask,
            LogbookOperation.UpdateNote,
            LogbookOperation.DeleteNote,
        ];
        foreach (LogbookOperation operation in withIfMatch)
        {
            foreach (
                LogbookCaller caller in new[]
                {
                    LogbookCaller.Anonymous,
                    LogbookCaller.Guest,
                    LogbookCaller.Lookout,
                    LogbookCaller.Crew,
                }
            )
            {
                data.Add(operation, caller);
            }
        }

        return data;
    }

    // Roles come before the record: a refused caller learns nothing about its
    // version from a 412.
    [Theory]
    [MemberData(nameof(StaleWritesByRefusedCallers))]
    public async Task ARefusedCallerWithAStaleETagIsRefusedNot412(
        LogbookOperation operation,
        LogbookCaller caller
    )
    {
        LogbookApiFixture fixture = new();
        NashaPrincipal principal = LogbookApiFixture.As(caller);

        Result result = await CallAsync(
            fixture,
            new Call(operation, principal, Vessels.Nasha)
            {
                IfMatch = "\"999\"",
            }
        );

        Assert.Equal(
            caller == LogbookCaller.Anonymous ? 401 : 404,
            StatusOf(result, principal)
        );
    }

    private static int StatusOf(Result result, NashaPrincipal principal) =>
        result.IsSuccess
            ? result.GetType().IsGenericType
                ? StatusCodes.Status200OK
                : StatusCodes.Status204NoContent
            : ApiProblems.StatusCodeFor(
                result.Error,
                principal.IsAuthenticated
            );

    [Theory]
    [MemberData(nameof(EveryCall))]
    public async Task EveryOperationChecksTheVesselThenTheArea(
        LogbookOperation operation,
        LogbookCaller caller,
        string vessel
    )
    {
        LogbookApiFixture fixture = new();
        NashaPrincipal principal = LogbookApiFixture.As(caller);

        Result result = await CallAsync(
            fixture,
            new Call(operation, principal, vessel)
        );

        Assert.Equal(
            Expected(operation, caller, vessel),
            StatusOf(result, principal)
        );
    }

    [Theory]
    [MemberData(nameof(EveryCall))]
    public async Task OnlyASuccessfulWriteIsAudited(
        LogbookOperation operation,
        LogbookCaller caller,
        string vessel
    )
    {
        LogbookApiFixture fixture = new();

        Result result = await CallAsync(
            fixture,
            new Call(operation, LogbookApiFixture.As(caller), vessel)
        );

        int expectedEntries = result.IsSuccess && IsWrite(operation) ? 1 : 0;
        Assert.Equal(expectedEntries, fixture.Audit.Entries.Count);
    }

    [Theory]
    [MemberData(nameof(EveryCall))]
    public async Task ARefusedWriteChangesNothing(
        LogbookOperation operation,
        LogbookCaller caller,
        string vessel
    )
    {
        LogbookApiFixture fixture = new();
        NashaPrincipal principal = LogbookApiFixture.As(caller);
        string seedVessel =
            vessel == LogbookApiFixture.UnknownVessel ? Vessels.Nasha : vessel;

        Result result = await CallAsync(
            fixture,
            new Call(operation, principal, vessel)
        );
        if (result.IsSuccess)
        {
            return;
        }

        IReadOnlyList<Versioned<Project>> projects =
            await fixture.Store.ListProjectsAsync(
                seedVessel,
                CancellationToken.None
            );
        Versioned<Project> project = Assert.Single(projects);
        Result<IReadOnlyList<Versioned<ProjectTask>>> tasks =
            await fixture.Store.ListTasksAsync(
                seedVessel,
                project.Value.Id,
                CancellationToken.None
            );
        Result<IReadOnlyList<Versioned<ProjectNote>>> notes =
            await fixture.Store.ListNotesAsync(
                seedVessel,
                project.Value.Id,
                CancellationToken.None
            );
        Assert.Single(tasks.Value);
        Assert.Single(notes.Value);

        // The seed is the first write, so every ETag still being from it means
        // nothing was replaced.
        Assert.Equal(
            ["\"1\"", "\"2\"", "\"3\""],
            new[] { project.ETag, tasks.Value[0].ETag, notes.Value[0].ETag }
        );
    }

    [Fact]
    public void TheMatrixCoversEveryOperationOnTheApi()
    {
        List<string> operations = typeof(LogbookApi)
            .GetMethods()
            .Where(method =>
                method.DeclaringType == typeof(LogbookApi)
                && method.Name.EndsWith("Async", StringComparison.Ordinal)
            )
            .Select(method => method.Name[..^"Async".Length])
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToList();

        List<string> covered = Enum.GetNames<LogbookOperation>()
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Equal(covered, operations);
    }

    // Money is never wider than Logbook, so the money checks only ever narrow a
    // caller's view.
    [Fact]
    public void EveryRoleThatCanSeeMoneyCanReadTheLogbook()
    {
        foreach (LogbookCaller caller in Enum.GetValues<LogbookCaller>())
        {
            IReadOnlySet<Role> roles = LogbookApiFixture.As(caller).Roles;
            Assert.True(
                !AreaRules.CanRead(roles, Area.Money)
                    || AreaRules.CanRead(roles, Area.Logbook),
                caller.ToString()
            );
        }
    }
}
