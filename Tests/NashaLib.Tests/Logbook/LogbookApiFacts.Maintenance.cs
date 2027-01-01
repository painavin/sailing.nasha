/*
 * Module Name
 *
 *      LogbookApiFacts.Maintenance.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/maintenance.md section 3
 *      docs/architecture/logbook/maintenance.md section 4
 *      docs/architecture/logbook/maintenance.md section 5
 *
 * Abstract
 *
 *      LogbookApi maintenance facts: validation, the next job written once, a
 *      stale ETag creating nothing, the leak between jobs and projects, the
 *      overdue panel, search order and money (part of LogbookApiFacts).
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
using Microsoft.Extensions.Logging.Testing;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Logbook;
using NashaLib.Readings;
using Xunit;
using F = NashaLib.Tests.LogbookApiFixture;

namespace NashaLib.Tests;

public partial class LogbookApiFacts
{
    // ---- Maintenance jobs ----

    private static async Task AddCounterAsync(
        F fixture,
        string id,
        string name,
        double? latest = null,
        SeriesKind kind = SeriesKind.Counter
    ) =>
        await fixture.ReadingsStore.CreateSeriesAsync(
            new ReadingSeries(Vessels.Nasha, id, name, kind, "h", F.Now)
            {
                Latest = latest is { } value
                    ? new LatestReading(
                        value,
                        F.Now.AddDays(-2),
                        ReadingSource.Manual,
                        null
                    )
                    : null,
            },
            None
        );

    private static ProjectRequest JobRequest(
        string title = "Port engine oil",
        int? repeatDays = 365,
        ProjectMoney? money = null
    ) =>
        F.ProjectRequest(money) with
        {
            Title = title,
            Kind = ProjectKind.Maintenance,
            Status = ProjectStatus.Planned,
            StartDate = null,
            Maintenance = new MaintenanceRequest { RepeatDays = repeatDays },
        };

    private static async Task<ProjectResponse> CreateJobAsync(
        F fixture,
        ProjectRequest? request = null
    ) =>
        (
            await fixture.Api.CreateProjectAsync(
                F.Editor,
                new CreateProjectCommand(
                    Vessels.Nasha,
                    request ?? JobRequest()
                ),
                None
            )
        ).Value;

    private static async Task<Result<ProjectResponse>> UpdateJobAsync(
        F fixture,
        ProjectResponse job,
        ProjectRequest request,
        string? ifMatch = null
    ) =>
        await fixture.Api.UpdateProjectAsync(
            F.Editor,
            new UpdateProjectCommand(
                new ProjectRef(Vessels.Nasha, job.Id),
                request,
                ifMatch ?? job.Etag
            ),
            None
        );

    private static ProjectRequest Completed(ProjectRequest request) =>
        request with
        {
            Status = ProjectStatus.Complete,
            CompletedDate = F.Now.AddDays(-1),
        };

    private static async Task<IReadOnlyList<ProjectListItemResponse>> JobsAsync(
        F fixture,
        ProjectView view = ProjectView.All,
        string kind = "Maintenance"
    ) =>
        (
            await fixture.Api.ListProjectsAsync(
                F.Editor,
                new ListProjectsQuery(Vessels.Nasha)
                {
                    View = view.ToString(),
                    Kind = kind,
                    Limit = "100",
                },
                None
            )
        )
            .Value
            .Pane!
            .Items;

    [Fact]
    public async Task AJobGetsASeriesIdFromTheServerAndAProjectGetsNone()
    {
        F fixture = new();

        ProjectResponse job = await CreateJobAsync(fixture);
        ProjectResponse project = (
            await fixture.Api.CreateProjectAsync(
                F.Editor,
                new CreateProjectCommand(Vessels.Nasha, F.ProjectRequest()),
                None
            )
        ).Value;

        Assert.Equal(ProjectKind.Maintenance, job.Kind);
        Assert.False(string.IsNullOrEmpty(job.Maintenance!.SeriesId));
        Assert.Equal(365, job.Maintenance.RepeatDays);
        Assert.Equal(ProjectKind.Project, project.Kind);
        Assert.Null(project.Maintenance);
    }

    [Fact]
    public async Task AKindThatChangesOnUpdateIsA400OnKind()
    {
        F fixture = new();
        ProjectResponse job = await CreateJobAsync(fixture);

        Result<ProjectResponse> result = await UpdateJobAsync(
            fixture,
            job,
            JobRequest() with
            {
                Kind = ProjectKind.Project,
            }
        );

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Contains("kind", result.Error!.FieldErrors!.Keys);
    }

    [Fact]
    public async Task MaintenanceFieldsOnAProjectAreA400()
    {
        F fixture = new();

        Result<ProjectResponse> result = await fixture.Api.CreateProjectAsync(
            F.Editor,
            new CreateProjectCommand(
                Vessels.Nasha,
                F.ProjectRequest() with
                {
                    Maintenance = new MaintenanceRequest { RepeatDays = 30 },
                }
            ),
            None
        );

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3651)]
    public async Task ARepeatOutsideTheLimitsIsA400(int repeatDays)
    {
        F fixture = new();

        Result<ProjectResponse> result = await fixture.Api.CreateProjectAsync(
            F.Editor,
            new CreateProjectCommand(
                Vessels.Nasha,
                JobRequest(repeatDays: repeatDays)
            ),
            None
        );

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
    }

    [Fact]
    public async Task AnUnknownKindOnAnyReadIsA400()
    {
        F fixture = new();

        Result<ProjectListResponse> list = await fixture.Api.ListProjectsAsync(
            F.Editor,
            new ListProjectsQuery(Vessels.Nasha) { Kind = "Boat" },
            None
        );
        Result<LogbookSearchResponse> search = await fixture.Api.SearchAsync(
            F.Editor,
            new SearchLogbookQuery(Vessels.Nasha, "oil") { Kind = "Boat" },
            None
        );
        Result<DashboardResponse> dashboard =
            await fixture.Api.GetDashboardAsync(
                F.Editor,
                Vessels.Nasha,
                "Boat",
                None
            );

        Assert.Equal(ErrorKind.Validation, list.Error!.Kind);
        Assert.Equal(ErrorKind.Validation, search.Error!.Kind);
        Assert.Equal(ErrorKind.Validation, dashboard.Error!.Kind);
    }

    [Fact]
    public async Task ACompletionNeedsTheReadingWhenTheJobRepeatsByAMeter()
    {
        F fixture = new();
        await AddCounterAsync(fixture, "port", "Port engine hours", 4000);
        ProjectRequest request = JobRequest() with
        {
            Maintenance = new MaintenanceRequest
            {
                MeterId = "port",
                RepeatUsage = 250,
                DueReading = 4000,
            },
        };
        ProjectResponse job = await CreateJobAsync(fixture, request);

        Result<ProjectResponse> without = await UpdateJobAsync(
            fixture,
            job,
            Completed(request)
        );
        Result<ProjectResponse> with = await UpdateJobAsync(
            fixture,
            job,
            Completed(request) with
            {
                Maintenance = request.Maintenance with { DoneReading = 4010 },
            }
        );

        Assert.Equal(ErrorKind.Validation, without.Error!.Kind);
        Assert.Contains(
            "maintenance.doneReading",
            without.Error!.FieldErrors!.Keys
        );
        Assert.True(with.IsSuccess);
        IReadOnlyList<ProjectListItemResponse> jobs = await JobsAsync(fixture);
        Assert.Equal(
            4260m,
            Assert
                .Single(jobs, item =>
                    item.Project.Status == ProjectStatus.Planned
                )
                .Project.Maintenance!.DueReading
        );
    }

    [Fact]
    public async Task ADateDoneAfterTodayOnTheBoatsCalendarIsA400()
    {
        F fixture = new();
        ProjectResponse job = await CreateJobAsync(fixture);

        Result<ProjectResponse> result = await UpdateJobAsync(
            fixture,
            job,
            Completed(JobRequest()) with
            {
                CompletedDate = F.Now.AddDays(2),
            }
        );

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        IReadOnlyList<ProjectListItemResponse> jobs = await JobsAsync(fixture);
        Assert.Single(jobs);
    }

    [Fact]
    public async Task CompletingAJobWithoutADateMarksItDoneNow()
    {
        F fixture = new();
        ProjectResponse job = await CreateJobAsync(fixture);

        ProjectResponse done = (
            await UpdateJobAsync(
                fixture,
                job,
                Completed(JobRequest()) with
                {
                    CompletedDate = null,
                }
            )
        ).Value;

        Assert.Equal(F.Now, done.CompletedDate);
    }

    [Fact]
    public async Task CompletingAJobCreatesTheNextOneAndAuditsBoth()
    {
        F fixture = new();
        ProjectResponse job = await CreateJobAsync(fixture);

        ProjectResponse done = (
            await UpdateJobAsync(fixture, job, Completed(JobRequest()))
        ).Value;

        IReadOnlyList<ProjectListItemResponse> jobs = await JobsAsync(fixture);
        ProjectResponse next = Assert
            .Single(jobs, item => item.Project.Id != job.Id)
            .Project;
        Assert.Equal(2, jobs.Count);
        Assert.Equal(ProjectStatus.Complete, done.Status);
        Assert.Equal(ProjectStatus.Planned, next.Status);
        Assert.Equal(done.Maintenance!.SeriesId, next.Maintenance!.SeriesId);
        Assert.Equal(
            F.Now.AddDays(-1).AddDays(365).Date,
            next.DueDate!.Value.Date
        );
        string[] actions =
        [
            .. fixture.Audit.Entries.Select(entry => entry.Action).TakeLast(2),
        ];
        Assert.Equal(
            [AuditActions.ProjectUpdate, AuditActions.ProjectCreate],
            actions
        );
    }

    [Fact]
    public async Task SkippingAJobCreatesTheNextFromItsOwnDueDate()
    {
        F fixture = new();
        ProjectResponse job = await CreateJobAsync(fixture);

        ProjectResponse skipped = (
            await UpdateJobAsync(
                fixture,
                job,
                JobRequest() with
                {
                    Status = ProjectStatus.Cancelled,
                }
            )
        ).Value;

        ProjectResponse next = Assert
            .Single(await JobsAsync(fixture), item => item.Project.Id != job.Id)
            .Project;
        Assert.Equal(ProjectStatus.Cancelled, skipped.Status);
        Assert.Equal(
            job.DueDate!.Value.AddDays(365).Date,
            next.DueDate!.Value.Date
        );
    }

    [Fact]
    public async Task AJobWithNoRepeatRuleCompletesWithoutANextJob()
    {
        F fixture = new();
        ProjectResponse job = await CreateJobAsync(
            fixture,
            JobRequest(repeatDays: null)
        );

        await UpdateJobAsync(
            fixture,
            job,
            Completed(JobRequest(repeatDays: null))
        );

        Assert.Single(await JobsAsync(fixture));
    }

    [Fact]
    public async Task AStaleETagOnACompletionIsAConflictAndCreatesNothing()
    {
        F fixture = new();
        ProjectResponse job = await CreateJobAsync(fixture);

        Result<ProjectResponse> result = await UpdateJobAsync(
            fixture,
            job,
            Completed(JobRequest()),
            ifMatch: "\"999\""
        );

        Assert.Equal(ErrorKind.Conflict, result.Error!.Kind);
        IReadOnlyList<ProjectListItemResponse> jobs = await JobsAsync(fixture);
        Assert.Equal(job.Id, Assert.Single(jobs).Project.Id);
        Assert.Equal(ProjectStatus.Planned, jobs[0].Project.Status);
        Assert.Single(fixture.Audit.Entries);
    }

    [Fact]
    public async Task ARepeatedCompletionIsAConflictAndCreatesNoSecondJob()
    {
        F fixture = new();
        ProjectResponse job = await CreateJobAsync(fixture);
        await UpdateJobAsync(fixture, job, Completed(JobRequest()));

        Result<ProjectResponse> again = await UpdateJobAsync(
            fixture,
            job,
            Completed(JobRequest())
        );

        Assert.Equal(ErrorKind.Conflict, again.Error!.Kind);
        Assert.Equal(2, (await JobsAsync(fixture)).Count);
    }

    [Fact]
    public async Task AJobIsInNoProjectViewAndAProjectIsInNoJobView()
    {
        F fixture = new();
        ProjectResponse job = await CreateJobAsync(
            fixture,
            JobRequest("Anchor chain oil")
        );
        ProjectResponse project = (
            await fixture.Api.CreateProjectAsync(
                F.Editor,
                new CreateProjectCommand(
                    Vessels.Nasha,
                    F.ProjectRequest() with
                    {
                        Title = "Anchor chain fit",
                    }
                ),
                None
            )
        ).Value;

        string[] projectIds =
        [
            .. (await JobsAsync(fixture, kind: "Project")).Select(item =>
                item.Project.Id
            ),
        ];
        string[] jobIds =
        [
            .. (await JobsAsync(fixture)).Select(item => item.Project.Id),
        ];
        string[] projectSearch =
        [
            .. (
                await fixture.Api.SearchAsync(
                    F.Editor,
                    new SearchLogbookQuery(Vessels.Nasha, "anchor"),
                    None
                )
            ).Value.Results.Select(hit => hit.Item.Project.Id),
        ];
        string[] jobSearch =
        [
            .. (
                await fixture.Api.SearchAsync(
                    F.Editor,
                    new SearchLogbookQuery(Vessels.Nasha, "anchor")
                    {
                        Kind = "Maintenance",
                    },
                    None
                )
            ).Value.Results.Select(hit => hit.Item.Project.Id),
        ];
        string[][] dashboardIds =
        [
            .. new[] { null, "Maintenance" }.Select(kind =>
                fixture
                    .Api.GetDashboardAsync(F.Editor, Vessels.Nasha, kind, None)
                    .Result.Value.Panels.SelectMany(panel => panel.Projects)
                    .Select(item => item.Id)
                    .ToArray()
            ),
        ];

        Assert.Equal([project.Id], projectIds);
        Assert.Equal([job.Id], jobIds);
        Assert.Equal([project.Id], projectSearch);
        Assert.Equal([job.Id], jobSearch);
        Assert.DoesNotContain(job.Id, dashboardIds[0]);
        Assert.DoesNotContain(project.Id, dashboardIds[1]);
        Assert.Contains(job.Id, dashboardIds[1]);
    }

    [Fact]
    public async Task TheMaintenanceOverdueCardCountsOverdueJobsNotTasks()
    {
        F fixture = new();
        ProjectResponse late = await CreateJobAsync(
            fixture,
            JobRequest("Late job") with
            {
                DueDate = F.Now.AddDays(-3),
            }
        );
        await CreateJobAsync(fixture, JobRequest("Later job"));

        DashboardResponse dashboard = (
            await fixture.Api.GetDashboardAsync(
                F.Editor,
                Vessels.Nasha,
                "Maintenance",
                None
            )
        ).Value;

        DashboardPanelResponse overdue = Assert.Single(
            dashboard.Panels,
            panel => panel.Panel == DashboardPanel.OverdueTasks
        );
        Assert.Equal(1, overdue.Total);
        Assert.Equal(late.Id, Assert.Single(overdue.Projects).Id);
        Assert.True(overdue.Projects[0].Maintenance!.Overdue);
    }

    [Fact]
    public async Task JobSearchRunsNewestDateDoneFirstAndAnOpenJobByItsDueDate()
    {
        F fixture = new();
        List<string> ids = [];
        foreach (
            (string title, int daysAgo) in new[]
            {
                ("Outboard service A", 300),
                ("Outboard service B", 10),
                ("Outboard service C", 120),
            }
        )
        {
            ProjectRequest request = JobRequest(title, repeatDays: null);
            ProjectResponse job = await CreateJobAsync(fixture, request);
            await UpdateJobAsync(
                fixture,
                job,
                Completed(request) with
                {
                    CompletedDate = F.Now.AddDays(-daysAgo),
                }
            );
            ids.Add(job.Id);
        }

        string[] found =
        [
            .. (
                await fixture.Api.SearchAsync(
                    F.Editor,
                    new SearchLogbookQuery(Vessels.Nasha, "outboard")
                    {
                        Kind = "Maintenance",
                    },
                    None
                )
            ).Value.Results.Select(hit => hit.Item.Project.Id),
        ];

        Assert.Equal([ids[1], ids[2], ids[0]], found);
    }

    [Fact]
    public async Task CrewSeesAJobWithNoMoneyAndAnEditorSeesIt()
    {
        F fixture = new();
        ProjectResponse job = await CreateJobAsync(
            fixture,
            JobRequest(money: new ProjectMoney(500m))
        );

        ProjectListItemResponse asCrew = Assert.Single(
            (
                await fixture.Api.ListProjectsAsync(
                    F.Crew,
                    new ListProjectsQuery(Vessels.Nasha)
                    {
                        View = "All",
                        Kind = "Maintenance",
                    },
                    None
                )
            )
                .Value
                .Pane!
                .Items
        );

        Assert.Equal(job.Id, asCrew.Project.Id);
        Assert.Null(asCrew.Project.Money);
        Assert.Equal(500m, job.Money!.Budget);
    }

    [Fact]
    public async Task AnOlderProjectWithNoKindIsReadAsAProject()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();

        ProjectDetailResponse detail = (
            await fixture.Api.GetProjectAsync(F.Crew, seed.ProjectRef, None)
        ).Value;

        Assert.Equal(ProjectKind.Project, detail.Project.Kind);
        Assert.Null(detail.Project.Maintenance);
    }

    [Fact]
    public async Task AJobUpdateWithNoMaintenanceFieldsIsA400AndKeepsTheRule()
    {
        F fixture = new();
        ProjectResponse job = await CreateJobAsync(fixture);

        Result<ProjectResponse> result = await UpdateJobAsync(
            fixture,
            job,
            JobRequest() with
            {
                Maintenance = null,
                Status = ProjectStatus.Complete,
                CompletedDate = F.Now.AddDays(-1),
            }
        );

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Contains("maintenance", result.Error.FieldErrors!.Keys);
        ProjectListItemResponse kept = Assert.Single(await JobsAsync(fixture));
        Assert.Equal(365, kept.Project.Maintenance!.RepeatDays);
        Assert.Equal(ProjectStatus.Planned, kept.Project.Status);
    }

    private static async Task AddTasksAsync(
        F fixture,
        ProjectResponse job,
        int count
    )
    {
        for (int taskIdx = 0; taskIdx < count; taskIdx++)
        {
            Result<ProjectTaskResponse> added =
                await fixture.Api.CreateTaskAsync(
                    F.Editor,
                    new CreateTaskCommand(
                        new ProjectRef(Vessels.Nasha, job.Id),
                        F.TaskRequest()
                    ),
                    None
                );
            Assert.True(added.IsSuccess);
        }
    }

    [Fact]
    public async Task ARepeatingJobRefusesAnotherTaskPastTheCopyLimit()
    {
        F fixture = new();
        ProjectResponse job = await CreateJobAsync(fixture);
        await AddTasksAsync(fixture, job, MaintenanceLimits.MaxRepeatedTasks);

        Result<ProjectTaskResponse> over = await fixture.Api.CreateTaskAsync(
            F.Editor,
            new CreateTaskCommand(
                new ProjectRef(Vessels.Nasha, job.Id),
                F.TaskRequest()
            ),
            None
        );
        Result<ProjectResponse> done = await UpdateJobAsync(
            fixture,
            job,
            Completed(JobRequest())
        );

        Assert.Equal(ErrorKind.Validation, over.Error!.Kind);
        Assert.Contains("tasks", over.Error.FieldErrors!.Keys);
        Assert.True(done.IsSuccess);
        Assert.Equal(2, (await JobsAsync(fixture)).Count);
    }

    [Fact]
    public async Task AJobWithNoRuleTakesMoreTasksButCannotThenSaveARepeat()
    {
        F fixture = new();
        ProjectResponse job = await CreateJobAsync(
            fixture,
            JobRequest(repeatDays: null)
        );
        await AddTasksAsync(
            fixture,
            job,
            MaintenanceLimits.MaxRepeatedTasks + 1
        );

        Result<ProjectResponse> repeat = await UpdateJobAsync(
            fixture,
            job,
            JobRequest(repeatDays: 30)
        );
        Result<ProjectResponse> oneOff = await UpdateJobAsync(
            fixture,
            job,
            JobRequest(repeatDays: null)
        );

        Assert.Equal(ErrorKind.Validation, repeat.Error!.Kind);
        Assert.Contains("tasks", repeat.Error.FieldErrors!.Keys);
        Assert.True(oneOff.IsSuccess);
    }

    // ---- the meter is a counter series of Readings

    private static ProjectRequest MeterJob(
        string? meterId,
        decimal? dueReading = 4370m,
        decimal? repeatUsage = 250m
    ) =>
        JobRequest() with
        {
            Maintenance = new MaintenanceRequest
            {
                RepeatDays = 365,
                MeterId = meterId,
                RepeatUsage = repeatUsage,
                DueReading = dueReading,
            },
        };

    [Fact]
    public async Task AMeterThatIsNotASeriesOrNotACounterIsA400OnMeterId()
    {
        F fixture = new();
        await AddCounterAsync(fixture, "depth", "Depth", 3, SeriesKind.Gauge);
        await AddCounterAsync(fixture, "port", "Port engine hours", 4000);

        Result<ProjectResponse> missing = await fixture.Api.CreateProjectAsync(
            F.Editor,
            new CreateProjectCommand(Vessels.Nasha, MeterJob("nothing")),
            None
        );
        Result<ProjectResponse> gauge = await fixture.Api.CreateProjectAsync(
            F.Editor,
            new CreateProjectCommand(Vessels.Nasha, MeterJob("depth")),
            None
        );
        Result<ProjectResponse> counter = await fixture.Api.CreateProjectAsync(
            F.Editor,
            new CreateProjectCommand(Vessels.Nasha, MeterJob("port")),
            None
        );

        Assert.Equal(ErrorKind.Validation, missing.Error!.Kind);
        Assert.Contains("maintenance.meterId", missing.Error.FieldErrors!.Keys);
        Assert.Contains("maintenance.meterId", gauge.Error!.FieldErrors!.Keys);
        Assert.True(counter.IsSuccess);
        Assert.Equal("port", counter.Value.Maintenance!.MeterId);
    }

    [Fact]
    public async Task AnUpdateNamingAMissingSeriesIsA400AndChangesNothing()
    {
        F fixture = new();
        await AddCounterAsync(fixture, "port", "Port engine hours", 4000);
        ProjectResponse job = (
            await fixture.Api.CreateProjectAsync(
                F.Editor,
                new CreateProjectCommand(Vessels.Nasha, MeterJob("port")),
                None
            )
        ).Value;

        Result<ProjectResponse> result = await UpdateJobAsync(
            fixture,
            job,
            MeterJob("gone")
        );

        Assert.Contains("maintenance.meterId", result.Error!.FieldErrors!.Keys);
        ProjectListItemResponse kept = Assert.Single(await JobsAsync(fixture));
        Assert.Equal("port", kept.Project.Maintenance!.MeterId);
    }

    [Theory]
    [InlineData(4369.99, false)]
    [InlineData(4370, true)]
    [InlineData(4370.01, true)]
    public async Task ASeriesReadingAtOrPastTheDueReadingMakesTheJobOverdue(
        double latest,
        bool overdue
    )
    {
        F fixture = new();
        await AddCounterAsync(fixture, "port", "Port engine hours", latest);
        ProjectResponse job = (
            await fixture.Api.CreateProjectAsync(
                F.Editor,
                new CreateProjectCommand(Vessels.Nasha, MeterJob("port")),
                None
            )
        ).Value;

        MaintenanceResponse read = (
            await fixture.Api.GetProjectAsync(
                F.Crew,
                new ProjectRef(Vessels.Nasha, job.Id),
                None
            )
        )
            .Value
            .Project
            .Maintenance!;

        Assert.Equal((decimal)latest, read.CurrentReading);
        Assert.Equal(overdue, read.Overdue);
    }

    [Fact]
    public async Task ASeriesWithNoReadingYetGivesNoReadingAndIsNotOverdueByIt()
    {
        F fixture = new();
        await AddCounterAsync(fixture, "port", "Port engine hours");
        ProjectResponse job = await CreateJobAsync(
            fixture,
            MeterJob("port", dueReading: 0m)
        );

        MaintenanceResponse read = job.Maintenance!;

        Assert.Null(read.CurrentReading);
        Assert.False(read.Overdue);
    }

    [Fact]
    public async Task ACompletionKeepsTheJobsDoneReadingAndNeverWritesTheSeries()
    {
        F fixture = new();
        await AddCounterAsync(fixture, "port", "Port engine hours", 4000);
        ProjectRequest request = MeterJob("port");
        ProjectResponse job = await CreateJobAsync(fixture, request);

        await UpdateJobAsync(
            fixture,
            job,
            Completed(request) with
            {
                Maintenance = request.Maintenance! with { DoneReading = 4500 },
            }
        );

        IReadOnlyList<ProjectListItemResponse> jobs = await JobsAsync(fixture);
        ProjectResponse next = Assert
            .Single(jobs, item => item.Project.Status == ProjectStatus.Planned)
            .Project;
        Assert.Equal(4750m, next.Maintenance!.DueReading);
        Assert.Equal(
            4500m,
            Assert
                .Single(jobs, item => item.Project.Id == job.Id)
                .Project.Maintenance!.DoneReading
        );
        SeriesSummary series = Assert.Single(
            await fixture.Readings.ListSeriesAsync(Vessels.Nasha, None)
        );
        Assert.Equal(4000, series.Latest!.Value);
    }

    [Fact]
    public async Task ASeriesAJobFollowsCannotBeDeletedThroughTheReadingsRoute()
    {
        F fixture = new();
        await AddCounterAsync(fixture, "m-aaaaaaaa", "Port engine hours", 4000);
        await AddCounterAsync(fixture, "m-bbbbbbbb", "Generator hours", 10);
        ProjectRequest request = MeterJob("m-aaaaaaaa");
        ProjectResponse job = await CreateJobAsync(fixture, request);
        // A finished job still follows its series.
        await UpdateJobAsync(
            fixture,
            job,
            Completed(request) with
            {
                Maintenance = request.Maintenance! with { DoneReading = 4100 },
            }
        );
        ReadingsApi readings = ReadingsApiOver(fixture);

        Result followed = await readings.DeleteSeriesAsync(
            F.Owner,
            Vessels.Nasha,
            "m-aaaaaaaa",
            None
        );
        Result unfollowed = await readings.DeleteSeriesAsync(
            F.Owner,
            Vessels.Nasha,
            "m-bbbbbbbb",
            None
        );

        Assert.Equal(ErrorKind.Busy, followed.Error!.Kind);
        Assert.Equal(409, ApiProblems.StatusCodeFor(followed.Error, true));
        Assert.Contains("maintenance job", followed.Error.Message);
        Assert.True(unfollowed.IsSuccess);
        Assert.Single(
            await fixture.Readings.ListSeriesAsync(Vessels.Nasha, None)
        );
    }

    [Fact]
    public async Task ASeriesCanBeDeletedOnceItsJobsAreGone()
    {
        F fixture = new();
        await AddCounterAsync(fixture, "m-aaaaaaaa", "Port engine hours", 4000);
        ProjectResponse job = await CreateJobAsync(
            fixture,
            MeterJob("m-aaaaaaaa")
        );
        await fixture.Api.DeleteProjectAsync(
            F.Editor,
            new DeleteProjectCommand(
                new ProjectRef(Vessels.Nasha, job.Id),
                job.Etag
            ),
            None
        );

        Result deleted = await ReadingsApiOver(fixture)
            .DeleteSeriesAsync(F.Owner, Vessels.Nasha, "m-aaaaaaaa", None);

        Assert.True(deleted.IsSuccess);
    }

    private static ReadingsApi ReadingsApiOver(F fixture)
    {
        TestOptionsMonitor<ReadingsOptions> options = new(
            new ReadingsOptions()
        );
        ReadingsWriter writer = new(fixture.Clock, options);
        ReadingsRecorder recorder = new(fixture.ReadingsStore, writer, options);
        ReadingsFeed feed = new(
            fixture.ReadingsStore,
            recorder,
            fixture.Audit,
            fixture.Clock
        );
        return new ReadingsApi(
            fixture.ReadingsStore,
            recorder,
            feed,
            new LogbookReadingsUsage(fixture.Store),
            fixture.Audit,
            new RoleGuard(),
            fixture.Limiter,
            new TestOptionsMonitor<SiteOptions>(new SiteOptions()),
            fixture.Clock,
            new FakeLogger<ReadingsApi>()
        );
    }
}
