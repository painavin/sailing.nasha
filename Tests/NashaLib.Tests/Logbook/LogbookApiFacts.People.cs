/*
 * Module Name
 *
 *      LogbookApiFacts.People.cs
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 1
 *
 * Abstract
 *
 *      LogbookApi people facts: person keys, the directory and members missing from the directory
 *      (part of LogbookApiFacts).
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
using NashaLib.People;
using Xunit;
using F = NashaLib.Tests.LogbookApiFixture;

namespace NashaLib.Tests;

public partial class LogbookApiFacts
{
    // ---- People: person keys, the directory, members missing from the directory ----

    // An unknown key, a name, an email, the object id itself, or someone who
    // can't be assigned (Lookout): all 400.
    public static TheoryData<string> UnassignableKeys() =>
        [
            "Navin",
            "navin@example.com",
            "AAAAAAAAAAAAAAAA",
            LogbookApiFixture.OwnerId.ToString("D"),
            LogbookApiFixture.KeyOf(LogbookApiFixture.ShoreId),
            LogbookApiFixture.KeyOf(LogbookApiFixture.UnlistedEditorId),
        ];

    [Theory]
    [MemberData(nameof(UnassignableKeys))]
    public async Task AnUnassignableKeyIsA400OnAssignedTo(string assignedTo)
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();

        Result<ProjectTaskResponse> created = await fixture.Api.CreateTaskAsync(
            F.Editor,
            new CreateTaskCommand(seed.ProjectRef, F.TaskRequest(assignedTo)),
            None
        );
        Result<ProjectTaskResponse> updated = await fixture.Api.UpdateTaskAsync(
            F.Editor,
            new UpdateTaskCommand(
                seed.TaskRef,
                F.TaskRequest(assignedTo),
                seed.Task.ETag
            ),
            None
        );

        Assert.Equal(["assignedTo"], created.Error?.FieldErrors?.Keys);
        Assert.Equal(["assignedTo"], updated.Error?.FieldErrors?.Keys);
        Assert.Empty(fixture.Audit.Entries);
    }

    // Every bad field at once: the assignee alongside the rest.
    [Fact]
    public async Task AnUnknownKeyIsReportedWithTheOtherFieldErrors()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();

        Result<ProjectTaskResponse> result = await fixture.Api.CreateTaskAsync(
            F.Editor,
            new CreateTaskCommand(
                seed.ProjectRef,
                F.TaskRequest("nobody") with
                {
                    Name = "",
                }
            ),
            None
        );

        Assert.Equal(
            ["assignedTo", "name"],
            result.Error?.FieldErrors?.Keys.Order(StringComparer.Ordinal)
        );
    }

    // The key goes in, the object id is stored, and the same key and the
    // person's name come back out.
    [Fact]
    public async Task APersonKeyRoundTripsThroughTheStoredObjectId()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        string key = F.KeyOf(F.CrewId);

        ProjectTaskResponse task = (
            await fixture.Api.CreateTaskAsync(
                F.Editor,
                new CreateTaskCommand(seed.ProjectRef, F.TaskRequest(key)),
                None
            )
        ).Value;

        ProjectTask stored = (
            await fixture.Store.GetTaskAsync(
                Vessels.Nasha,
                seed.Project.Value.Id,
                task.Id,
                None
            )
        )
            .Value
            .Value;
        Assert.Equal(F.CrewId.ToString("D"), stored.AssignedTo);
        Assert.Equal(
            (key, "Alex Crew"),
            (task.AssignedTo, task.AssignedToName)
        );
        ProjectDetailResponse detail = (
            await fixture.Api.GetProjectAsync(F.Crew, seed.ProjectRef, None)
        ).Value;
        Assert.Equal(
            (key, "Alex Crew"),
            detail
                .Tasks.Where(item => item.Id == task.Id)
                .Select(item => (item.AssignedTo, item.AssignedToName))
                .Single()
        );
        Assert.DoesNotContain(
            F.CrewId.ToString("D"),
            JsonSerializer.Serialize(detail, _web),
            StringComparison.OrdinalIgnoreCase
        );
    }

    [Fact]
    public void PersonKeysAreStableOpaqueAndDistinct()
    {
        string owner = F.KeyOf(F.OwnerId);

        Assert.Equal(owner, PersonKeys.For(IdentityKey.ForObjectId(F.OwnerId)));
        Assert.Equal(16, owner.Length);
        Assert.Matches("^[A-Za-z0-9_-]{16}$", owner);
        Assert.DoesNotContain(
            F.OwnerId.ToString("N")[..8],
            owner,
            StringComparison.OrdinalIgnoreCase
        );
        Assert.NotEqual(owner, F.KeyOf(F.EditorId));

        // Pinned (computed independently: base64url of the first 12 bytes of
        // SHA-256), so changing the derivation is deliberate.
        Assert.Equal("45LuSPl_uYhgfDoA", owner);
    }

    // Someone who leaves the portal stays on their tasks as "Unknown member",
    // and editing the task doesn't need reassigning.
    [Fact]
    public async Task AnAssigneeNotInTheDirectoryIsNamedUnknownAndTheirTasksStayEditable()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        fixture.Directory.People.RemoveAll(person =>
            person.DisplayName == "Shannon"
        );
        string shannonsKey = F.KeyOf(F.EditorId);

        ProjectDetailResponse detail = (
            await fixture.Api.GetProjectAsync(F.Crew, seed.ProjectRef, None)
        ).Value;
        ProjectListResponse list = (
            await fixture.Api.ListProjectsAsync(
                F.Crew,
                new ListProjectsQuery(Vessels.Nasha),
                None
            )
        ).Value;
        Result<ProjectTaskResponse> renamed = await fixture.Api.UpdateTaskAsync(
            F.Owner,
            new UpdateTaskCommand(
                seed.TaskRef,
                F.TaskRequest(shannonsKey) with
                {
                    Name = "Book the rigger again",
                },
                seed.Task.ETag
            ),
            None
        );
        LogbookSettingsResponse settings = (
            await fixture.Api.GetSettingsAsync(F.Owner, Vessels.Nasha, None)
        ).Value;

        Assert.Equal(
            (shannonsKey, LogbookPeople.UnknownMember),
            (detail.Tasks[0].AssignedTo, detail.Tasks[0].AssignedToName)
        );
        Assert.Equal(
            LogbookPeople.UnknownMember,
            list.AllItems()[0].Tasks[0].AssignedToName
        );
        Assert.True(renamed.IsSuccess);
        Assert.Equal(
            F.EditorId.ToString("D"),
            (
                await fixture.Store.GetTaskAsync(
                    Vessels.Nasha,
                    seed.Project.Value.Id,
                    seed.Task.Value.Id,
                    None
                )
            )
                .Value
                .Value
                .AssignedTo
        );
        Assert.DoesNotContain(
            shannonsKey,
            settings.Assignees.Select(assignee => assignee.Key)
        );

        // Assigning a missing member to another task is refused.
        Result<ProjectTaskResponse> elsewhere =
            await fixture.Api.CreateTaskAsync(
                F.Owner,
                new CreateTaskCommand(
                    seed.ProjectRef,
                    F.TaskRequest(shannonsKey)
                ),
                None
            );
        Assert.Equal(["assignedTo"], elsewhere.Error?.FieldErrors?.Keys);
    }

    // Lost the assignable role but still in the directory (now Lookout only):
    // named, not offered for new tasks.
    [Fact]
    public async Task SomeoneWhoLostTheirRoleIsStillNamed()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        PortalPerson shannon = fixture.Directory.People.Single(person =>
            person.DisplayName == "Shannon"
        );
        fixture.Directory.People[fixture.Directory.People.IndexOf(shannon)] =
            shannon with
            {
                Roles = ["lookout"],
            };

        ProjectDetailResponse detail = (
            await fixture.Api.GetProjectAsync(F.Crew, seed.ProjectRef, None)
        ).Value;
        LogbookSettingsResponse settings = (
            await fixture.Api.GetSettingsAsync(F.Crew, Vessels.Nasha, None)
        ).Value;

        Assert.Equal("Shannon", detail.Tasks[0].AssignedToName);
        Assert.DoesNotContain(
            "Shannon",
            settings.Assignees.Select(assignee => assignee.Name)
        );
    }

    [Fact]
    public async Task TheAssignableRolesComeFromSettings()
    {
        F fixture = new();
        fixture.Settings.AssignableRoles = ["owner", "lookout"];

        LogbookSettingsResponse settings = (
            await fixture.Api.GetSettingsAsync(F.Owner, Vessels.Nasha, None)
        ).Value;

        Assert.Equal(
            ["Navin", "Sam Shore"],
            settings.Assignees.Select(assignee => assignee.Name)
        );
    }

    // A directory failure is the host's 5xx, never an empty or made-up list.
    public static TheoryData<string> CallsThatNeedPeople() =>
        [
            "GetSettings",
            "ListProjects",
            "GetProject",
            "ListNotes",
            "CreateTask",
            "UpdateTask",
            "CreateNote",
            "UpdateNote",
        ];

    [Theory]
    [MemberData(nameof(CallsThatNeedPeople))]
    public async Task ADirectoryFailureFailsTheCall(string call)
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        fixture.Directory.Fails = true;
        LogbookApi api = fixture.Api;
        Func<Task> run = call switch
        {
            "GetSettings" => () =>
                api.GetSettingsAsync(F.Crew, Vessels.Nasha, None),
            "ListProjects" => () =>
                api.ListProjectsAsync(
                    F.Crew,
                    new ListProjectsQuery(Vessels.Nasha),
                    None
                ),
            "GetProject" => () =>
                api.GetProjectAsync(F.Crew, seed.ProjectRef, None),
            "ListNotes" => () =>
                api.ListNotesAsync(F.Crew, seed.ProjectRef, None),
            "CreateTask" => () =>
                api.CreateTaskAsync(
                    F.Editor,
                    new CreateTaskCommand(seed.ProjectRef, F.TaskRequest()),
                    None
                ),
            "UpdateTask" => () =>
                api.UpdateTaskAsync(
                    F.Editor,
                    new UpdateTaskCommand(
                        seed.TaskRef,
                        F.TaskRequest(),
                        seed.Task.ETag
                    ),
                    None
                ),
            "CreateNote" => () =>
                api.CreateNoteAsync(
                    F.Editor,
                    new CreateNoteCommand(seed.ProjectRef, F.NoteRequest()),
                    None
                ),
            "UpdateNote" => () =>
                api.UpdateNoteAsync(
                    F.Editor,
                    new UpdateNoteCommand(
                        seed.NoteRef,
                        new ProjectNoteUpdateRequest("x"),
                        seed.Note.ETag
                    ),
                    None
                ),
            _ => throw new ArgumentOutOfRangeException(nameof(call)),
        };

        await Assert.ThrowsAsync<HttpRequestException>(run);
    }

    // Task writes resolve people before storing, so a failure there stores and
    // audits nothing.
    [Fact]
    public async Task ADirectoryFailureBeforeATaskWriteChangesNothing()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        fixture.Directory.Fails = true;

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            fixture.Api.CreateTaskAsync(
                F.Editor,
                new CreateTaskCommand(seed.ProjectRef, F.TaskRequest()),
                None
            )
        );

        Assert.Single(
            (
                await fixture.Store.ListTasksAsync(
                    Vessels.Nasha,
                    seed.Project.Value.Id,
                    None
                )
            ).Value
        );
        Assert.Empty(fixture.Audit.Entries);
    }

    // The dashboard and deletes name nobody, so they don't depend on the
    // directory; refused callers never reach it.
    [Fact]
    public async Task OnlyCallsThatNamePeopleReadTheDirectory()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        fixture.Directory.Fails = true;

        Assert.True(
            (
                await fixture.Api.GetDashboardAsync(F.Crew, Vessels.Nasha, None)
            ).IsSuccess
        );
        Assert.True(
            (
                await fixture.Api.DeleteTaskAsync(
                    F.Editor,
                    new DeleteTaskCommand(seed.TaskRef, seed.Task.ETag),
                    None
                )
            ).IsSuccess
        );
        Assert.Equal(
            ErrorKind.NotFound,
            (
                await fixture.Api.GetSettingsAsync(
                    F.As(LogbookCaller.Guest),
                    Vessels.Nasha,
                    None
                )
            )
                .Error
                ?.Kind
        );
        Assert.Equal(0, fixture.Directory.Calls);
    }

    [Fact]
    public async Task OneDirectoryReadPerCall()
    {
        F fixture = new();
        await fixture.SeedAsync();
        await fixture.SeedAsync();

        await fixture.Api.ListProjectsAsync(
            F.Crew,
            new ListProjectsQuery(Vessels.Nasha),
            None
        );

        Assert.Equal(1, fixture.Directory.Calls);
    }

    [Fact]
    public async Task AnEmptyAssigneeMeansNoOne()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();

        ProjectTaskResponse task = (
            await fixture.Api.CreateTaskAsync(
                F.Editor,
                new CreateTaskCommand(
                    seed.ProjectRef,
                    F.TaskRequest(string.Empty)
                ),
                None
            )
        ).Value;

        Assert.Null(task.AssignedTo);
    }

    [Fact]
    public async Task ATaskOnAnotherProjectIsNotFound()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        LogbookSeed other = await fixture.SeedAsync();

        Result<ProjectTaskResponse> result = await fixture.Api.UpdateTaskAsync(
            F.Editor,
            new UpdateTaskCommand(
                seed.TaskRef with
                {
                    ProjectId = other.Project.Value.Id,
                },
                F.TaskRequest(),
                seed.Task.ETag
            ),
            None
        );

        Assert.Equal(ErrorKind.NotFound, result.Error?.Kind);
    }
}
