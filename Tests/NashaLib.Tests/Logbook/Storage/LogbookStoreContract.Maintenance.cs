/*
 * Module Name
 *
 *      LogbookStoreContract.Maintenance.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/maintenance.md section 4
 *      docs/architecture/logbook/maintenance.md section 5
 *
 * Abstract
 *
 *      What every ILogbookStore keeps for maintenance jobs: the leak test both
 *      ways, series, the meter readings, and a job and its next job written
 *      together, once.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Logbook;
using Xunit;

namespace NashaLib.Tests;

public abstract partial class LogbookStoreContract
{
    private Project NewJob(
        string? seriesId = null,
        ProjectStatus status = ProjectStatus.Planned,
        ProjectPriority priority = ProjectPriority.Normal,
        string? meter = null,
        decimal? doneReading = null,
        string? vesselId = null
    ) =>
        NewProject(vesselId) with
        {
            Kind = ProjectKind.Maintenance,
            Status = status,
            Priority = priority,
            Maintenance = new MaintenanceInfo(seriesId ?? LogbookIds.NewId())
            {
                RepeatDays = 365,
                MeterId = meter,
                DoneReading = doneReading,
            },
        };

    private async Task<List<Project>> SeedOneOfEachAsync()
    {
        List<Project> seeded = [];
        foreach (ProjectStatus status in Enum.GetValues<ProjectStatus>())
        {
            foreach (
                ProjectPriority priority in Enum.GetValues<ProjectPriority>()
            )
            {
                seeded.Add(
                    NewProject() with
                    {
                        Status = status,
                        Priority = priority,
                    }
                );
                seeded.Add(NewJob(status: status, priority: priority));
            }
        }

        foreach (Project project in seeded)
        {
            Assert.True(
                (await Store.CreateProjectAsync(project, None)).IsSuccess
            );
        }

        return seeded;
    }

    [StoreFact]
    public async Task AJobIsInNoProjectViewAndAProjectIsInNoJobView()
    {
        ILogbookStore store = Store;
        List<Project> seeded = await SeedOneOfEachAsync();
        List<ProjectFilter> filters =
        [
            .. ProjectSections.All.Select(ProjectSections.FilterOf),
            .. Enum.GetValues<DashboardPanel>()
                .Where(panel => panel != DashboardPanel.OverdueTasks)
                .Select(ProjectSections.FilterOf),
            .. ProjectViews
                .All.Where(view => view != ProjectView.Overdue)
                .Select(ProjectViews.FilterOf),
        ];

        foreach (ProjectKind kind in Enum.GetValues<ProjectKind>())
        {
            foreach (ProjectFilter filter in filters)
            {
                ProjectFilter scoped = filter with { Kind = kind };
                HashSet<string> expected = seeded
                    .Where(project =>
                        project.Kind == kind
                        && filter.Matches(project.Status, project.Priority)
                    )
                    .Select(project => project.Id)
                    .ToHashSet(StringComparer.Ordinal);

                IReadOnlyList<Versioned<Project>> listed =
                    await store.ListProjectsAsync(Real, scoped, None);
                ProjectPage page = await store.QueryProjectsAsync(
                    Real,
                    new ProjectPageRequest(
                        scoped,
                        ProjectOrder.UpdatedDesc,
                        1000
                    ),
                    None
                );

                Assert.True(
                    expected.SetEquals(listed.Select(item => item.Value.Id))
                );
                Assert.True(
                    expected.SetEquals(page.Items.Select(item => item.Value.Id))
                );
                Assert.Equal(expected.Count, page.Total);
                Assert.Equal(
                    expected.Count,
                    await store.CountProjectsAsync(Real, scoped, None)
                );
                Assert.All(listed, item => Assert.Equal(kind, item.Value.Kind));
            }

            LogbookSearchData data = await store.ReadSearchDataAsync(
                Real,
                kind,
                None
            );
            Assert.True(
                seeded
                    .Where(project => project.Kind == kind)
                    .Select(project => project.Id)
                    .ToHashSet(StringComparer.Ordinal)
                    .SetEquals(data.Projects.Select(item => item.Value.Id))
            );
        }

        // Asking for no filter is the one read that sees every kind.
        Assert.Equal(
            seeded.Count,
            (await store.ListProjectsAsync(Real, None)).Count
        );
        // A filter that doesn't name a kind is a project filter.
        Assert.All(
            await store.ListProjectsAsync(Real, ProjectFilter.Any, None),
            item => Assert.Equal(ProjectKind.Project, item.Value.Kind)
        );
    }

    [StoreFact]
    public async Task OneSeriesIsReadByItsIdAndNoProjectHasOne()
    {
        ILogbookStore store = Store;
        string first = LogbookIds.NewId();
        string second = LogbookIds.NewId();
        Project[] seeded =
        [
            NewJob(first),
            NewJob(first, ProjectStatus.Complete),
            NewJob(first, ProjectStatus.Cancelled),
            NewJob(second),
            NewProject(),
        ];
        foreach (Project project in seeded)
        {
            await store.CreateProjectAsync(project, None);
        }

        ProjectFilter inFirst = ProjectFilter.Any with
        {
            Kind = ProjectKind.Maintenance,
            SeriesId = first,
        };

        Assert.Equal(
            3,
            (await store.ListProjectsAsync(Real, inFirst, None)).Count
        );
        Assert.Equal(3, await store.CountProjectsAsync(Real, inFirst, None));
        Assert.Equal(
            3,
            (
                await store.QueryProjectsAsync(
                    Real,
                    new ProjectPageRequest(
                        inFirst,
                        ProjectOrder.UpdatedDesc,
                        10
                    ),
                    None
                )
            ).Total
        );
        Assert.Equal(
            0,
            await store.CountProjectsAsync(
                Real,
                inFirst with
                {
                    Kind = ProjectKind.Project,
                },
                None
            )
        );
    }

    // Readings asks this before it deletes a series.
    [StoreFact]
    public async Task JobsFollowingASeriesAreCountedWhateverTheirStatus()
    {
        ILogbookStore store = Store;
        List<Project> seeded =
        [
            .. Enum.GetValues<ProjectStatus>()
                .Select(status =>
                    NewJob(null, status, meter: "series-a", doneReading: 1m)
                ),
            NewJob(null, ProjectStatus.Planned, meter: "series-b"),
            NewJob(null, ProjectStatus.Planned),
            NewJob(
                null,
                ProjectStatus.Planned,
                meter: "series-a",
                vesselId: Simulated
            ),
            NewProject() with
            {
                Status = ProjectStatus.Planned,
            },
        ];
        foreach (Project project in seeded)
        {
            await store.CreateProjectAsync(project, None);
        }

        LogbookReadingsUsage usage = new(store);

        Assert.Equal(
            Enum.GetValues<ProjectStatus>().Length,
            await usage.CountUsersAsync(Real, "series-a", None)
        );
        Assert.Equal(1, await usage.CountUsersAsync(Real, "series-b", None));
        Assert.Equal(
            1,
            await usage.CountUsersAsync(Simulated, "series-a", None)
        );
        Assert.Equal(0, await usage.CountUsersAsync(Real, "series-c", None));
        Assert.Equal(
            0,
            await usage.CountUsersAsync("nobody", "series-a", None)
        );
    }

    private (Project Done, NextJobPlan Next) Completion(Project job)
    {
        Project done = job with
        {
            Status = ProjectStatus.Complete,
            CompletedDate = DateTimeOffset.UnixEpoch,
        };
        ProjectTask copied = NewTask(job) with
        {
            Status = ProjectTaskStatus.ToDo,
        };
        Project next = NewJob(job.Maintenance!.SeriesId);
        return (
            done,
            new NextJobPlan(
                next,
                [copied with { Id = LogbookIds.NewId(), ProjectId = next.Id }]
            )
        );
    }

    [StoreFact]
    public async Task ACompletedJobAndItsNextJobAreWrittenTogetherOnce()
    {
        ILogbookStore store = Store;
        Versioned<Project> job = (
            await store.CreateProjectAsync(
                NewJob(status: ProjectStatus.Active),
                None
            )
        ).Value;
        (Project done, NextJobPlan next) = Completion(job.Value);

        Result<ProjectWithNext> written =
            await store.ReplaceProjectWithNextAsync(done, job.ETag, next, None);

        Assert.True(written.IsSuccess);
        Assert.Equal(
            ProjectStatus.Complete,
            written.Value.Project.Value.Status
        );
        Assert.Equal(next.Job, written.Value.Next.Value);
        Assert.NotEqual(job.ETag, written.Value.Project.ETag);
        Assert.Equal(
            written.Value.Project.ETag,
            (await store.GetProjectAsync(Real, done.Id, None)).Value.ETag
        );
        Assert.Equal(
            written.Value.Next.ETag,
            (await store.GetProjectAsync(Real, next.Job.Id, None)).Value.ETag
        );
        Assert.Equal(
            next.Tasks.Select(task => task.Id),
            (await store.ListTasksAsync(Real, next.Job.Id, None)).Value.Select(
                task => task.Value.Id
            )
        );

        // The retry, or a double press, with the ETag it read: nothing more.
        Result<ProjectWithNext> again = await store.ReplaceProjectWithNextAsync(
            done,
            job.ETag,
            Completion(job.Value).Next,
            None
        );
        Assert.Equal(ErrorKind.Conflict, again.Error?.Kind);
        Assert.Equal(
            2,
            await store.CountProjectsAsync(
                Real,
                ProjectFilter.Any with
                {
                    Kind = ProjectKind.Maintenance,
                },
                None
            )
        );
    }

    [StoreFact]
    public async Task AStaleETagCreatesNothing()
    {
        ILogbookStore store = Store;
        Versioned<Project> job = (
            await store.CreateProjectAsync(
                NewJob(status: ProjectStatus.Active),
                None
            )
        ).Value;
        await store.ReplaceProjectAsync(
            job.Value with
            {
                Title = "Changed meanwhile",
            },
            job.ETag,
            None
        );
        (Project done, NextJobPlan next) = Completion(job.Value);

        Result<ProjectWithNext> written =
            await store.ReplaceProjectWithNextAsync(done, job.ETag, next, None);

        Assert.Equal(ErrorKind.Conflict, written.Error?.Kind);
        Assert.Equal(
            ErrorKind.NotFound,
            (await store.GetProjectAsync(Real, next.Job.Id, None)).Error?.Kind
        );
        Assert.Empty((await store.ListTasksAsync(Real, done.Id, None)).Value);
        Assert.Equal(
            ProjectStatus.Active,
            (await store.GetProjectAsync(Real, done.Id, None))
                .Value
                .Value
                .Status
        );
        Assert.Single(await store.ListProjectsAsync(Real, None));
    }

    [StoreFact]
    public async Task AMissingJobIsNotFoundAndATakenNextIdCreatesNothing()
    {
        ILogbookStore store = Store;
        Project missing = NewJob(status: ProjectStatus.Active);
        (Project doneMissing, NextJobPlan planMissing) = Completion(missing);
        Assert.Equal(
            ErrorKind.NotFound,
            (
                await store.ReplaceProjectWithNextAsync(
                    doneMissing,
                    "\"1\"",
                    planMissing,
                    None
                )
            )
                .Error
                ?.Kind
        );

        Versioned<Project> job = (
            await store.CreateProjectAsync(
                NewJob(status: ProjectStatus.Active),
                None
            )
        ).Value;
        Versioned<Project> taken = (
            await store.CreateProjectAsync(NewJob(), None)
        ).Value;
        (Project done, NextJobPlan plan) = Completion(job.Value);
        NextJobPlan clash = plan with { Job = taken.Value };

        Result<ProjectWithNext> written =
            await store.ReplaceProjectWithNextAsync(
                done,
                job.ETag,
                clash,
                None
            );

        Assert.Equal(ErrorKind.Validation, written.Error?.Kind);
        Assert.Equal(
            ProjectStatus.Active,
            (await store.GetProjectAsync(Real, done.Id, None))
                .Value
                .Value
                .Status
        );
        Assert.Empty(
            (await store.ListTasksAsync(Real, taken.Value.Id, None)).Value
        );
    }

    [StoreFact]
    public async Task TooManyTasksToRepeatAreRefusedAndNothingIsWritten()
    {
        ILogbookStore store = Store;
        Versioned<Project> job = (
            await store.CreateProjectAsync(
                NewJob(status: ProjectStatus.Active),
                None
            )
        ).Value;
        (Project done, NextJobPlan plan) = Completion(job.Value);
        ProjectTask task = plan.Tasks[0];
        NextJobPlan tooMany = plan with
        {
            Tasks =
            [
                .. Enumerable
                    .Range(0, MaintenanceLimits.MaxRepeatedTasks + 1)
                    .Select(_ => task with { Id = LogbookIds.NewId() }),
            ],
        };

        Result<ProjectWithNext> written =
            await store.ReplaceProjectWithNextAsync(
                done,
                job.ETag,
                tooMany,
                None
            );

        Assert.Equal(ErrorKind.Validation, written.Error?.Kind);
        Assert.Single(await store.ListProjectsAsync(Real, None));
    }
}
