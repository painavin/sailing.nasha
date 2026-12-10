/*
 * Module Name
 *
 *      LogbookApiFacts.Projects.cs
 *
 * Abstract
 *
 *      LogbookApi project facts: server-set fields, UTC, validation, per-field 400s and delete cascades (part of LogbookApiFacts).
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

using NashaLib.Domain;
using NashaLib.Domain.Logbook;
using NashaLib.Storage;

using Xunit;

using F = NashaLib.Tests.LogbookApiFixture;

namespace NashaLib.Tests;

public partial class LogbookApiFacts
{
    // ---- Projects: server-set fields, UTC and validation ----

    [Fact]
    public async Task TheServerSetsTheIdTheStampsAndTheETag()
    {
        var fixture = new F();

        var created = (await fixture.Api.CreateProjectAsync(F.Editor, new CreateProjectCommand(Vessels.Nasha, F.ProjectRequest()), None)).Value;

        Assert.True(Guid.TryParseExact(created.Id, "N", out var id));
        Assert.Equal(7, id.Version);
        Assert.Equal(F.Now, created.CreatedAt);
        Assert.Equal(F.Now, created.UpdatedAt);
        Assert.False(string.IsNullOrEmpty(created.Etag));
        var stored = (await fixture.Store.GetProjectAsync(Vessels.Nasha, created.Id, None)).Value;
        Assert.Equal(created.Etag, stored.ETag);
        Assert.Equal(F.EditorId.ToString("D"), stored.Value.Stamp.CreatedBy);
        Assert.Equal(F.EditorId.ToString("D"), stored.Value.Stamp.UpdatedBy);
    }

    // Q3: whatever offset the site sends, the instant is kept and stored in UTC.
    [Fact]
    public async Task DatesAreStoredInUtc()
    {
        var fixture = new F();
        var eastern = new DateTimeOffset(2026, 12, 1, 7, 30, 0, TimeSpan.FromHours(-5));
        var request = F.ProjectRequest() with { StartDate = eastern, DueDate = eastern.AddDays(3), CompletedDate = eastern.AddDays(1) };

        var created = (await fixture.Api.CreateProjectAsync(F.Editor, new CreateProjectCommand(Vessels.Nasha, request), None)).Value;
        var task = (await fixture.Api.CreateTaskAsync(
            F.Editor, new CreateTaskCommand(new ProjectRef(Vessels.Nasha, created.Id), F.TaskRequest() with { DueDate = eastern }), None)).Value;

        Assert.All(new[] { created.StartDate, created.DueDate, created.CompletedDate, task.DueDate }, date => Assert.Equal(TimeSpan.Zero, date!.Value.Offset));
        Assert.Equal(eastern, created.StartDate);
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 12, 30, 0, TimeSpan.Zero), created.StartDate!.Value);
    }

    // The site's +05:00 completion is before a UTC start only once both are compared as instants.
    [Fact]
    public async Task DateOrderIsCheckedAsInstants()
    {
        var fixture = new F();
        var start = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
        var request = F.ProjectRequest() with { StartDate = start, CompletedDate = new DateTimeOffset(2026, 12, 1, 16, 59, 0, TimeSpan.FromHours(5)) };

        var result = await fixture.Api.CreateProjectAsync(F.Editor, new CreateProjectCommand(Vessels.Nasha, request), None);

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
    }

    public static TheoryData<string, ProjectRequest> InvalidProjects() => new()
    {
        { "no title", F.ProjectRequest() with { Title = " " } },
        { "unknown category", F.ProjectRequest() with { Category = "Sails" } },
        { "blocked without a reason", F.ProjectRequest() with { Status = ProjectStatus.Blocked } },
        { "a reason when not blocked", F.ProjectRequest() with { BlockedReason = "Parts" } },
        { "due before start", F.ProjectRequest() with { DueDate = F.Now.AddDays(-4) } },
        { "negative budget", F.ProjectRequest(new ProjectMoney(-1m)) },
        { "title too long", F.ProjectRequest() with { Title = new string('t', LogbookLimits.MaxTitleLength + 1) } },
    };

    [Theory]
    [MemberData(nameof(InvalidProjects))]
    public async Task AnInvalidProjectIsA400AndChangesNothing(string why, ProjectRequest request)
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();

        var created = await fixture.Api.CreateProjectAsync(F.Editor, new CreateProjectCommand(Vessels.Nasha, request), None);
        var updated = await fixture.Api.UpdateProjectAsync(F.Editor, new UpdateProjectCommand(seed.ProjectRef, request, seed.Project.ETag), None);

        Assert.True(created.Error?.Kind == ErrorKind.Validation, why);
        Assert.True(updated.Error?.Kind == ErrorKind.Validation, why);
        Assert.Single(await fixture.Store.ListProjectsAsync(Vessels.Nasha, None));
        Assert.Equal(seed.Project, (await fixture.Store.GetProjectAsync(Vessels.Nasha, seed.Project.Value.Id, None)).Value);
        Assert.Empty(fixture.Audit.Entries);
    }

    [Fact]
    public async Task AMissingBodyIsA400()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();

        Assert.Equal(ErrorKind.Validation, (await fixture.Api.CreateProjectAsync(F.Editor, new CreateProjectCommand(Vessels.Nasha, null!), None)).Error?.Kind);
        Assert.Equal(ErrorKind.Validation, (await fixture.Api.CreateTaskAsync(F.Editor, new CreateTaskCommand(seed.ProjectRef, null!), None)).Error?.Kind);
        Assert.Equal(ErrorKind.Validation, (await fixture.Api.CreateNoteAsync(F.Editor, new CreateNoteCommand(seed.ProjectRef, null!), None)).Error?.Kind);
        Assert.Equal(ErrorKind.Validation, (await fixture.Api.UpdateNoteAsync(
            F.Editor, new UpdateNoteCommand(seed.NoteRef, null!, seed.Note.ETag), None)).Error?.Kind);
    }

    [Fact]
    public async Task UpdateKeepsWhenAndByWhomItWasCreated()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        fixture.Clock.Now = F.Now.AddHours(2);

        var updated = (await fixture.Api.UpdateProjectAsync(
            F.Editor, new UpdateProjectCommand(seed.ProjectRef, F.ProjectRequest(), seed.Project.ETag), None)).Value;

        var stored = (await fixture.Store.GetProjectAsync(Vessels.Nasha, seed.Project.Value.Id, None)).Value.Value;
        Assert.Equal(seed.Project.Value.Stamp.CreatedAt, updated.CreatedAt);
        Assert.Equal(F.Now.AddHours(2), updated.UpdatedAt);
        Assert.Equal(seed.Project.Value.Stamp.CreatedBy, stored.Stamp.CreatedBy);
        Assert.Equal(F.EditorId.ToString("D"), stored.Stamp.UpdatedBy);
        Assert.NotEqual(seed.Project.ETag, updated.Etag);
    }

    [Theory]
    [InlineData("not-a-project")]
    [InlineData("0193a0b0c0d07000800000000000000a")]
    public async Task AnUnknownProjectIsA404(string projectId)
    {
        var fixture = new F();
        var project = new ProjectRef(Vessels.Nasha, projectId);

        Assert.Equal(ErrorKind.NotFound, (await fixture.Api.GetProjectAsync(F.Crew, project, None)).Error?.Kind);
        Assert.Equal(ErrorKind.NotFound, (await fixture.Api.ListNotesAsync(F.Crew, project, None)).Error?.Kind);
        Assert.Equal(ErrorKind.NotFound, (await fixture.Api.UpdateProjectAsync(F.Editor, new UpdateProjectCommand(project, F.ProjectRequest(), "\"1\""), None)).Error?.Kind);
        Assert.Equal(ErrorKind.NotFound, (await fixture.Api.DeleteProjectAsync(F.Editor, new DeleteProjectCommand(project, "\"1\""), None)).Error?.Kind);
        Assert.Equal(ErrorKind.NotFound, (await fixture.Api.CreateTaskAsync(F.Editor, new CreateTaskCommand(project, F.TaskRequest()), None)).Error?.Kind);
        Assert.Equal(ErrorKind.NotFound, (await fixture.Api.CreateNoteAsync(F.Editor, new CreateNoteCommand(project, F.NoteRequest()), None)).Error?.Kind);
        Assert.Empty(fixture.Audit.Entries);
    }

    // X7: a project of the real boat isn't reachable through the simulator's vessel id.
    [Fact]
    public async Task VesselsAreKeptApart()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync(Vessels.Nasha);

        var result = await fixture.Api.GetProjectAsync(F.Owner, seed.ProjectRef with { VesselId = Vessels.Sim }, None);

        Assert.Equal(ErrorKind.NotFound, result.Error?.Kind);
    }

    // ---- Per-field 400s (RFC 9457 "errors", ASP.NET Core's HttpValidationProblemDetails) ----

    [Fact]
    public async Task AnInvalidRequestNamesEveryBadField()
    {
        var fixture = new F();
        var request = F.ProjectRequest(new ProjectMoney(-5m)) with { Title = "", Category = "Sails" };

        var result = await fixture.Api.CreateProjectAsync(F.Editor, new CreateProjectCommand(Vessels.Nasha, request), None);

        var problem = Assert.IsType<Microsoft.AspNetCore.Http.HttpValidationProblemDetails>(
            NashaApi.Helpers.ApiProblems.ToProblemDetails(result.Error!, signedIn: true));
        Assert.Equal(400, problem.Status);
        Assert.Equal(["title", "category", "money.budget"], problem.Errors.Keys);
        Assert.Equal(problem.Errors["title"][0], problem.Detail);
    }

    [Fact]
    public void EveryValidationProblemHasAnErrorsMapAndOthersDont()
    {
        var plain = NashaApi.Helpers.ApiProblems.ToProblemDetails(Error.Validation("The request needs a body."), signedIn: true);
        var ifMatch = NashaApi.Helpers.ApiProblems.ToProblemDetails(Error.Validation("If-Match", "Send the etag."), signedIn: true);
        var notFound = NashaApi.Helpers.ApiProblems.ToProblemDetails(Error.NotFound("Gone."), signedIn: true);

        Assert.Empty(Assert.IsType<Microsoft.AspNetCore.Http.HttpValidationProblemDetails>(plain).Errors);
        Assert.Equal(["Send the etag."], Assert.IsType<Microsoft.AspNetCore.Http.HttpValidationProblemDetails>(ifMatch).Errors["If-Match"]);
        Assert.IsNotType<Microsoft.AspNetCore.Http.HttpValidationProblemDetails>(notFound);
    }

    // ---- Project delete cascades ----

    [Fact]
    public async Task DeletingAProjectTakesItsTasksAndNotes()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        var kept = await fixture.SeedAsync();

        var deleted = await fixture.Api.DeleteProjectAsync(F.Owner, new DeleteProjectCommand(seed.ProjectRef, seed.Project.ETag), None);

        Assert.True(deleted.IsSuccess);
        Assert.Equal(ErrorKind.NotFound, (await fixture.Api.GetProjectAsync(F.Owner, seed.ProjectRef, None)).Error?.Kind);
        Assert.Equal(ErrorKind.NotFound, (await fixture.Store.GetTaskAsync(Vessels.Nasha, seed.Project.Value.Id, seed.Task.Value.Id, None)).Error?.Kind);
        Assert.Equal(ErrorKind.NotFound, (await fixture.Store.GetNoteAsync(Vessels.Nasha, seed.Project.Value.Id, seed.Note.Value.Id, None)).Error?.Kind);
        Assert.True((await fixture.Api.GetProjectAsync(F.Owner, kept.ProjectRef, None)).IsSuccess);
    }
}
