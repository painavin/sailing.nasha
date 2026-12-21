/*
 * Module Name
 *
 *      LogbookApiMaintenanceReopenFacts.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/maintenance.md section 5
 *
 * Abstract
 *
 *      A reopened job completed again does not add a second open job to its
 *      series, in every store the logbook runs on.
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
using NashaApi.Apis;
using NashaLib.Common;
using NashaLib.Logbook;
using Xunit;
using F = NashaLib.Tests.LogbookApiFixture;

namespace NashaLib.Tests;

public enum LogbookStoreKind
{
    InMemory,
    Cosmos,
    Sqlite,
}

public sealed class LogbookApiMaintenanceReopenFacts : IDisposable
{
    private static CancellationToken None => CancellationToken.None;

    private readonly TempSqliteFile _file = new();

    public void Dispose() => _file.Dispose();

    private F NewFixture(LogbookStoreKind kind) =>
        new(
            store: kind switch
            {
                LogbookStoreKind.InMemory => new InMemoryLogbookStore(),
                LogbookStoreKind.Cosmos => new CosmosLogbookStore(
                    new FakeLogbookDocuments(),
                    TimeProvider.System
                ),
                _ => new CosmosLogbookStore(
                    new SqliteLogbookDocuments(
                        _file.NewDatabase(),
                        TimeProvider.System
                    ),
                    TimeProvider.System
                ),
            }
        );

    private static ProjectRequest Request(ProjectStatus status) =>
        F.ProjectRequest() with
        {
            Title = "Port engine oil",
            Kind = ProjectKind.Maintenance,
            Status = status,
            StartDate = null,
            CompletedDate =
                status == ProjectStatus.Complete ? F.Now.AddDays(-1) : null,
            Maintenance = new MaintenanceRequest { RepeatDays = 365 },
        };

    private static async Task<ProjectResponse> SetAsync(
        F fixture,
        ProjectResponse job,
        ProjectStatus status
    ) =>
        (
            await fixture.Api.UpdateProjectAsync(
                F.Editor,
                new UpdateProjectCommand(
                    new ProjectRef(Vessels.Nasha, job.Id),
                    Request(status),
                    job.Etag
                ),
                None
            )
        ).Value;

    private static async Task<List<ProjectResponse>> OpenJobsAsync(F fixture) =>
        [
            .. (
                await fixture.Api.ListProjectsAsync(
                    F.Editor,
                    new ListProjectsQuery(Vessels.Nasha)
                    {
                        View = ProjectView.All.ToString(),
                        Kind = "Maintenance",
                        Limit = "100",
                    },
                    None
                )
            )
                .Value.Pane!.Items.Select(item => item.Project)
                .Where(project =>
                    project.Status
                        is ProjectStatus.Planned
                            or ProjectStatus.Active
                            or ProjectStatus.Blocked
                ),
        ];

    private static async Task<ProjectResponse> CreateAsync(F fixture) =>
        (
            await fixture.Api.CreateProjectAsync(
                F.Editor,
                new CreateProjectCommand(
                    Vessels.Nasha,
                    Request(ProjectStatus.Planned)
                ),
                None
            )
        ).Value;

    [Theory]
    [InlineData(LogbookStoreKind.InMemory)]
    [InlineData(LogbookStoreKind.Cosmos)]
    [InlineData(LogbookStoreKind.Sqlite)]
    public async Task CompleteReopenCompleteAgainLeavesOneOpenJob(
        LogbookStoreKind kind
    )
    {
        F fixture = NewFixture(kind);
        ProjectResponse job = await CreateAsync(fixture);

        ProjectResponse done = await SetAsync(
            fixture,
            job,
            ProjectStatus.Complete
        );
        ProjectResponse next = Assert.Single(await OpenJobsAsync(fixture));
        ProjectResponse reopened = await SetAsync(
            fixture,
            done,
            ProjectStatus.Active
        );
        ProjectResponse doneAgain = await SetAsync(
            fixture,
            reopened,
            ProjectStatus.Complete
        );

        // The job still saved; the series still has the one open job it had.
        Assert.Equal(ProjectStatus.Complete, doneAgain.Status);
        Assert.Equal(next.Id, Assert.Single(await OpenJobsAsync(fixture)).Id);
        Assert.Equal(
            doneAgain.Maintenance!.SeriesId,
            next.Maintenance!.SeriesId
        );
    }

    [Theory]
    [InlineData(LogbookStoreKind.InMemory)]
    [InlineData(LogbookStoreKind.Cosmos)]
    [InlineData(LogbookStoreKind.Sqlite)]
    public async Task ACompletionAfterTheNextJobWasDeletedMakesANewOne(
        LogbookStoreKind kind
    )
    {
        F fixture = NewFixture(kind);
        ProjectResponse done = await SetAsync(
            fixture,
            await CreateAsync(fixture),
            ProjectStatus.Complete
        );
        ProjectResponse next = Assert.Single(await OpenJobsAsync(fixture));
        await fixture.Api.DeleteProjectAsync(
            F.Editor,
            new DeleteProjectCommand(
                new ProjectRef(Vessels.Nasha, next.Id),
                next.Etag
            ),
            None
        );
        ProjectResponse reopened = await SetAsync(
            fixture,
            done,
            ProjectStatus.Active
        );

        await SetAsync(fixture, reopened, ProjectStatus.Complete);

        ProjectResponse created = Assert.Single(await OpenJobsAsync(fixture));
        Assert.NotEqual(next.Id, created.Id);
    }

    [Theory]
    [InlineData(LogbookStoreKind.InMemory)]
    [InlineData(LogbookStoreKind.Cosmos)]
    [InlineData(LogbookStoreKind.Sqlite)]
    public async Task CompletingTheNextJobMakesTheOneAfterAsBefore(
        LogbookStoreKind kind
    )
    {
        F fixture = NewFixture(kind);
        ProjectResponse done = await SetAsync(
            fixture,
            await CreateAsync(fixture),
            ProjectStatus.Complete
        );
        ProjectResponse next = Assert.Single(await OpenJobsAsync(fixture));

        await SetAsync(fixture, next, ProjectStatus.Complete);

        ProjectResponse after = Assert.Single(await OpenJobsAsync(fixture));
        Assert.NotEqual(next.Id, after.Id);
        Assert.NotEqual(done.Id, after.Id);
    }
}
