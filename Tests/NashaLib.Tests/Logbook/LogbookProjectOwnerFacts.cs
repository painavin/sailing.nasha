/*
 * Module Name
 *
 *      LogbookProjectOwnerFacts.cs
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 1
 *
 * Abstract
 *
 *      A project's assignedTo: validated and stored like a task's assignee,
 *      named in every response, audited, and the caller's own key in the
 *      settings. Money rules stay as they were.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NashaApi.Apis;
using NashaLib.Common;
using NashaLib.Logbook;
using NashaLib.People;
using Xunit;
using F = NashaLib.Tests.LogbookApiFixture;

namespace NashaLib.Tests;

public class LogbookProjectOwnerFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static readonly JsonSerializerOptions _web = new(
        JsonSerializerDefaults.Web
    );

    private static ProjectRequest Request(string? assignedTo) =>
        F.ProjectRequest() with
        {
            AssignedTo = assignedTo,
        };

    [Fact]
    public async Task ACreatedProjectStoresTheObjectIdAndAnswersWithTheKeyAndName()
    {
        F fixture = new();
        string key = F.KeyOf(F.EditorId);

        Result<ProjectResponse> created = await fixture.Api.CreateProjectAsync(
            F.Owner,
            new CreateProjectCommand(Vessels.Nasha, Request(key)),
            None
        );

        Assert.True(created.IsSuccess);
        Assert.Equal(
            (key, "Shannon"),
            (created.Value.AssignedTo, created.Value.AssignedToName)
        );
        Project stored = (
            await fixture.Store.GetProjectAsync(
                Vessels.Nasha,
                created.Value.Id,
                None
            )
        )
            .Value
            .Value;
        Assert.Equal(F.EditorId.ToString("D"), stored.AssignedTo);
        Assert.Contains(
            "assignedTo",
            Assert.Single(fixture.Audit.Entries).ChangedFields
        );
        Assert.DoesNotContain(
            F.EditorId.ToString("D"),
            JsonSerializer.Serialize(created.Value, _web),
            StringComparison.OrdinalIgnoreCase
        );
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task NoKeyMeansNoOneAndIsNotAChange(string? assignedTo)
    {
        F fixture = new();

        ProjectResponse created = (
            await fixture.Api.CreateProjectAsync(
                F.Owner,
                new CreateProjectCommand(Vessels.Nasha, Request(assignedTo)),
                None
            )
        ).Value;

        Assert.Equal(
            (null, null),
            (created.AssignedTo, created.AssignedToName)
        );
        Assert.DoesNotContain(
            "assignedTo",
            Assert.Single(fixture.Audit.Entries).ChangedFields
        );
    }

    [Theory]
    [InlineData("nobody")]
    [InlineData("navin@example.com")]
    public async Task AnUnassignableKeyIsA400OnAssignedTo(string assignedTo)
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();

        Result<ProjectResponse> created = await fixture.Api.CreateProjectAsync(
            F.Owner,
            new CreateProjectCommand(Vessels.Nasha, Request(assignedTo)),
            None
        );
        Result<ProjectResponse> updated = await fixture.Api.UpdateProjectAsync(
            F.Owner,
            new UpdateProjectCommand(
                seed.ProjectRef,
                Request(assignedTo),
                seed.Project.ETag
            ),
            None
        );
        Result<ProjectResponse> shore = await fixture.Api.UpdateProjectAsync(
            F.Owner,
            new UpdateProjectCommand(
                seed.ProjectRef,
                Request(F.KeyOf(F.ShoreId)),
                seed.Project.ETag
            ),
            None
        );

        Assert.Equal(["assignedTo"], created.Error?.FieldErrors?.Keys);
        Assert.Equal(["assignedTo"], updated.Error?.FieldErrors?.Keys);
        Assert.Equal(["assignedTo"], shore.Error?.FieldErrors?.Keys);
        Assert.Empty(fixture.Audit.Entries);
    }

    [Fact]
    public async Task AnUpdateChangesTheOwnerAndAuditsTheField()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();

        Result<ProjectResponse> updated = await fixture.Api.UpdateProjectAsync(
            F.Owner,
            new UpdateProjectCommand(
                seed.ProjectRef,
                Request(F.KeyOf(F.CrewId)),
                seed.Project.ETag
            ),
            None
        );

        Assert.Equal(("Alex Crew"), updated.Value.AssignedToName);
        Assert.Contains(
            "assignedTo",
            fixture.Audit.Entries.Single().ChangedFields
        );
    }

    // A missing owner stays named, and saving the project again doesn't need
    // reassigning; assigning them elsewhere is refused.
    [Fact]
    public async Task AnOwnerNotInTheDirectoryIsNamedUnknownAndTheProjectStaysEditable()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        string key = F.KeyOf(F.EditorId);
        ProjectResponse assigned = (
            await fixture.Api.UpdateProjectAsync(
                F.Owner,
                new UpdateProjectCommand(
                    seed.ProjectRef,
                    Request(key),
                    seed.Project.ETag
                ),
                None
            )
        ).Value;
        fixture.Directory.People.RemoveAll(person =>
            person.DisplayName == "Shannon"
        );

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
        Result<ProjectResponse> renamed = await fixture.Api.UpdateProjectAsync(
            F.Owner,
            new UpdateProjectCommand(
                seed.ProjectRef,
                Request(key) with
                {
                    Title = "Rigging again",
                },
                assigned.Etag
            ),
            None
        );
        Result<ProjectResponse> elsewhere =
            await fixture.Api.CreateProjectAsync(
                F.Owner,
                new CreateProjectCommand(Vessels.Nasha, Request(key)),
                None
            );

        Assert.Equal(
            (key, LogbookPeople.UnknownMember),
            (detail.Project.AssignedTo, detail.Project.AssignedToName)
        );
        Assert.Equal(
            LogbookPeople.UnknownMember,
            list.AllItems().Single().Project.AssignedToName
        );
        Assert.True(renamed.IsSuccess);
        Assert.Equal(
            F.EditorId.ToString("D"),
            (
                await fixture.Store.GetProjectAsync(
                    Vessels.Nasha,
                    seed.Project.Value.Id,
                    None
                )
            )
                .Value
                .Value
                .AssignedTo
        );
        Assert.Equal(["assignedTo"], elsewhere.Error?.FieldErrors?.Keys);
    }

    // Someone who lost the assignable role but is still in the directory keeps
    // the project too.
    [Fact]
    public async Task AnUnchangedOwnerWhoLostTheirRoleIsAllowed()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        string key = F.KeyOf(F.EditorId);
        ProjectResponse assigned = (
            await fixture.Api.UpdateProjectAsync(
                F.Owner,
                new UpdateProjectCommand(
                    seed.ProjectRef,
                    Request(key),
                    seed.Project.ETag
                ),
                None
            )
        ).Value;
        PortalPerson shannon = fixture.Directory.People.Single(person =>
            person.DisplayName == "Shannon"
        );
        fixture.Directory.People[fixture.Directory.People.IndexOf(shannon)] =
            shannon with
            {
                Roles = ["lookout"],
            };

        Result<ProjectResponse> saved = await fixture.Api.UpdateProjectAsync(
            F.Owner,
            new UpdateProjectCommand(
                seed.ProjectRef,
                Request(key),
                assigned.Etag
            ),
            None
        );

        Assert.True(saved.IsSuccess);
        Assert.Equal("Shannon", saved.Value.AssignedToName);
    }

    // Documents written before this field existed have no owner.
    [Fact]
    public async Task AProjectWithoutAnOwnerIsUnassignedEverywhere()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();

        ProjectDetailResponse detail = (
            await fixture.Api.GetProjectAsync(F.Crew, seed.ProjectRef, None)
        ).Value;
        DashboardResponse dashboard = (
            await fixture.Api.GetDashboardAsync(F.Crew, Vessels.Nasha, None)
        ).Value;

        Assert.Null(detail.Project.AssignedTo);
        Assert.Null(detail.Project.AssignedToName);
        Assert.All(
            dashboard.Panels.SelectMany(panel => panel.Projects),
            project => Assert.Null(project.AssignedTo)
        );
    }

    [Fact]
    public async Task CrewSeeTheNameAndStillNoMoney()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        await fixture.Api.UpdateProjectAsync(
            F.Owner,
            new UpdateProjectCommand(
                seed.ProjectRef,
                Request(F.KeyOf(F.CrewId)),
                seed.Project.ETag
            ),
            None
        );

        ProjectDetailResponse detail = (
            await fixture.Api.GetProjectAsync(F.Crew, seed.ProjectRef, None)
        ).Value;
        DashboardResponse dashboard = (
            await fixture.Api.GetDashboardAsync(F.Crew, Vessels.Nasha, None)
        ).Value;

        Assert.Equal("Alex Crew", detail.Project.AssignedToName);
        // The dashboard reads no directory: the key only, never a name.
        Assert.All(
            dashboard.Panels.SelectMany(panel => panel.Projects),
            project =>
                Assert.Equal(
                    (F.KeyOf(F.CrewId), null),
                    (project.AssignedTo, project.AssignedToName)
                )
        );
        Assert.Null(detail.Project.Money);
        Assert.Null(dashboard.Money);
        Assert.All(
            dashboard.Panels.SelectMany(panel => panel.Projects),
            project => Assert.Null(project.Money)
        );
    }

    [Fact]
    public async Task TheSettingsNameTheCallerAsAnAssigneeWithoutAnObjectId()
    {
        F fixture = new();

        LogbookSettingsResponse owner = (
            await fixture.Api.GetSettingsAsync(F.Owner, Vessels.Nasha, None)
        ).Value;

        Assert.Equal(
            new LogbookAssigneeResponse(F.KeyOf(F.OwnerId), "Navin"),
            owner.CurrentAssignee
        );
        Assert.Contains(owner.CurrentAssignee, owner.Assignees);
        Assert.DoesNotContain(
            F.OwnerId.ToString("D"),
            JsonSerializer.Serialize(owner, _web),
            StringComparison.OrdinalIgnoreCase
        );
    }

    [Fact]
    public async Task ACallerNotInTheAssignableListHasNoCurrentAssignee()
    {
        F fixture = new();
        fixture.Directory.People.RemoveAll(person =>
            person.DisplayName == "Navin"
        );

        LogbookSettingsResponse settings = (
            await fixture.Api.GetSettingsAsync(F.Owner, Vessels.Nasha, None)
        ).Value;

        Assert.Null(settings.CurrentAssignee);
    }
}
